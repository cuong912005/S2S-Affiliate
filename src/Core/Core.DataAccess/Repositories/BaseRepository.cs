using System.Data;
using System.Security.Cryptography;
using Dapper;
using S2S.Core.DataAccess.Mapping;
using S2S.Core.DataAccess.Query;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Exceptions;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.DataAccess.Repositories;

public abstract class BaseRepository<TEntity, TKey>(IDbExecutor dbExecutor) : IBaseRepository<TEntity, TKey>
    where TEntity : BaseEntity<TKey>
{
    private const int RowVersionSize = 16;

    protected EntityMap Map { get; } = EntityMap.Create<TEntity>();

    // Đọc một bản ghi chưa xóa từ bảng hoặc view theo khóa chính.
    public Task<TEntity?> GetByIdAsync(TKey id, CancellationToken cancellationToken = default)
    {
        var sql = $"select * from {Map.ReadSourceName} where {Map.PrimaryKeyColumn} = @id and is_deleted = false";
        return dbExecutor.QuerySingleAsync<TEntity>(sql, new { id }, cancellationToken: cancellationToken);
    }

    public Task<IReadOnlyList<TEntity>> GetListAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var query = new SqlQueryBuilder(Map).BuildSelect(filter, includePaging: false);
        return dbExecutor.QueryAsync<TEntity>(query.Sql, query.Parameters, cancellationToken: cancellationToken);
    }

    // Lấy một trang dữ liệu và tổng số bản ghi khớp bộ lọc.
    public async Task<PagedResult<TEntity>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var builder = new SqlQueryBuilder(Map);
        var selectQuery = builder.BuildSelect(filter);
        var countQuery = builder.BuildCount(filter);
        var items = await dbExecutor.QueryAsync<TEntity>(selectQuery.Sql, selectQuery.Parameters, cancellationToken: cancellationToken);
        var totalItems = await dbExecutor.QuerySingleAsync<long>(countQuery.Sql, countQuery.Parameters, cancellationToken: cancellationToken);

        return new PagedResult<TEntity>(items, filter.PageIndex, filter.PageSize, totalItems);
    }

    // Chèn bản ghi bằng tham số SQL và trả về khóa chính.
    public async Task<TKey> InsertAsync(TEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        if (EqualityComparer<TKey>.Default.Equals(entity.Id, default))
        {
            TrySetDefaultId(entity);
        }

        entity.CreatedAt = entity.CreatedAt == default ? DateTime.UtcNow : entity.CreatedAt;
        entity.RowVersion = CreateRowVersion();

        var writableProperties = Map.Properties.ToArray();
        var columns = writableProperties.Select(property => Map.GetColumnName(property.Name)).ToArray();
        var values = writableProperties.Select(property => $"@{property.Name}").ToArray();
        var sql = $"""
            insert into {Map.TableName} ({string.Join(", ", columns)})
            values ({string.Join(", ", values)})
            returning {Map.PrimaryKeyColumn}
            """;

        var id = await dbExecutor.QuerySingleAsync<TKey>(sql, entity, transaction, cancellationToken);
        return id!;
    }

    // So phiên bản trong chính lệnh UPDATE để hai request không cùng ghi đè một bản dữ liệu.
    public async Task<int> UpdateAsync(TEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        entity.UpdatedAt = DateTime.UtcNow;
        var originalRowVersion = entity.RowVersion;
        var nextRowVersion = CreateRowVersion();

        var setClauses = Map.Properties
            .Where(property => property != Map.PrimaryKey)
            .Where(property => !string.Equals(property.Name, nameof(BaseEntity<TKey>.CreatedAt), StringComparison.OrdinalIgnoreCase))
            .Where(property => !string.Equals(property.Name, nameof(BaseEntity<TKey>.CreatedBy), StringComparison.OrdinalIgnoreCase))
            .Where(property => !string.Equals(property.Name, nameof(BaseEntity<TKey>.RowVersion), StringComparison.OrdinalIgnoreCase))
            .Select(property => $"{Map.GetColumnName(property.Name)} = @{property.Name}")
            .Append($"{Map.GetColumnName(nameof(BaseEntity<TKey>.RowVersion))} = @NextRowVersion");

        var sql = $"""
            update {Map.TableName}
            set {string.Join(", ", setClauses)}
            where {Map.PrimaryKeyColumn} = @{Map.PrimaryKey.Name}
              and is_deleted = false
              and {Map.GetColumnName(nameof(BaseEntity<TKey>.RowVersion))} is not distinct from @OriginalRowVersion
            """;

        var parameters = new DynamicParameters(entity);
        parameters.Add("OriginalRowVersion", originalRowVersion);
        parameters.Add("NextRowVersion", nextRowVersion);

        var affectedRows = await dbExecutor.ExecuteCommandAsync(sql, parameters, transaction, cancellationToken);
        EnsureSingleRowChanged(affectedRows, entity.Id);
        entity.RowVersion = nextRowVersion;
        return affectedRows;
    }

    // Giữ bản ghi cho truy vết nhưng đổi phiên bản để request cũ không tiếp tục cập nhật.
    public async Task<int> SoftDeleteAsync(TEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        var updatedAt = DateTime.UtcNow;
        var nextRowVersion = CreateRowVersion();
        var sql = $"""
            update {Map.TableName}
            set is_deleted = true, updated_at = @UpdatedAt, row_version = @NextRowVersion
            where {Map.PrimaryKeyColumn} = @Id
              and is_deleted = false
              and row_version is not distinct from @OriginalRowVersion
            """;

        var affectedRows = await dbExecutor.ExecuteCommandAsync(
            sql,
            new
            {
                entity.Id,
                UpdatedAt = updatedAt,
                OriginalRowVersion = entity.RowVersion,
                NextRowVersion = nextRowVersion
            },
            transaction,
            cancellationToken);

        EnsureSingleRowChanged(affectedRows, entity.Id);
        entity.IsDeleted = true;
        entity.UpdatedAt = updatedAt;
        entity.RowVersion = nextRowVersion;
        return affectedRows;
    }

    public async Task<bool> ExistsAsync(string fieldName, object value, CancellationToken cancellationToken = default)
    {
        if (!Map.TryGetColumnName(fieldName, out var columnName))
        {
            return false;
        }

        var sql = $"select count(1) from {Map.ReadSourceName} where {columnName} = @value and is_deleted = false";
        var count = await dbExecutor.QuerySingleAsync<long>(sql, new { value }, cancellationToken: cancellationToken);
        return count > 0;
    }

    private static void TrySetDefaultId(TEntity entity)
    {
        if (typeof(TKey) == typeof(Guid))
        {
            entity.Id = (TKey)(object)Guid.NewGuid();
        }
    }

    private static byte[] CreateRowVersion() => RandomNumberGenerator.GetBytes(RowVersionSize);

    // Không cập nhật được đúng một dòng được xem là xung đột, thay vì báo lưu thành công.
    private static void EnsureSingleRowChanged(int affectedRows, TKey id)
    {
        if (affectedRows != 1)
        {
            throw new OptimisticConcurrencyException(typeof(TEntity).Name, id);
        }
    }
}
