using System.Data;
using Dapper;
using S2S.Core.DataAccess.Mapping;
using S2S.Core.DataAccess.Query;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Filtering;
using S2S.SharedKernel.Results;

namespace S2S.Core.DataAccess.Repositories;

public abstract class BaseRepository<TEntity, TKey>(IDbExecutor dbExecutor) : IBaseRepository<TEntity, TKey>
    where TEntity : BaseEntity<TKey>
{
    protected EntityMap Map { get; } = EntityMap.Create<TEntity>();

    public Task<TEntity?> GetByIdAsync(TKey id, CancellationToken cancellationToken = default)
    {
        var sql = $"select * from {Map.TableName} where {Map.PrimaryKeyColumn} = @id and is_deleted = false";
        return dbExecutor.QuerySingleAsync<TEntity>(sql, new { id }, cancellationToken: cancellationToken);
    }

    public Task<IReadOnlyList<TEntity>> GetListAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var query = new SqlQueryBuilder(Map).BuildSelect(filter, includePaging: false);
        return dbExecutor.QueryAsync<TEntity>(query.Sql, query.Parameters, cancellationToken: cancellationToken);
    }

    public async Task<PagedResult<TEntity>> GetPagedAsync(QueryFilter filter, CancellationToken cancellationToken = default)
    {
        var builder = new SqlQueryBuilder(Map);
        var selectQuery = builder.BuildSelect(filter);
        var countQuery = builder.BuildCount(filter);
        var items = await dbExecutor.QueryAsync<TEntity>(selectQuery.Sql, selectQuery.Parameters, cancellationToken: cancellationToken);
        var totalItems = await dbExecutor.QuerySingleAsync<long>(countQuery.Sql, countQuery.Parameters, cancellationToken: cancellationToken);

        return new PagedResult<TEntity>(items, filter.PageIndex, filter.PageSize, totalItems);
    }

    public async Task<TKey> InsertAsync(TEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        if (EqualityComparer<TKey>.Default.Equals(entity.Id, default))
        {
            TrySetDefaultId(entity);
        }

        entity.CreatedAt = entity.CreatedAt == default ? DateTime.UtcNow : entity.CreatedAt;

        var writableProperties = Map.Properties
            .Where(property => !string.Equals(property.Name, nameof(BaseEntity<TKey>.RowVersion), StringComparison.OrdinalIgnoreCase))
            .ToArray();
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

    public Task<int> UpdateAsync(TEntity entity, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        entity.UpdatedAt = DateTime.UtcNow;

        var setClauses = Map.Properties
            .Where(property => property != Map.PrimaryKey)
            .Where(property => !string.Equals(property.Name, nameof(BaseEntity<TKey>.CreatedAt), StringComparison.OrdinalIgnoreCase))
            .Where(property => !string.Equals(property.Name, nameof(BaseEntity<TKey>.CreatedBy), StringComparison.OrdinalIgnoreCase))
            .Where(property => !string.Equals(property.Name, nameof(BaseEntity<TKey>.RowVersion), StringComparison.OrdinalIgnoreCase))
            .Select(property => $"{Map.GetColumnName(property.Name)} = @{property.Name}");

        var sql = $"""
            update {Map.TableName}
            set {string.Join(", ", setClauses)}
            where {Map.PrimaryKeyColumn} = @{Map.PrimaryKey.Name}
            """;

        return dbExecutor.ExecuteCommandAsync(sql, entity, transaction, cancellationToken);
    }

    public Task<int> SoftDeleteAsync(TKey id, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        var sql = $"""
            update {Map.TableName}
            set is_deleted = true, updated_at = @updatedAt
            where {Map.PrimaryKeyColumn} = @id
            """;

        return dbExecutor.ExecuteCommandAsync(sql, new { id, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }

    public async Task<bool> ExistsAsync(string fieldName, object value, CancellationToken cancellationToken = default)
    {
        if (!Map.TryGetColumnName(fieldName, out var columnName))
        {
            return false;
        }

        var sql = $"select count(1) from {Map.TableName} where {columnName} = @value and is_deleted = false";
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
}
