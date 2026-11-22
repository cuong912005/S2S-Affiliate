using System.Data;
using S2S.Core.Model.Users;

namespace S2S.Core.DataAccess.Repositories.Users;

// Tách thao tác phiên và quyền vì chúng cần cập nhật phiên bản token cùng dữ liệu tài khoản.
public interface IUserRepository : IBaseRepository<UserEntity, Guid>
{
    Task<UserEntity?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);

    Task<UserEntity?> GetByRefreshTokenHashAsync(string refreshTokenHash, CancellationToken cancellationToken = default);

    Task<int> RecordLoginSuccessAsync(
        Guid userId,
        string refreshTokenHash,
        DateTime refreshTokenExpiresAt,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);

    Task<int> RecordLoginFailureAsync(
        Guid userId,
        int failedLoginCount,
        DateTime? lockedUntil,
        IDbTransaction? transaction = null,
        CancellationToken cancellationToken = default);

    Task<int> RevokeTokensAsync(Guid userId, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);

    Task<int> ChangeRoleAsync(Guid userId, S2S.SharedKernel.Enums.SystemRole role, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);

    Task<int> ChangeStatusAsync(Guid userId, S2S.SharedKernel.Enums.UserStatus status, DateTime? lockedUntil, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);

    Task<int> UpdateProfileAsync(Guid userId, string? displayName, string? phoneNumber, string? companyName, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);

    Task<int> ChangePasswordAsync(Guid userId, string passwordHash, IDbTransaction? transaction = null, CancellationToken cancellationToken = default);
}
