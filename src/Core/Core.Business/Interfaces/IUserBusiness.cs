using S2S.Contracts.Users;
using S2S.Core.Model.Users;

namespace S2S.Core.Business.Interfaces;

// Phân biệt quản trị tài khoản với thao tác hồ sơ của chính người đăng nhập.
public interface IUserBusiness : IBaseBusiness<UserEntity, Guid, CreateUserRequest, UpdateUserRequest, UserView>
{
    Task ChangeRoleAsync(Guid userId, UpdateUserRolesRequest request, CancellationToken cancellationToken = default);

    Task LockAsync(Guid userId, string? rowVersion, CancellationToken cancellationToken = default);

    Task UnlockAsync(Guid userId, string? rowVersion, CancellationToken cancellationToken = default);

    Task<UserProfileView> GetMyProfileAsync(CancellationToken cancellationToken = default);

    Task UpdateMyProfileAsync(UpdateUserProfileRequest request, CancellationToken cancellationToken = default);

    Task<UserSettingsView> GetMySettingsAsync(CancellationToken cancellationToken = default);

    Task UpdateMySettingsAsync(UpdateUserSettingsRequest request, CancellationToken cancellationToken = default);

    Task ChangeMyPasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken = default);
}
