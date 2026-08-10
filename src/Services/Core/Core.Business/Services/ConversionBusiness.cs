using S2S.Contracts.Conversions;
using S2S.Core.Business.Auditing;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Conversions;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Services;

public sealed class ConversionBusiness(
    IConversionRepository conversionRepository,
    IAuditLogRepository auditLogRepository,
    IUnitOfWorkFactory unitOfWorkFactory,
    IUserContext userContext) : IConversionBusiness
{
    public async Task<ConversionView?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var conversion = await conversionRepository.GetByIdAsync(id, cancellationToken);
        return conversion is null ? null : ToView(conversion);
    }

    public async Task<PagedResult<ConversionView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var result = await conversionRepository.GetPagedAsync(filter, cancellationToken);
        return new PagedResult<ConversionView>(
            result.Items.Select(ToView).ToArray(),
            result.PageIndex,
            result.PageSize,
            result.TotalItems);
    }

    public Task ApproveAsync(Guid id, ApproveConversionRequest request, CancellationToken cancellationToken = default)
    {
        return ChangeStatusAsync(id, ConversionStatus.Approved, AuditActions.Approve, request.Note, null, cancellationToken);
    }

    public Task RejectAsync(Guid id, RejectConversionRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            throw new DomainException("reject_reason_required", "Ly do tu choi khong duoc de trong.");
        }

        return ChangeStatusAsync(id, ConversionStatus.Rejected, AuditActions.Reject, null, request.Reason, cancellationToken);
    }

    public async Task BulkApproveAsync(BulkApproveConversionsRequest request, CancellationToken cancellationToken = default)
    {
        if (request.ConversionIds.Count == 0)
        {
            throw new DomainException("conversion_ids_required", "Danh sach conversion khong duoc de trong.");
        }

        var conversions = await conversionRepository.GetByIdsAsync(request.ConversionIds, cancellationToken);
        var missingIds = request.ConversionIds.Except(conversions.Select(item => item.Id)).ToArray();

        if (missingIds.Length > 0)
        {
            throw new DomainException("conversion_not_found", "Co conversion khong ton tai.");
        }

        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            foreach (var conversion in conversions)
            {
                EnsurePending(conversion);
                var before = ToView(conversion);
                await conversionRepository.ChangeStatusAsync(
                    conversion.Id,
                    ConversionStatus.Approved,
                    userContext.UserId,
                    request.Note,
                    null,
                    unitOfWork.Transaction,
                    cancellationToken);

                conversion.Status = ConversionStatus.Approved;
                conversion.ApprovalNote = request.Note;
                conversion.ReviewedBy = userContext.UserId;
                conversion.ReviewedAt = DateTime.UtcNow;
                await WriteAuditAsync(AuditActions.Approve, conversion.Id, before, ToView(conversion), unitOfWork.Transaction, cancellationToken);
            }

            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task ChangeStatusAsync(
        Guid id,
        ConversionStatus status,
        string action,
        string? approvalNote,
        string? rejectionReason,
        CancellationToken cancellationToken)
    {
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var conversion = await conversionRepository.GetByIdAsync(id, cancellationToken)
                ?? throw new DomainException("conversion_not_found", "Khong tim thay conversion.");
            EnsurePending(conversion);
            var before = ToView(conversion);

            await conversionRepository.ChangeStatusAsync(
                id,
                status,
                userContext.UserId,
                approvalNote,
                rejectionReason,
                unitOfWork.Transaction,
                cancellationToken);

            conversion.Status = status;
            conversion.ApprovalNote = approvalNote;
            conversion.RejectionReason = rejectionReason;
            conversion.ReviewedBy = userContext.UserId;
            conversion.ReviewedAt = DateTime.UtcNow;
            await WriteAuditAsync(action, id, before, ToView(conversion), unitOfWork.Transaction, cancellationToken);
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
        Guid conversionId,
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
            ObjectType = nameof(ConversionEntity),
            ObjectId = conversionId.ToString(),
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

    private static void EnsurePending(ConversionEntity conversion)
    {
        if (conversion.Status != ConversionStatus.Pending)
        {
            throw new DomainException("conversion_not_pending", "Chi co the duyet hoac tu choi conversion dang cho xu ly.");
        }
    }

    private static ConversionView ToView(ConversionEntity entity)
    {
        return new ConversionView(
            entity.Id,
            entity.ClickId,
            entity.CampaignId,
            entity.OrderId,
            entity.OrderAmount,
            entity.CommissionAmount,
            entity.FraudScore,
            entity.Status,
            entity.ConvertedAt);
    }
}
