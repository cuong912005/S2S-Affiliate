using System.Data;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using S2S.Contracts.Common;
using S2S.Core.Business.Concurrency;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Services;
using S2S.Core.DataAccess.Repositories;
using S2S.Core.DataAccess.Repositories.Audit;
using S2S.Core.DataAccess.Repositories.Users;
using S2S.Core.Model.Users;
using S2S.Infrastructure.Database;
using S2S.Infrastructure.Middleware;
using S2S.SharedKernel.Attributes;
using S2S.SharedKernel.Entities;
using S2S.SharedKernel.Exceptions;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class OptimisticConcurrencyTests : IAsyncLifetime
{
    private readonly string _schema = $"concurrency_{Guid.NewGuid():N}";
    private readonly string _connectionString = Environment.GetEnvironmentVariable("INTEGRATION_CORE_DB")
        ?? "Host=localhost;Port=55432;Database=s2s_core_test;Username=s2s;Password=s2s_test_password";
    private DapperDbExecutor _db = null!;
    private UnitOfWorkFactory _transactions = null!;

    public async Task InitializeAsync()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await connection.ExecuteAsync($"create schema {_schema}");
        var factory = new NpgsqlConnectionFactory(new NpgsqlConnectionStringBuilder(_connectionString) { SearchPath = _schema }.ConnectionString);
        _db = new DapperDbExecutor(factory);
        _transactions = new UnitOfWorkFactory(factory);
        await _db.ExecuteScriptAsync("""
            create table concurrency_records (
                id uuid primary key, name text not null,
                created_at timestamptz not null, created_by uuid,
                updated_at timestamptz, updated_by uuid,
                is_deleted boolean not null default false, row_version bytea
            );
            create table audit_logs (
                id uuid primary key, actor_id uuid, actor_role text, action text,
                object_type text, object_id text, before_json text, after_json text,
                ip_address text, user_agent text, correlation_id text,
                created_at timestamptz not null, created_by uuid,
                updated_at timestamptz, updated_by uuid,
                is_deleted boolean not null default false, row_version bytea
            );
            create table user_settings (
                id uuid primary key, user_id uuid not null unique,
                locale text, timezone text, email_notifications_enabled boolean,
                weekly_report_enabled boolean, product_updates_enabled boolean,
                created_at timestamptz not null, created_by uuid,
                updated_at timestamptz, updated_by uuid,
                is_deleted boolean not null default false, row_version bytea
            );
            """);
    }

    public async Task DisposeAsync()
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        // Bộ thiết lập kiểm thử tự tạo tên lược đồ mà không dùng dữ liệu đầu vào của người dùng.
        await connection.ExecuteAsync($"drop schema {_schema} cascade");
    }

    [Fact]
    public async Task OldFormSubmittedAfterAnotherSave_Returns409AndPreservesFirstSave()
    {
        var business = Business();
        var id = await business.CreateAsync(new EditRequest("Original"));
        var userA = (await business.GetAsync(id))!;
        var userB = (await business.GetAsync(id))!;

        await business.UpdateAsync(id, new EditRequest("Saved by A") { RowVersion = userA.RowVersion });
        var response = await HttpResponseAsync(() => business.UpdateAsync(id, new EditRequest("Old form from B") { RowVersion = userB.RowVersion }));

        Assert.Equal(409, response.Status);
        Assert.Equal("concurrency_conflict", response.Code);
        Assert.Equal("Saved by A", (await business.GetAsync(id))!.Name);
        Assert.Equal(1, await UpdateAuditCountAsync());

        var fresh = (await business.GetAsync(id))!;
        Assert.NotEqual(userB.RowVersion, fresh.RowVersion);
        await business.UpdateAsync(id, new EditRequest("Reviewed latest data") { RowVersion = fresh.RowVersion });
        Assert.Equal("Reviewed latest data", (await business.GetAsync(id))!.Name);
    }

    [Fact]
    public async Task TwoRequestsReadSameVersion_OnlyOneCommits()
    {
        var business = Business();
        var id = await business.CreateAsync(new EditRequest("Original"));
        var snapshot = (await business.GetAsync(id))!;
        // Giữ cả hai yêu cầu sau SELECT, trước lúc kiểm tra phiên bản và chạy UPDATE.
        var concurrentBusiness = Business(new ReadBarrier(2));
        var results = await Task.WhenAll(
            HttpResponseAsync(() => concurrentBusiness.UpdateAsync(id, new EditRequest("A") { RowVersion = snapshot.RowVersion })),
            HttpResponseAsync(() => concurrentBusiness.UpdateAsync(id, new EditRequest("B") { RowVersion = snapshot.RowVersion })));

        Assert.Single(results, result => result.Status == 200);
        Assert.Single(results, result => result.Status == 409 && result.Code == "concurrency_conflict");
        Assert.Contains((await business.GetAsync(id))!.Name, new[] { "A", "B" });
        Assert.Equal(1, await UpdateAuditCountAsync());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task MissingVersion_CannotBypassProtection(string? token)
    {
        var business = Business();
        var id = await business.CreateAsync(new EditRequest("Original"));
        var response = await HttpResponseAsync(() => business.UpdateAsync(id, new EditRequest("Overwrite") { RowVersion = token }));

        Assert.Equal(400, response.Status);
        Assert.Equal("row_version_required", response.Code);
        Assert.Equal("Original", (await business.GetAsync(id))!.Name);
        Assert.Equal(0, await UpdateAuditCountAsync());
    }

    [Fact]
    public async Task LegacyNullVersion_FirstEditSucceedsAndOldSnapshotIsRejected()
    {
        var business = Business();
        var id = await business.CreateAsync(new EditRequest("Legacy"));
        await _db.ExecuteCommandAsync("update concurrency_records set row_version = null where id = @id", new { id });
        var snapshot = (await business.GetAsync(id))!;
        Assert.Equal("unversioned", snapshot.RowVersion);

        await business.UpdateAsync(id, new EditRequest("First edit") { RowVersion = snapshot.RowVersion });
        var response = await HttpResponseAsync(() => business.UpdateAsync(id, new EditRequest("Stale edit") { RowVersion = snapshot.RowVersion }));

        Assert.Equal(409, response.Status);
        Assert.Equal("First edit", (await business.GetAsync(id))!.Name);
    }

    [Fact]
    public async Task DeleteUsingOldSnapshot_DoesNotRemoveUpdatedRecord()
    {
        var business = Business();
        var id = await business.CreateAsync(new EditRequest("Original"));
        var snapshot = (await business.GetAsync(id))!;
        await business.UpdateAsync(id, new EditRequest("Updated") { RowVersion = snapshot.RowVersion });

        var response = await HttpResponseAsync(() => business.DeleteAsync(id, snapshot.RowVersion));

        Assert.Equal(409, response.Status);
        Assert.Equal("Updated", (await business.GetAsync(id))!.Name);
    }

    [Fact]
    public async Task ConcurrentInitialSettingsSaves_DoNotOverwriteEachOther()
    {
        var repository = new UserSettingsRepository(_db);
        var userId = Guid.NewGuid();
        var first = NewSettings(userId, "vi-VN");
        var second = NewSettings(userId, "en-US");
        var responses = await Task.WhenAll(
            HttpResponseAsync(() => repository.UpsertAsync(first)),
            HttpResponseAsync(() => repository.UpsertAsync(second)));

        Assert.Single(responses, response => response.Status == 200);
        Assert.Single(responses, response => response.Status == 409);
        var saved = (await repository.GetByUserIdAsync(userId))!;
        Assert.NotNull(saved.RowVersion);
        Assert.Equal(responses[0].Status == 200 ? first.Locale : second.Locale, saved.Locale);
    }

    [Fact]
    public async Task SettingsUpdateUsingOldVersion_IsRejected()
    {
        var repository = new UserSettingsRepository(_db);
        var first = NewSettings(Guid.NewGuid(), "vi-VN");
        await repository.UpsertAsync(first);
        var stale = (await repository.GetByUserIdAsync(first.UserId))!;
        first.Locale = "en-US";
        await repository.UpsertAsync(first);
        stale.Locale = "stale";

        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => repository.UpsertAsync(stale));
        Assert.Equal("en-US", (await repository.GetByUserIdAsync(first.UserId))!.Locale);
    }

    private EditBusiness Business(ReadBarrier? barrier = null) =>
        new(new EditRepository(_db, barrier), new AuditLogRepository(_db), _transactions, new TestUserContext());

    private Task<int> UpdateAuditCountAsync() =>
        _db.QuerySingleAsync<int>("select count(*)::int from audit_logs where action = 'update'");

    private static UserSettingsEntity NewSettings(Guid userId, string locale) =>
        new() { Id = Guid.NewGuid(), UserId = userId, Locale = locale, CreatedAt = DateTime.UtcNow };

    private static async Task<(int Status, string? Code)> HttpResponseAsync(Func<Task> operation)
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var middleware = new ExceptionHandlingMiddleware(_ => operation(), NullLogger<ExceptionHandlingMiddleware>.Instance);
        await middleware.InvokeAsync(context);
        context.Response.Body.Position = 0;
        if (context.Response.StatusCode == 200) return (200, null);
        using var response = await JsonDocument.ParseAsync(context.Response.Body);
        return (context.Response.StatusCode, response.RootElement.GetProperty("errorCode").GetString());
    }

    [TableName("concurrency_records")]
    public sealed class EditEntity : BaseEntity<Guid>
    {
        public string Name { get; set; } = string.Empty;
    }

    public sealed record EditRequest(string Name) : VersionedRequest;
    public sealed record EditView(string Name) : VersionedView;

    private sealed class EditRepository(IDbExecutor db, ReadBarrier? barrier)
        : BaseRepository<EditEntity, Guid>(db), IBaseRepository<EditEntity, Guid>
    {
        async Task<EditEntity?> IBaseRepository<EditEntity, Guid>.GetByIdAsync(Guid id, CancellationToken cancellationToken)
        {
            var entity = await GetByIdAsync(id, cancellationToken);
            if (barrier is not null) await barrier.WaitAsync();
            return entity;
        }
    }

    private sealed class EditBusiness(IBaseRepository<EditEntity, Guid> repository, IAuditLogRepository audit, IUnitOfWorkFactory transactions, IUserContext user)
        : BaseBusiness<EditEntity, Guid, EditRequest, EditRequest, EditView>(repository, audit, transactions, user)
    {
        protected override EditEntity CreateEntity(EditRequest dto) => new() { Name = dto.Name };
        protected override void ApplyUpdate(EditEntity entity, EditRequest dto) => entity.Name = dto.Name;
        protected override EditView ToViewDto(EditEntity entity) => new(entity.Name) { RowVersion = ConcurrencyGuard.Encode(entity.RowVersion) };
    }

    private sealed class ReadBarrier(int readers)
    {
        private int _remaining = readers;
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task WaitAsync()
        {
            if (Interlocked.Decrement(ref _remaining) == 0) _release.SetResult();
            await _release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private sealed class TestUserContext : IUserContext
    {
        public Guid? UserId { get; } = Guid.NewGuid();
        public string? Email => null;
        public string Role => "Admin";
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string>();
        public string? IpAddress => null;
        public string? UserAgent => null;
        public string CorrelationId => "concurrency-test";
    }
}
