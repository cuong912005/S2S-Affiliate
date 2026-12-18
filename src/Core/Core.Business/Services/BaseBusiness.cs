using System.Text.Json;
using S2S.Contracts.Common;
using S2S.Core.Business.Auditing;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.Model.Audit;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.Business.Services;

public abstract class BaseBusiness<TEntity, TKey, TCreateDto, TUpdateDto, TViewDto>(
    IBaseRepository<TEntity, TKey> repository,
    IAuditLogRepository auditLogRepository,
    IUnitOfWorkFactory unitOfWorkFactory,
    IUserContext userContext)
    : IBaseBusiness<TEntity, TKey, TCreateDto, TUpdateDto, TViewDto>, IAuditableBusiness
    where TEntity : BaseEntity<TKey>
    where TUpdateDto : VersionedRequest
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // Lấy chi tiết bản ghi theo mã định danh.
    public virtual async Task<TViewDto?> GetAsync(TKey id, CancellationToken cancellationToken = default)
    {
        await AuthorizeReadAsync(id, cancellationToken);
        var entity = await repository.GetByIdAsync(id, cancellationToken);
        return entity is null ? default : ToViewDto(entity);
    }

    // Lấy dữ liệu phân trang theo bộ lọc.
    public virtual async Task<PagedResult<TViewDto>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        await AuthorizeReadListAsync(filter, cancellationToken);
        var result = await repository.GetPagedAsync(filter, cancellationToken);
        var items = result.Items.Select(ToViewDto).ToArray();
        return new PagedResult<TViewDto>(items, result.PageIndex, result.PageSize, result.TotalItems);
    }

    // Lưu dữ liệu và audit cùng giao dịch để lịch sử phản ánh đúng thao tác đã commit.
    public virtual async Task<TKey> CreateAsync(TCreateDto dto, CancellationToken cancellationToken = default)
    {
        await BeforeCreateAsync(dto, cancellationToken);
        await AuthorizeCreateAsync(dto, cancellationToken);
        await ValidateCreateAsync(dto, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var entity = CreateEntity(dto);
            entity.CreatedAt = DateTime.UtcNow;
            entity.CreatedBy = userContext.UserId;
            var id = await repository.InsertAsync(entity, unitOfWork.Transaction, cancellationToken);
            entity.Id = id;

            await WriteAuditAsync(
                new AuditContext(AuditActions.Create, typeof(TEntity).Name, id?.ToString() ?? string.Empty, null, entity),
                unitOfWork.Transaction,
                cancellationToken);

            await AfterCreateAsync(entity, unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
            return id;
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    // Kiểm tra quyền và phiên bản trước khi sửa để ngăn truy cập chéo và ghi đè dữ liệu mới.
    public virtual async Task UpdateAsync(TKey id, TUpdateDto dto, CancellationToken cancellationToken = default)
    {
        await BeforeUpdateAsync(id, dto, cancellationToken);
        await AuthorizeUpdateAsync(id, dto, cancellationToken);
        await ValidateUpdateAsync(id, dto, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var entity = await repository.GetByIdAsync(id, cancellationToken)
                ?? throw NotFound(id);
            ConcurrencyGuard.EnsureCurrent(entity, dto.RowVersion);
            var before = CloneForAudit(entity);

            ApplyUpdate(entity, dto);
            entity.UpdatedAt = DateTime.UtcNow;
            entity.UpdatedBy = userContext.UserId;
            await repository.UpdateAsync(entity, unitOfWork.Transaction, cancellationToken);

            await WriteAuditAsync(
                new AuditContext(AuditActions.Update, typeof(TEntity).Name, id?.ToString() ?? string.Empty, before, entity),
                unitOfWork.Transaction,
                cancellationToken);

            await AfterUpdateAsync(entity, unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    // Xóa mềm vẫn cần kiểm tra phiên bản và audit vì dữ liệu còn phục vụ truy vết.
    public virtual async Task DeleteAsync(TKey id, string? rowVersion, CancellationToken cancellationToken = default)
    {
        await AuthorizeDeleteAsync(id, cancellationToken);

        await using var unitOfWork = await unitOfWorkFactory.BeginAsync(cancellationToken: cancellationToken);

        try
        {
            var entity = await repository.GetByIdAsync(id, cancellationToken)
                ?? throw NotFound(id);
            ConcurrencyGuard.EnsureCurrent(entity, rowVersion);
            var before = CloneForAudit(entity);

            await repository.SoftDeleteAsync(entity, unitOfWork.Transaction, cancellationToken);

            await WriteAuditAsync(
                new AuditContext(AuditActions.Delete, typeof(TEntity).Name, id?.ToString() ?? string.Empty, before, null),
                unitOfWork.Transaction,
                cancellationToken);

            await AfterDeleteAsync(entity, unitOfWork.Transaction, cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public virtual Task WriteAuditAsync(AuditContext context, System.Data.IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        var auditLog = new AuditLogEntity
        {
            Id = Guid.NewGuid(),
            ActorId = userContext.UserId,
            ActorRole = userContext.Role,
            Action = context.Action,
            ObjectType = context.ObjectType,
            ObjectId = context.ObjectId,
            BeforeJson = context.Before is null ? null : JsonSerializer.Serialize(context.Before, JsonOptions),
            AfterJson = context.After is null ? null : JsonSerializer.Serialize(context.After, JsonOptions),
            IpAddress = userContext.IpAddress,
            UserAgent = userContext.UserAgent,
            CorrelationId = userContext.CorrelationId,
            CreatedAt = DateTime.UtcNow,
            CreatedBy = userContext.UserId
        };

        return auditLogRepository.InsertAsync(auditLog, transaction, cancellationToken);
    }

    protected abstract TEntity CreateEntity(TCreateDto dto);

    protected abstract void ApplyUpdate(TEntity entity, TUpdateDto dto);

    protected abstract TViewDto ToViewDto(TEntity entity);

    protected virtual Task BeforeCreateAsync(TCreateDto dto, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task BeforeUpdateAsync(TKey id, TUpdateDto dto, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task AuthorizeReadAsync(TKey id, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task AuthorizeReadListAsync(QueryFilter filter, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task AuthorizeCreateAsync(TCreateDto dto, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task AuthorizeUpdateAsync(TKey id, TUpdateDto dto, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task AuthorizeDeleteAsync(TKey id, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task ValidateCreateAsync(TCreateDto dto, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task ValidateUpdateAsync(TKey id, TUpdateDto dto, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task AfterCreateAsync(TEntity entity, System.Data.IDbTransaction transaction, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task AfterUpdateAsync(TEntity entity, System.Data.IDbTransaction transaction, CancellationToken cancellationToken) => Task.CompletedTask;

    protected virtual Task AfterDeleteAsync(TEntity entity, System.Data.IDbTransaction transaction, CancellationToken cancellationToken) => Task.CompletedTask;

    // Chụp bản độc lập để chỉnh entity không làm thay đổi ảnh trước trong audit.
    private static object CloneForAudit(TEntity entity)
    {
        var json = JsonSerializer.Serialize(entity, JsonOptions);
        return JsonSerializer.Deserialize<TEntity>(json, JsonOptions) ?? entity;
    }

    private static KeyNotFoundException NotFound(TKey id)
    {
        return new KeyNotFoundException($"{typeof(TEntity).Name} with id '{id}' was not found.");
    }
}
