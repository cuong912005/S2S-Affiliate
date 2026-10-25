using Dapper;
using Npgsql;
using S2S.Notification.Api.Persistence;

namespace Core.IntegrationTests;

[Trait("Category", "Integration")]
public sealed class NotificationRepositoryTests : IAsyncLifetime
{
    private readonly string _schema = $"notification_query_{Guid.NewGuid():N}";
    private readonly string _connectionString = Environment.GetEnvironmentVariable("INTEGRATION_CORE_DB")
        ?? "Host=localhost;Port=55432;Database=s2s_core_test;Username=s2s;Password=s2s_test_password";
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _latestId = Guid.Parse("10000000-0000-0000-0000-000000000003");
    private readonly Guid _middleId = Guid.Parse("10000000-0000-0000-0000-000000000002");
    private readonly Guid _oldestId = Guid.Parse("10000000-0000-0000-0000-000000000001");
    private NpgsqlDataSource? _dataSource;
    private NotificationRepository _repository = null!;

    public async Task InitializeAsync()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await connection.ExecuteAsync($"create schema {_schema}");
        _dataSource = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(_connectionString)
        {
            SearchPath = _schema
        }.ConnectionString);
        await using var isolated = await _dataSource.OpenConnectionAsync();
        await isolated.ExecuteAsync("create table users(id uuid primary key)");
        await isolated.ExecuteAsync(await File.ReadAllTextAsync(
            Path.Combine(AppContext.BaseDirectory, "Database", "020_notification.sql")));
        await isolated.ExecuteAsync("""
            insert into users(id) values (@userId), (@otherUserId);
            insert into notifications(id, recipient_user_id, source_event_id, idempotency_key,
                event_type, category, severity, title, body, occurred_at, created_at, read_at)
            values
                (@latestId, @userId, @latestId, 'latest', 'conversion.created', 'conversion',
                 'warning', 'Latest', 'Test', '2026-01-03T00:00:00Z', '2026-01-03T00:00:00Z', null),
                (@middleId, @userId, @middleId, 'middle', 'conversion.created', 'conversion',
                 'warning', 'Middle', 'Test', '2026-01-03T00:00:00Z', '2026-01-03T00:00:00Z', '2026-01-04T00:00:00Z'),
                (@oldestId, @userId, @oldestId, 'oldest', 'report.exported', 'report',
                 'info', 'Oldest', 'Test', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z', null),
                (@otherId, @otherUserId, @otherId, 'other', 'conversion.created', 'conversion',
                 'warning', 'Other user', 'Test', '2026-01-05T00:00:00Z', '2026-01-05T00:00:00Z', null);
            """, new
        {
            userId = _userId, otherUserId = Guid.NewGuid(), otherId = Guid.NewGuid(),
            latestId = _latestId, middleId = _middleId, oldestId = _oldestId
        });
        _repository = new NotificationRepository(_dataSource);
    }

    [Fact]
    public async Task GetPage_WithNullFilters_PaginatesWithoutDuplicatesOrOtherRecipients()
    {
        var first = await _repository.GetPageAsync(_userId, 1, null, false, null, null, default);

        Assert.Equal(_latestId, Assert.Single(first.Items).Id);
        Assert.NotNull(first.NextCursor);

        var next = await _repository.GetPageAsync(_userId, 2, first.NextCursor, false, null, null, default);

        Assert.Equal(new[] { _middleId, _oldestId }, next.Items.Select(item => item.Id));
        Assert.Null(next.NextCursor);
    }

    [Theory]
    [InlineData(null, null, false, 3)]
    [InlineData("conversion", null, false, 2)]
    [InlineData(null, "warning", false, 2)]
    [InlineData("conversion", "warning", true, 1)]
    [InlineData("missing", "info", false, 0)]
    public async Task GetPage_OptionalFilters_ReturnOnlyMatchingNotifications(
        string? category, string? severity, bool unreadOnly, int expectedCount)
    {
        var page = await _repository.GetPageAsync(_userId, 20, null, unreadOnly, category, severity, default);

        Assert.Equal(expectedCount, page.Items.Count);
        Assert.All(page.Items, item =>
        {
            if (category is not null)
            {
                Assert.Equal(category, item.Category);
            }
            if (severity is not null)
            {
                Assert.Equal(severity, item.Severity);
            }
            if (unreadOnly)
            {
                Assert.Null(item.ReadAt);
            }
        });
        Assert.Null(page.NextCursor);
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
        }
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        await connection.ExecuteAsync($"drop schema if exists {_schema} cascade");
    }
}
