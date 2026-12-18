using System.Data;
using System.Security.Cryptography;
using Dapper;
using S2S.Core.Model.Users;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.DataAccess.Repositories.Users;

public sealed class UserSettingsRepository(IDbExecutor dbExecutor) : IUserSettingsRepository
{
    // Đọc tùy chọn cá nhân theo mã người dùng.
    public Task<UserSettingsEntity?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        const string sql = "select * from user_settings where user_id = @userId and is_deleted = false";
        return dbExecutor.QuerySingleAsync<UserSettingsEntity>(sql, new { userId }, cancellationToken: cancellationToken);
    }

    // Chỉ ghi khi phiên bản khớp để lần lưu đồng thời không âm thầm mất cấu hình của người dùng.
    public async Task UpsertAsync(UserSettingsEntity settings, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            insert into user_settings (id, user_id, locale, timezone, email_notifications_enabled, weekly_report_enabled, product_updates_enabled, created_at, created_by, is_deleted, row_version)
            values (@Id, @UserId, @Locale, @Timezone, @EmailNotificationsEnabled, @WeeklyReportEnabled, @ProductUpdatesEnabled, @CreatedAt, @CreatedBy, false, @NextRowVersion)
            on conflict (user_id) do update set
                locale = excluded.locale,
                timezone = excluded.timezone,
                email_notifications_enabled = excluded.email_notifications_enabled,
                weekly_report_enabled = excluded.weekly_report_enabled,
                product_updates_enabled = excluded.product_updates_enabled,
                updated_at = @UpdatedAt,
                updated_by = @UpdatedBy,
                is_deleted = false,
                row_version = @NextRowVersion
            where user_settings.id = @Id
              and user_settings.row_version is not distinct from @RowVersion
            """;
        var nextRowVersion = RandomNumberGenerator.GetBytes(16);
        var parameters = new DynamicParameters(settings);
        parameters.Add("NextRowVersion", nextRowVersion);
        var affected = await dbExecutor.ExecuteCommandAsync(sql, parameters, transaction, cancellationToken);
        if (affected != 1)
        {
            throw new OptimisticConcurrencyException(nameof(UserSettingsEntity), settings.UserId);
        }
        settings.RowVersion = nextRowVersion;
    }
}
