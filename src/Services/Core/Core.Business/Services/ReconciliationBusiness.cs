using S2S.Contracts.Events;
using S2S.Contracts.Reconciliations;
using S2S.Core.Business.Auditing;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories;
using S2S.Core.Model.Audit;
using S2S.Core.Model.Reconciliations;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Kafka;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Events;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Services;

public sealed class ReconciliationBusiness(
    IReconciliationRepository reconciliationRepository,
    IReconciliationItemRepository reconciliationItemRepository,
    ICampaignRepository campaignRepository,
    IAuditLogRepository auditLogRepository,
    IUnitOfWorkFactory unitOfWorkFactory,
    IUserContext userContext,
    IEnumerable<IEventPublisher> eventPublishers) : IReconciliationBusiness
{
    private readonly IEventPublisher? _eventPublisher = eventPublishers.FirstOrDefault();

    public async Task<ReconciliationView?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await reconciliationRepository.GetByIdAsync(id, cancellationToken);
        return entity is null ? null : ToView(entity);
    }

    public async Task<PagedResult<ReconciliationView>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var result = await reconciliationRepository.GetPagedAsync(filter, cancellationToken);
        return new PagedResult<ReconciliationView>(
            result.Items.Select(ToView).ToArray(),
            result.PageIndex,
            result.PageSize,
            result.TotalItems);
    }

    public async Task<Guid> CreateAsync(CreateReconciliationRequest request, CancellationToken cancellationToken = default)
    {
        ValidateRequest(request);
        _ = await campaignRepository.GetByIdAsync(request.CampaignId, cancellationToken)
            ?? throw new DomainException("campaign_not_found", "Khong tim thay chien dich.");

        var entity = new ReconciliationEntity
        {
            Id = Guid.NewGuid(),
            CampaignId = request.CampaignId,
            FromDate = request.FromDate,
            ToDate = request.ToDate,
            FileName = request.FileName,
            ObjectStorageKey = request.ObjectStorageKey,
            Status = AsyncTaskStatus.Pending,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = userContext.UserId
        };

        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var id = await reconciliationRepository.InsertAsync(entity, unitOfWork.Transaction, cancellationToken);
            entity.Id = id;
            await WriteAuditAsync(AuditActions.Import, id, null, ToView(entity), unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            await PublishRequestedAsync(entity, cancellationToken);
            return id;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<IReadOnlyList<ReconciliationItemView>> GetItemsAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var items = await reconciliationItemRepository.GetByReconciliationIdAsync(id, cancellationToken);
        return items.Select(item => new ReconciliationItemView(
            item.Id,
            item.OrderId,
            item.MatchStatus,
            item.Reason,
            item.SystemAmount,
            item.UploadedAmount)).ToArray();
    }

    public async Task ApplyAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var entity = await reconciliationRepository.GetByIdAsync(id, cancellationToken)
                ?? throw new DomainException("reconciliation_not_found", "Khong tim thay doi soat.");

            if (entity.Status != AsyncTaskStatus.Completed)
            {
                throw new DomainException("reconciliation_not_completed", "Chi ap dung duoc doi soat da xu ly xong.");
            }

            await WriteAuditAsync("apply-reconciliation", id, ToView(entity), ToView(entity), unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private async Task PublishRequestedAsync(ReconciliationEntity entity, CancellationToken cancellationToken)
    {
        if (_eventPublisher is null)
        {
            return;
        }

        var message = new ReconciliationRequestedEvent(entity.Id, entity.CampaignId, entity.ObjectStorageKey)
        {
            CorrelationId = userContext.CorrelationId
        };

        await _eventPublisher.PublishAsync(KafkaTopics.ReconciliationRequested, message, entity.Id.ToString(), cancellationToken);
    }

    private Task WriteAuditAsync(
        string action,
        Guid reconciliationId,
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
            ObjectType = nameof(ReconciliationEntity),
            ObjectId = reconciliationId.ToString(),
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

    private static void ValidateRequest(CreateReconciliationRequest request)
    {
        if (request.ToDate < request.FromDate)
        {
            throw new DomainException("invalid_reconciliation_date", "Ngay ket thuc phai lon hon hoac bang ngay bat dau.");
        }

        if (string.IsNullOrWhiteSpace(request.FileName) || string.IsNullOrWhiteSpace(request.ObjectStorageKey))
        {
            throw new DomainException("reconciliation_file_required", "Thong tin file doi soat khong duoc de trong.");
        }
    }

    private static ReconciliationView ToView(ReconciliationEntity entity)
    {
        return new ReconciliationView(
            entity.Id,
            entity.CampaignId,
            entity.FromDate,
            entity.ToDate,
            entity.Status,
            entity.TotalRows,
            entity.MatchedRows,
            entity.MismatchedRows,
            entity.CreatedAt);
    }
}
