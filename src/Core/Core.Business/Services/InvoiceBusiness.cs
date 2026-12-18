using S2S.Contracts.Invoices;
using S2S.Contracts.Notifications;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Conversions;
using S2S.Core.DataAccess.Repositories.Invoices;
using S2S.Core.DataAccess.Repositories.Messaging;
using S2S.Core.DataAccess.Repositories.Users;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Invoices;
using S2S.Core.Model.Messaging;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;
using S2S.SharedKernel.Events;
using S2S.Core.Business.Authorization;
using S2S.Core.Model.Conversions;
using S2S.Contracts.Events;
using System.Text.Json;

namespace S2S.Core.Business.Services;

public sealed class InvoiceBusiness(
    IInvoiceRepository invoiceRepository,
    IInvoiceLineRepository invoiceLineRepository,
    IConversionRepository conversionRepository,
    IUserRepository userRepository,
    IAuditLogRepository auditLogRepository,
    IOutboxMessageRepository outboxMessageRepository,
    IUnitOfWorkFactory unitOfWorkFactory,
    IUserContext userContext,
    PartnerAccess access) : IInvoiceBusiness
{
    // Lấy chi tiết hóa đơn.
    public async Task<InvoiceView?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var invoice = await invoiceRepository.GetByIdAsync(id, cancellationToken);
        if (invoice is not null) await access.EnsureOwnerAsync(invoice.PublisherId, SystemRole.Publisher, "invoice_not_found");
        return invoice is null ? null : ToView(invoice);
    }

    // Lấy dữ liệu phân trang hóa đơn.
    public async Task<PagedResult<InvoiceView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var result = await invoiceRepository.GetPagedAsync(access.Scope(filter, nameof(InvoiceEntity.PublisherId), SystemRole.Publisher), cancellationToken);
        return new PagedResult<InvoiceView>(
            result.Items.Select(ToView).ToArray(),
            result.PageIndex,
            result.PageSize,
            result.TotalItems);
    }

    // Chốt danh sách đơn đủ điều kiện trước khi lập hóa đơn để tránh tính hoa hồng trùng.
    public async Task<Guid> GenerateAsync(GenerateInvoiceRequest request, CancellationToken cancellationToken = default)
    {
        ValidatePeriod(request.PeriodFrom, request.PeriodTo);
        var currency = NormalizeCurrency(request.Currency);
        var publisher = await userRepository.GetByIdAsync(request.PublisherId, cancellationToken)
            ?? throw new DomainException("publisher_not_found", "Khong tim thay publisher.");

        if (publisher.Role != SystemRole.Publisher)
        {
            throw new DomainException("invalid_publisher", "Nguoi dung duoc chon khong phai Publisher.");
        }

        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);
        // Tạo hóa đơn tuần tự cho cùng một Publisher.
        await invoiceRepository.LockPublisherAsync(request.PublisherId, unitOfWork.Transaction, cancellationToken);
        var existed = await invoiceRepository.GetByPublisherPeriodAsync(request.PublisherId, request.PeriodFrom, request.PeriodTo, currency, unitOfWork.Transaction, cancellationToken);

        if (existed is not null)
        {
            await unitOfWork.CommitAsync(cancellationToken);
            return existed.Id;
        }

        var conversions = await conversionRepository.GetApprovedUnpaidByPublisherAsync(
            request.PublisherId,
            request.PeriodFrom,
            request.PeriodTo,
            currency,
            unitOfWork.Transaction,
            cancellationToken);

        // Kiểm tra lại sau khi đã khóa các đơn chuyển đổi. Luồng mở khiếu nại
        // khóa các dòng đó trước khi quyết định có tạm giữ đơn hay không.
        // Câu lệnh mới ở mức READ COMMITTED sẽ thấy kết quả của giao dịch hoàn thành trước.
        var heldIds = await unitOfWork.Transaction.Connection!.QueryDisputeHoldsAsync(
            conversions.Select(c => c.Id).ToArray(), unitOfWork.Transaction, cancellationToken);
        conversions = conversions.Where(c => !heldIds.Contains(c.Id)).ToArray();

        if (conversions.Count == 0)
        {
            throw new DomainException("no_conversion_for_invoice", "Khong co conversion da duyet chua thanh toan trong ky.");
        }

        var invoice = new InvoiceEntity
        {
            Id = Guid.NewGuid(),
            PublisherId = request.PublisherId,
            PeriodFrom = request.PeriodFrom,
            PeriodTo = request.PeriodTo,
            Status = InvoiceStatus.Draft,
            TotalAmount = conversions.Sum(item => item.CommissionAmount),
            Currency = currency,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = userContext.UserId
        };
        var lines = conversions.Select(conversion => new InvoiceLineEntity
        {
            Id = Guid.NewGuid(),
            InvoiceId = invoice.Id,
            ConversionId = conversion.Id,
            OrderId = conversion.OrderId,
            OrderAmount = conversion.OrderAmount,
            CommissionAmount = conversion.CommissionAmount,
            Currency = currency,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = userContext.UserId
        }).ToArray();

        try
        {
            var id = await invoiceRepository.InsertAsync(invoice, unitOfWork.Transaction, cancellationToken);
            invoice.Id = id;

            foreach (var line in lines)
            {
                line.InvoiceId = id;
            }

            await invoiceLineRepository.InsertManyAsync(lines, unitOfWork.Transaction, cancellationToken);
            await WriteAuditAsync(AuditActions.Create, id, null, ToView(invoice), unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return id;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    // Phát hành hóa đơn nháp sau khi kiểm tra lại dữ liệu các đơn.
    public Task IssueAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ChangeStatusAsync(id, InvoiceStatus.Issued, AuditActions.Activate, DateTime.UtcNow, null, null, cancellationToken);
    }

    // Thanh toán hóa đơn và cập nhật đơn liên quan phải thành công trong cùng giao dịch.
    public async Task MarkPaidAsync(Guid id, MarkInvoicePaidRequest request, CancellationToken cancellationToken = default)
    {
        if (request.PaidAt == default || request.PaidAt > DateTime.UtcNow.AddMinutes(5))
            throw new DomainException("invalid_paid_at", "Thoi diem thanh toan khong hop le.");
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var invoice = await invoiceRepository.GetForUpdateAsync(id, unitOfWork.Transaction, cancellationToken)
                ?? throw new DomainException("invoice_not_found", "Khong tim thay hoa don.");
            EnsureStatus(invoice, InvoiceStatus.Issued, "Chi co the ghi nhan thanh toan hoa don da phat hanh.");
            var before = ToView(invoice);
            var conversions = await ValidateSnapshotAsync(invoice, unitOfWork.Transaction, cancellationToken);

            var changed = await invoiceRepository.ChangeStatusAsync(
                id,
                InvoiceStatus.Paid,
                invoice.IssuedAt,
                request.PaidAt,
                request.PaymentReference,
                userContext.UserId,
                unitOfWork.Transaction,
                cancellationToken);
            if (changed != 1) throw DomainException.Conflict("invoice_changed", "Hoa don da thay doi.");
            var paid = await conversionRepository.MarkPaidAsync(conversions.Select(item => item.Id).ToArray(), userContext.UserId, unitOfWork.Transaction, cancellationToken);
            if (paid != conversions.Count) throw DomainException.Conflict("invoice_conversion_changed", "Du lieu don hang da thay doi.");
            foreach (var conversion in conversions)
                await QueueConversionPaidAsync(conversion, unitOfWork.Transaction, cancellationToken);

            invoice.Status = InvoiceStatus.Paid;
            invoice.PaidAt = request.PaidAt;
            invoice.PaymentReference = request.PaymentReference;
            await WriteAuditAsync(AuditActions.MarkPaid, id, before, ToView(invoice), unitOfWork.Transaction, cancellationToken);
            await QueueNotificationAsync(invoice, "invoice.paid", "info", unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    // Hủy hóa đơn theo trạng thái và giải phóng các dòng giữ chỗ.
    public Task CancelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ChangeStatusAsync(id, InvoiceStatus.Cancelled, AuditActions.Cancel, null, null, null, cancellationToken);
    }

    // Lấy các dòng hoa hồng của hóa đơn.
    public async Task<IReadOnlyList<InvoiceLineView>> GetLinesAsync(Guid id, CancellationToken cancellationToken = default)
    {
        _ = await GetAsync(id, cancellationToken) ?? throw DomainException.NotFound("invoice_not_found", "Khong tim thay hoa don.");
        var lines = await invoiceLineRepository.GetByInvoiceIdAsync(id, cancellationToken);
        return lines.Select(line => new InvoiceLineView(
            line.Id,
            line.InvoiceId,
            line.ConversionId,
            line.OrderId,
            line.OrderAmount,
            line.CommissionAmount, line.Currency)).ToArray();
    }

    private async Task ChangeStatusAsync(
        Guid id,
        InvoiceStatus status,
        string action,
        DateTime? issuedAt,
        DateTime? paidAt,
        string? paymentReference,
        CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var invoice = await invoiceRepository.GetForUpdateAsync(id, unitOfWork.Transaction, cancellationToken)
                ?? throw new DomainException("invoice_not_found", "Khong tim thay hoa don.");
            ValidateStatusTransition(invoice, status);
            if (status == InvoiceStatus.Issued)
                await ValidateSnapshotAsync(invoice, unitOfWork.Transaction, cancellationToken);
            var before = ToView(invoice);

            var changed = await invoiceRepository.ChangeStatusAsync(
                id,
                status,
                issuedAt,
                paidAt,
                paymentReference,
                userContext.UserId,
                unitOfWork.Transaction,
                cancellationToken);

            if (changed != 1) throw DomainException.Conflict("invoice_changed", "Hoa don da thay doi.");
            if (status == InvoiceStatus.Cancelled)
                await invoiceLineRepository.ReleaseAsync(id, unitOfWork.Transaction, cancellationToken);
            invoice.Status = status;
            invoice.IssuedAt = issuedAt ?? invoice.IssuedAt;
            invoice.PaidAt = paidAt ?? invoice.PaidAt;
            invoice.PaymentReference = paymentReference ?? invoice.PaymentReference;
            await WriteAuditAsync(action, id, before, ToView(invoice), unitOfWork.Transaction, cancellationToken);
            await QueueNotificationAsync(
                invoice,
                status switch
                {
                    InvoiceStatus.Issued => "invoice.issued",
                    InvoiceStatus.Cancelled => "invoice.cancelled",
                    _ => "invoice.changed"
                },
                status == InvoiceStatus.Cancelled ? "warning" : "info",
                unitOfWork.Transaction,
                cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private Task WriteAuditAsync(
        string action,
        Guid invoiceId,
        object? before,
        object? after,
        System.Data.IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var audit = new S2S.Core.Model.Audit.AuditLogEntity
        {
            Id = Guid.NewGuid(),
            ActorId = userContext.UserId,
            ActorRole = userContext.Role,
            Action = action,
            ObjectType = nameof(InvoiceEntity),
            ObjectId = invoiceId.ToString(),
            BeforeJson = before is null ? null : System.Text.Json.JsonSerializer.Serialize(before),
            AfterJson = after is null ? null : System.Text.Json.JsonSerializer.Serialize(after),
            IpAddress = userContext.IpAddress,
            UserAgent = userContext.UserAgent,
            CorrelationId = userContext.CorrelationId,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = userContext.UserId
        };

        return auditLogRepository.InsertAsync(audit, transaction, cancellationToken);
    }

    private Task QueueNotificationAsync(
        InvoiceEntity invoice,
        string eventType,
        string severity,
        System.Data.IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var notification = new NotificationRequestedV1(
            Guid.NewGuid(),
            $"invoice:{invoice.Id:D}:{eventType}:{now.Ticks}",
            eventType,
            "invoice",
            severity,
            [invoice.PublisherId],
            "invoice.changed",
            new Dictionary<string, string?>
            {
                ["invoiceId"] = invoice.Id.ToString("D"),
                ["status"] = invoice.Status.ToString(),
                ["totalAmount"] = invoice.TotalAmount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            },
            "/invoices",
            "invoice",
            invoice.Id,
            now,
            userContext.CorrelationId);
        return outboxMessageRepository.AddAsync(new OutboxMessageEntity
        {
            Id = notification.EventId,
            Topic = KafkaTopics.NotificationRequested,
            MessageKey = invoice.Id.ToString(),
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(notification),
            OccurredAt = now,
            CreatedAt = now,
            CreatedBy = userContext.UserId
        }, transaction, cancellationToken);
    }

    // Kiểm tra lại dữ liệu chốt vì trạng thái hoặc số tiền của đơn có thể đã thay đổi.
    private async Task<IReadOnlyList<ConversionEntity>> ValidateSnapshotAsync(
        InvoiceEntity invoice, System.Data.IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var lines = await invoiceLineRepository.GetForInvoiceAsync(invoice.Id, transaction, cancellationToken);
        var conversions = await conversionRepository.GetForUpdateAsync(lines.Select(line => line.ConversionId).ToArray(), transaction, cancellationToken);
        var byId = conversions.ToDictionary(item => item.Id);
        var valid = lines.Count > 0 && lines.Count == conversions.Count
            && lines.Select(line => line.ConversionId).Distinct().Count() == lines.Count
            && invoice.TotalAmount == lines.Sum(line => line.CommissionAmount)
            && lines.All(line => byId.TryGetValue(line.ConversionId, out var conversion)
                && conversion.PublisherId == invoice.PublisherId
                && conversion.Status is ConversionStatus.Approved or ConversionStatus.PartiallyRefunded
                && conversion.CommissionAmount > 0
                && conversion.OrderId == line.OrderId
                && conversion.OrderAmount == line.OrderAmount
                && conversion.CommissionAmount == line.CommissionAmount
                && conversion.Currency == invoice.Currency && line.Currency == invoice.Currency);
        if (!valid) throw DomainException.Conflict("invoice_snapshot_mismatch", "So tien, tien te hoac trang thai don hang khong khop hoa don. Hay huy va lap lai hoa don.");
        return conversions;
    }

    private Task QueueConversionPaidAsync(ConversionEntity conversion, System.Data.IDbTransaction transaction, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var message = new ConversionChangedEvent(conversion.Id, conversion.CampaignId, conversion.PublisherId,
            conversion.OrderId, AuditActions.MarkPaid, conversion.Status, ConversionStatus.Paid,
            conversion.OrderAmount, conversion.OrderAmount, conversion.CommissionAmount, conversion.CommissionAmount,
            conversion.RefundedAmount, conversion.Currency, "Invoice paid", userContext.UserId, now)
            { CorrelationId = userContext.CorrelationId };
        return outboxMessageRepository.AddAsync(new OutboxMessageEntity
        {
            Id = message.EventId, Topic = KafkaTopics.ConversionPaid, MessageKey = conversion.Id.ToString(),
            PayloadJson = JsonSerializer.Serialize(message, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            OccurredAt = now, CreatedAt = now, CreatedBy = userContext.UserId
        }, transaction, cancellationToken);
    }

    private static string NormalizeCurrency(string? currency)
    {
        var normalized = currency?.Trim().ToUpperInvariant();
        if (normalized is null || normalized.Length is < 3 or > 10 || normalized.Any(ch => ch is < 'A' or > 'Z'))
            throw new DomainException("invalid_currency", "Ma tien te khong hop le.");
        return normalized;
    }

    private static void ValidatePeriod(DateOnly periodFrom, DateOnly periodTo)
    {
        if (periodTo < periodFrom)
        {
            throw new DomainException("invalid_invoice_period", "Ngay ket thuc phai lon hon hoac bang ngay bat dau.");
        }
    }

    private static void ValidateStatusTransition(InvoiceEntity invoice, InvoiceStatus nextStatus)
    {
        if (nextStatus == InvoiceStatus.Issued)
        {
            EnsureStatus(invoice, InvoiceStatus.Draft, "Chi co the phat hanh hoa don dang nhap.");
        }

        if (nextStatus == InvoiceStatus.Cancelled && invoice.Status == InvoiceStatus.Paid)
        {
            throw new DomainException("invoice_paid", "Khong the huy hoa don da thanh toan.");
        }
    }

    private static void EnsureStatus(InvoiceEntity invoice, InvoiceStatus expectedStatus, string message)
    {
        if (invoice.Status != expectedStatus)
        {
            throw DomainException.Conflict("invalid_invoice_status", message);
        }
    }

    private static InvoiceView ToView(InvoiceEntity entity)
    {
        return new InvoiceView(
            entity.Id,
            entity.PublisherId,
            entity.PeriodFrom,
            entity.PeriodTo,
            entity.TotalAmount,
            entity.Status,
            entity.IssuedAt,
            entity.PaidAt,
            entity.PaymentReference, entity.Currency);
    }
}
