using System.Data;
using Dapper;
using S2S.Core.DataAccess.Repositories;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Exceptions;

namespace Core.UnitTests;

public sealed class BaseRepositoryConcurrencyTests
{
    [Fact]
    public async Task InsertAsync_GeneratesAndPersistsRowVersion()
    {
        var executor = new RecordingDbExecutor { QuerySingleResult = Guid.NewGuid() };
        var repository = new TestRepository(executor);
        var entity = new TestEntity { Name = "new" };

        await repository.InsertAsync(entity);

        Assert.NotNull(entity.RowVersion);
        Assert.Equal(16, entity.RowVersion.Length);
        Assert.Contains("row_version", executor.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Same(entity, executor.Parameters);
    }

    [Fact]
    public async Task UpdateAsync_UsesOriginalRowVersionAndReplacesItAfterSuccess()
    {
        var executor = new RecordingDbExecutor { AffectedRows = 1 };
        var repository = new TestRepository(executor);
        var originalRowVersion = new byte[] { 1, 2, 3 };
        var entity = new TestEntity { Id = Guid.NewGuid(), Name = "changed", RowVersion = originalRowVersion };

        var affectedRows = await repository.UpdateAsync(entity);

        Assert.Equal(1, affectedRows);
        Assert.Contains("row_version is not distinct from @OriginalRowVersion", executor.Sql, StringComparison.OrdinalIgnoreCase);
        var parameters = Assert.IsType<DynamicParameters>(executor.Parameters);
        Assert.Same(originalRowVersion, parameters.Get<byte[]>("OriginalRowVersion"));
        Assert.Equal(parameters.Get<byte[]>("NextRowVersion"), entity.RowVersion);
        Assert.NotEqual(originalRowVersion, entity.RowVersion);
    }

    [Fact]
    public async Task UpdateAsync_WhenVersionIsStale_ThrowsConflictAndKeepsOriginalVersion()
    {
        var executor = new RecordingDbExecutor { AffectedRows = 0 };
        var repository = new TestRepository(executor);
        var originalRowVersion = new byte[] { 4, 5, 6 };
        var entity = new TestEntity { Id = Guid.NewGuid(), Name = "stale", RowVersion = originalRowVersion };

        var exception = await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => repository.UpdateAsync(entity));

        Assert.Equal("concurrency_conflict", exception.Code);
        Assert.Equal(409, exception.StatusCode);
        Assert.Same(originalRowVersion, entity.RowVersion);
    }

    [Fact]
    public async Task SoftDeleteAsync_UsesRowVersionAndUpdatesEntityAfterSuccess()
    {
        var executor = new RecordingDbExecutor { AffectedRows = 1 };
        var repository = new TestRepository(executor);
        var originalRowVersion = new byte[] { 7, 8, 9 };
        var entity = new TestEntity { Id = Guid.NewGuid(), RowVersion = originalRowVersion };

        await repository.SoftDeleteAsync(entity);

        Assert.Contains("row_version is not distinct from @OriginalRowVersion", executor.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.True(entity.IsDeleted);
        Assert.NotNull(entity.UpdatedAt);
        Assert.NotEqual(originalRowVersion, entity.RowVersion);
    }

    [TableName("test_entities")]
    private sealed class TestEntity : BaseEntity<Guid>
    {
        public string Name { get; set; } = string.Empty;
    }

    private sealed class TestRepository(IDbExecutor executor) : BaseRepository<TestEntity, Guid>(executor);

    private sealed class RecordingDbExecutor : IDbExecutor
    {
        public int AffectedRows { get; init; }
        public object? QuerySingleResult { get; init; }
        public string Sql { get; private set; } = string.Empty;
        public object? Parameters { get; private set; }

        public Task<int> ExecuteCommandAsync(string sql, object? parameters = null, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
        {
            Sql = sql;
            Parameters = parameters;
            return Task.FromResult(AffectedRows);
        }

        public Task<T?> QuerySingleAsync<T>(string sql, object? parameters = null, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
        {
            Sql = sql;
            Parameters = parameters;
            return Task.FromResult((T?)QuerySingleResult);
        }

        public Task<IReadOnlyList<T>> QueryAsync<T>(string sql, object? parameters = null, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> ExecuteScriptAsync(string script, object? parameters = null, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<T>> ExecuteProcedureAsync<T>(string procedureName, object? parameters = null, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
