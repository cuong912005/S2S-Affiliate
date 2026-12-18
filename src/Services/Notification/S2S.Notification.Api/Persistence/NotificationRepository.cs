using System.Data;
using System.Text.Json;
using Dapper;
using Npgsql;
using S2S.Contracts.Notifications;
using S2S.Notification.Api.Models;

namespace S2S.Notification.Api.Persistence;

public sealed class NotificationRepository(NpgsqlDataSource dataSource)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<NpgsqlConnection> OpenConnectionAsync(CancellationToken cancellationToken) =>
        dataSource.OpenConnectionAsync(cancellationToken).AsTask();

    public async Task<bool> TryBeginEventAsync(
        Guid eventId,
        string topic,
        int partition,
        long offset,
        NpgsqlConnection connection,
        IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string sql = """
            insert into notification_consumer_inbox(event_id, topic, partition, message_offset, processed_at)
            values (@eventId, @topic, @partition, @offset, @now)
            on conflict (event_id) do nothing
            """;
        var command = new CommandDefinition(
            sql,
            new { eventId, topic, partition, offset, now = DateTime.UtcNow },
            transaction,
            cancellationToken: cancellationToken);
        return await connection.ExecuteAsync(command) == 1;
    }

    public async Task<StoredNotificationRule?> GetApplicableRuleAsync(
        Guid userId,
        string eventType,
        string category,
        NpgsqlConnection connection,
        IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string sql = """
            select id, user_id, scope_type, scope_key, in_app_enabled, realtime_enabled,
                   minimum_severity, conditions_json::text as conditions_json, created_at, updated_at
            from notification_rules
            where user_id = @userId
              and ((scope_type = 'event' and scope_key = @eventType)
                or (scope_type = 'category' and scope_key = @category))
            order by case when scope_type = 'event' then 0 else 1 end
            limit 1
            """;
        var command = new CommandDefinition(sql, new { userId, eventType, category }, transaction, cancellationToken: cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<StoredNotificationRule>(command);
    }

    // Chống lặp theo người nhận và idempotency key để một sự kiện không tạo hai thông báo.
    public async Task<StoredNotification?> InsertNotificationAsync(
        NotificationRequestedV1 request,
        Guid userId,
        RenderedNotification rendered,
        string? actionUrl,
        NpgsqlConnection connection,
        IDbTransaction transaction,
        CancellationToken cancellationToken)
    {
        const string sql = """
            insert into notifications(
                id, recipient_user_id, source_event_id, idempotency_key, event_type, category, severity,
                title, body, action_url, data_json, occurred_at, created_at)
            values(
                @id, @userId, @sourceEventId, @idempotencyKey, @eventType, @category, @severity,
                @title, @body, @actionUrl, cast(@dataJson as jsonb), @occurredAt, @createdAt)
            on conflict (recipient_user_id, idempotency_key) do nothing
            returning id, recipient_user_id, source_event_id, idempotency_key, event_type, category,
                      severity, title, body, action_url, data_json::text as data_json,
                      occurred_at, created_at, read_at
            """;
        var parameters = new
        {
            id = Guid.NewGuid(),
            userId,
            sourceEventId = request.EventId,
            request.IdempotencyKey,
            request.EventType,
            request.Category,
            request.Severity,
            rendered.Title,
            rendered.Body,
            actionUrl,
            dataJson = JsonSerializer.Serialize(request.TemplateData, JsonOptions),
            request.OccurredAt,
            createdAt = DateTime.UtcNow
        };
        var command = new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<StoredNotification>(command);
    }

    // Lấy dữ liệu phân trang thông báo theo người nhận.
    public async Task<NotificationPage> GetPageAsync(
        Guid userId,
        int limit,
        string? cursor,
        bool unreadOnly,
        string? category,
        string? severity,
        CancellationToken cancellationToken)
    {
        var (cursorTime, cursorId) = DecodeCursor(cursor);
        var sql = """
            select id, recipient_user_id, source_event_id, idempotency_key, event_type, category,
                   severity, title, body, action_url, data_json::text as data_json,
                   occurred_at, created_at, read_at
            from notifications
            where recipient_user_id = @userId
              and (cast(@cursorTime as timestamptz) is null or (created_at, id) < (@cursorTime, @cursorId))
              and (not @unreadOnly or read_at is null)
              and (cast(@category as text) is null or category = @category)
              and (cast(@severity as text) is null or severity = @severity)
            order by created_at desc, id desc
            limit @take
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var command = new CommandDefinition(
            sql,
            new { userId, cursorTime, cursorId, unreadOnly, category, severity, take = limit + 1 },
            cancellationToken: cancellationToken);
        var rows = (await connection.QueryAsync<StoredNotification>(command)).ToList();
        var hasMore = rows.Count > limit;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        var nextCursor = hasMore && rows.Count > 0
            ? EncodeCursor(rows[^1].CreatedAt, rows[^1].Id)
            : null;
        return new NotificationPage(rows.Select(ToView).ToArray(), nextCursor);
    }

    // Đếm các thông báo của người nhận chưa có thời điểm đọc.
    public async Task<long> GetUnreadCountAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = "select count(*) from notifications where recipient_user_id = @userId and read_at is null";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(sql, new { userId }, cancellationToken: cancellationToken));
    }

    // Ghi thời điểm đọc của một thông báo thuộc người hiện tại.
    public async Task<bool> MarkReadAsync(Guid userId, Guid notificationId, CancellationToken cancellationToken)
    {
        const string sql = "update notifications set read_at = coalesce(read_at, @now) where id = @notificationId and recipient_user_id = @userId";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(sql, new { userId, notificationId, now = DateTime.UtcNow }, cancellationToken: cancellationToken)) == 1;
    }

    // Ghi thời điểm đọc cho mọi thông báo chưa đọc của người nhận.
    public async Task<int> MarkAllReadAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = "update notifications set read_at = @now where recipient_user_id = @userId and read_at is null";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteAsync(new CommandDefinition(sql, new { userId, now = DateTime.UtcNow }, cancellationToken: cancellationToken));
    }

    // Đọc các quy tắc nhận thông báo riêng của người dùng.
    public async Task<IReadOnlyList<StoredNotificationRule>> GetRulesAsync(Guid userId, CancellationToken cancellationToken)
    {
        const string sql = """
            select id, user_id, scope_type, scope_key, in_app_enabled, realtime_enabled,
                   minimum_severity, conditions_json::text as conditions_json, created_at, updated_at
            from notification_rules where user_id = @userId order by scope_type, scope_key
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<StoredNotificationRule>(new CommandDefinition(sql, new { userId }, cancellationToken: cancellationToken))).ToArray();
    }

    // Chèn hoặc cập nhật quy tắc theo người dùng và phạm vi.
    public async Task UpsertRuleAsync(
        Guid userId,
        string scopeType,
        string scopeKey,
        UpsertNotificationRuleRequest request,
        CancellationToken cancellationToken)
    {
        const string sql = """
            insert into notification_rules(
                id, user_id, scope_type, scope_key, in_app_enabled, realtime_enabled,
                minimum_severity, conditions_json, created_at)
            values(
                @id, @userId, @scopeType, @scopeKey, @inAppEnabled, @realtimeEnabled,
                @minimumSeverity, cast(@conditionsJson as jsonb), @now)
            on conflict (user_id, scope_type, scope_key) do update set
                in_app_enabled = excluded.in_app_enabled,
                realtime_enabled = excluded.realtime_enabled,
                minimum_severity = excluded.minimum_severity,
                conditions_json = excluded.conditions_json,
                updated_at = @now,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, new
        {
            id = Guid.NewGuid(), userId, scopeType, scopeKey,
            request.InAppEnabled, request.RealtimeEnabled,
            minimumSeverity = request.MinimumSeverity.ToLowerInvariant(),
            conditionsJson = request.Conditions.GetRawText(), now = DateTime.UtcNow
        }, cancellationToken: cancellationToken));
    }

    // Xóa quy tắc riêng của người dùng theo phạm vi được chọn.
    public async Task DeleteRuleAsync(Guid userId, string scopeType, string scopeKey, CancellationToken cancellationToken)
    {
        const string sql = "delete from notification_rules where user_id = @userId and scope_type = @scopeType and scope_key = @scopeKey";
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(sql, new { userId, scopeType, scopeKey }, cancellationToken: cancellationToken));
    }

    public static NotificationView ToView(StoredNotification row)
    {
        var data = JsonSerializer.Deserialize<Dictionary<string, string?>>(row.DataJson, JsonOptions) ?? [];
        return new NotificationView(
            row.Id, row.EventType, row.Category, row.Severity, row.Title, row.Body,
            row.ActionUrl, data, row.OccurredAt, row.CreatedAt, row.ReadAt);
    }

    private static string EncodeCursor(DateTime time, Guid id) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{time.ToUniversalTime().Ticks}|{id:D}"));

    // Cursor chứa thời gian và ID để phân trang ổn định khi có thêm thông báo mới.
    private static (DateTime? Time, Guid? Id) DecodeCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor))
        {
            return (null, null);
        }

        try
        {
            var raw = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(cursor));
            var parts = raw.Split('|', 2);
            return (new DateTime(long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), DateTimeKind.Utc), Guid.Parse(parts[1]));
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or IndexOutOfRangeException)
        {
            throw new ArgumentException("Cursor is invalid.", nameof(cursor));
        }
    }
}
