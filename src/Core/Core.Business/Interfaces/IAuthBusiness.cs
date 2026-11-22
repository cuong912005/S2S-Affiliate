using S2S.Contracts.Auth;

namespace S2S.Core.Business.Interfaces;

// Dùng chung cơ chế tạo phiên cho đăng nhập mật khẩu và danh tính ngoài đã xác minh.
public interface IAuthBusiness
{
    Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default);

    Task<LoginResponse> LoginExternalAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<LoginResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default);

    Task LogoutAsync(CancellationToken cancellationToken = default);

    Task<CurrentUserResponse> GetCurrentUserAsync(CancellationToken cancellationToken = default);
}
