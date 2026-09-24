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

namespace S2S.Core.Business.Services;

public sealed class InvoiceBusiness(
    IInvoiceRepository invoiceRepository,
    IInvoiceLineRepository invoiceLineRepository,
    IConversionRepository conversionRepository,
    IUserRepository userRepository,
    IAuditLogRepository auditLogRepository,
    IOutboxMessageRepository outboxMessageRepository,
    IUnitOfWorkFactory unitOfWorkFactory,
    IUserContext userContext) : IInvoiceBusiness
{
    public async Task<InvoiceView?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var invoice = await invoiceRepository.GetByIdAsync(id, cancellationToken);
        return invoice is null ? null : ToView(invoice);
    }

    public async Task<PagedResult<InvoiceView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var result = await invoiceRepository.GetPagedAsync(filter, cancellationToken);
        return new PagedResult<InvoiceView>(
            result.Items.Select(ToView).ToArray(),
            result.PageIndex,
            result.PageSize,
            result.TotalItems);
    }

    public async Task<Guid> GenerateAsync(GenerateInvoiceRequest request, CancellationToken cancellationToken = default)
    {
        ValidatePeriod(request.PeriodFrom, request.PeriodTo);
        var publisher = await userRepository.GetByIdAsync(request.PublisherId, cancellationToken)
            ?? throw new DomainException("publisher_not_found", "Khong tim thay publisher.");

        if (publisher.Role != SystemRole.Publisher)
        {
            throw new DomainException("invalid_publisher", "Nguoi dung duoc chon khong phai Publisher.");
        }

        var existed = await invoiceRepository.GetByPublisherPeriodAsync(request.PublisherId, request.PeriodFrom, request.PeriodTo, cancellationToken);

        if (existed is not null)
        {
            return existed.Id;
        }

        var conversions = await conversionRepository.GetApprovedUnpaidByPublisherAsync(
            request.PublisherId,
            request.PeriodFrom,
            request.PeriodTo,
            cancellationToken);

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
            CreatedAt = DateTime.UtcNow,
            CreatedBy = userContext.UserId
        }).ToArray();

        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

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

    public Task IssueAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ChangeStatusAsync(id, InvoiceStatus.Issued, AuditActions.Activate, DateTime.UtcNow, null, null, cancellationToken);
    }

    public async Task MarkPaidAsync(Guid id, MarkInvoicePaidRequest request, CancellationToken cancellationToken = default)
    {
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var invoice = await invoiceRepository.GetByIdAsync(id, cancellationToken)
                ?? throw new DomainException("invoice_not_found", "Khong tim thay hoa don.");
            EnsureStatus(invoice, InvoiceStatus.Issued, "Chi co the ghi nhan thanh toan hoa don da phat hanh.");
            var before = ToView(invoice);
            var lines = await invoiceLineRepository.GetByInvoiceIdAsync(id, cancellationToken);

            await invoiceRepository.ChangeStatusAsync(
                id,
                InvoiceStatus.Paid,
                invoice.IssuedAt,
                request.PaidAt,
                request.PaymentReference,
                userContext.UserId,
                unitOfWork.Transaction,
                cancellationToken);
            await conversionRepository.MarkPaidAsync(lines.Select(line => line.ConversionId).ToArray(), userContext.UserId, unitOfWork.Transaction, cancellationToken);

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

    public Task CancelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return ChangeStatusAsync(id, InvoiceStatus.Cancelled, AuditActions.Cancel, null, null, null, cancellationToken);
    }

    public async Task<IReadOnlyList<InvoiceLineView>> GetLinesAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var lines = await invoiceLineRepository.GetByInvoiceIdAsync(id, cancellationToken);
        return lines.Select(line => new InvoiceLineView(
            line.Id,
            line.InvoiceId,
            line.ConversionId,
            line.OrderId,
            line.OrderAmount,
            line.CommissionAmount)).ToArray();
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
            var invoice = await invoiceRepository.GetByIdAsync(id, cancellationToken)
                ?? throw new DomainException("invoice_not_found", "Khong tim thay hoa don.");
            ValidateStatusTransition(invoice, status);
            var before = ToView(invoice);

            await invoiceRepository.ChangeStatusAsync(
                id,
                status,
                issuedAt,
                paidAt,
                paymentReference,
                userContext.UserId,
                unitOfWork.Transaction,
                cancellationToken);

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
            throw new DomainException("invalid_invoice_status", message);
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
            entity.PaymentReference);
    }
}
