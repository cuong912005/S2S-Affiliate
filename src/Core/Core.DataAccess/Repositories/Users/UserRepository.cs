using System.Data;
using S2S.Core.Model.Users;
using S2S.Infrastructure.Database;
using S2S.SharedKernel.Enums;

namespace S2S.Core.DataAccess.Repositories.Users;

public sealed class UserRepository : BaseRepository<UserEntity, Guid>, IUserRepository
{
    private readonly IDbExecutor _dbExecutor;

    public UserRepository(IDbExecutor dbExecutor)
        : base(dbExecutor)
    {
        _dbExecutor = dbExecutor;
    }

    // Tìm tài khoản chưa xóa theo email đăng nhập.
    public Task<UserEntity?> GetByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from users
            where lower(email) = lower(@email)
              and is_deleted = false
            """;

        return _dbExecutor.QuerySingleAsync<UserEntity>(sql, new { email }, cancellationToken: cancellationToken);
    }

    // Tra tài khoản theo hash refresh token còn hạn.
    public Task<UserEntity?> GetByRefreshTokenHashAsync(string refreshTokenHash, CancellationToken cancellationToken = default)
    {
        const string sql = """
            select *
            from users
            where refresh_token_hash = @refreshTokenHash
              and refresh_token_expires_at > @now
              and is_deleted = false
            """;

        return _dbExecutor.QuerySingleAsync<UserEntity>(sql, new { refreshTokenHash, now = DateTime.UtcNow }, cancellationToken: cancellationToken);
    }

    // Lưu hash của refresh token mới và đặt lại bộ đếm đăng nhập sai.
    public Task<int> RecordLoginSuccessAsync(
        Guid userId,
        string refreshTokenHash,
        DateTime refreshTokenExpiresAt,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            update users
            set failed_login_count = 0,
                locked_until = null,
                refresh_token_hash = @refreshTokenHash,
                refresh_token_expires_at = @refreshTokenExpiresAt,
                last_login_at = @lastLoginAt,
                updated_at = @lastLoginAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @userId
            """;

        return _dbExecutor.ExecuteCommandAsync(
            sql,
            new { userId, refreshTokenHash, refreshTokenExpiresAt, lastLoginAt = DateTime.UtcNow },
            transaction,
            cancellationToken);
    }

    // Ghi số lần đăng nhập sai và thời hạn khóa nếu có.
    public Task<int> RecordLoginFailureAsync(
        Guid userId,
        int failedLoginCount,
        DateTime? lockedUntil,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            update users
            set failed_login_count = @failedLoginCount,
                locked_until = @lockedUntil,
                status = @status,
                updated_at = @updatedAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @userId
            """;

        var status = lockedUntil.HasValue ? UserStatus.Locked : UserStatus.Active;
        return _dbExecutor.ExecuteCommandAsync(
            sql,
            new { userId, failedLoginCount, lockedUntil, status, updatedAt = DateTime.UtcNow },
            transaction,
            cancellationToken);
    }

    // Tăng token version cùng thu hồi refresh token để cả JWT đang còn hạn cũng bị loại.
    public Task<int> RevokeTokensAsync(Guid userId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update users
            set refresh_token_hash = null,
                refresh_token_expires_at = null,
                token_version = token_version + 1,
                updated_at = @updatedAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @userId
            """;

        return _dbExecutor.ExecuteCommandAsync(sql, new { userId, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }

    // Đổi vai trò phải làm mất hiệu lực token cũ vì chúng còn chứa bộ quyền trước đó.
    public Task<int> ChangeRoleAsync(Guid userId, SystemRole role, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update users
            set role = @role,
                token_version = token_version + 1,
                updated_at = @updatedAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @userId
            """;

        return _dbExecutor.ExecuteCommandAsync(sql, new { userId, role, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }

    public Task<int> ChangeStatusAsync(Guid userId, UserStatus status, DateTime? lockedUntil, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update users
            set status = @status,
                locked_until = @lockedUntil,
                token_version = token_version + 1,
                updated_at = @updatedAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @userId
            """;

        return _dbExecutor.ExecuteCommandAsync(sql, new { userId, status, lockedUntil, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }

    public Task<int> UpdateProfileAsync(Guid userId, string? displayName, string? phoneNumber, string? companyName, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update users
            set display_name = @displayName,
                phone_number = @phoneNumber,
                company_name = @companyName,
                updated_at = @updatedAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @userId and is_deleted = false
            """;

        return _dbExecutor.ExecuteCommandAsync(sql, new { userId, displayName, phoneNumber, companyName, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }

    public Task<int> ChangePasswordAsync(Guid userId, string passwordHash, IDbTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        const string sql = """
            update users
            set password_hash = @passwordHash,
                refresh_token_hash = null,
                refresh_token_expires_at = null,
                token_version = token_version + 1,
                updated_at = @updatedAt,
                row_version = decode(md5(random()::text || clock_timestamp()::text), 'hex')
            where id = @userId and is_deleted = false
            """;

        return _dbExecutor.ExecuteCommandAsync(sql, new { userId, passwordHash, updatedAt = DateTime.UtcNow }, transaction, cancellationToken);
    }
}
