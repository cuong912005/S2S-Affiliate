using System.Security.Cryptography;
using System.Text;
using S2S.Contracts.Auth;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Authentication;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories.Users;
using S2S.Infrastructure.Redis;
using S2S.Security.Password;
using S2S.Security.Tokens;
using S2S.SharedKernel.Authorization;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Services;

public sealed class AuthBusiness(
    IUserRepository userRepository,
    IPasswordHasher passwordHasher,
    IJwtTokenService jwtTokenService,
    IUserContext userContext,
    IEnumerable<IRedisCacheService> redisCacheServices) : IAuthBusiness
{
    private const int MaxFailedLoginCount = 5;
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(3);
    private readonly IRedisCacheService? _redisCacheService = redisCacheServices.FirstOrDefault();

    // Lưu số lần sai để áp dụng khóa tạm thời ngay cả khi yêu cầu đăng nhập thất bại.
    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByEmailAsync(request.Email, cancellationToken)
            ?? throw new DomainException("invalid_login", "Email hoac mat khau khong dung.");

        if (user.LockedUntil.HasValue && user.LockedUntil.Value > DateTime.UtcNow)
        {
            throw new DomainException("account_locked", "Tai khoan dang bi khoa tam thoi, vui long thu lai sau 3 phut.");
        }

        if (user.Status is UserStatus.Deleted)
        {
            throw new DomainException("account_inactive", "Tai khoan khong con hoat dong.");
        }

        if (!passwordHasher.Verify(request.Password, user.PasswordHash))
        {
            var failedCount = user.FailedLoginCount + 1;
            var lockedUntil = failedCount >= MaxFailedLoginCount ? DateTime.UtcNow.Add(LockDuration) : (DateTime?)null;
            await userRepository.RecordLoginFailureAsync(user.Id, failedCount, lockedUntil, cancellationToken: cancellationToken);
            throw new DomainException("invalid_login", "Email hoac mat khau khong dung.");
        }

        return await CreateSessionAsync(user, cancellationToken);
    }

    public async Task<LoginResponse> LoginExternalAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new DomainException("account_inactive", "Tài khoản không còn hoạt động.", 403);
        OAuthBusiness.EnsureActive(user);
        return await CreateSessionAsync(user, cancellationToken);
    }

    private async Task<LoginResponse> CreateSessionAsync(S2S.Core.Model.Users.UserEntity user, CancellationToken cancellationToken)
    {
        var permissions = RolePermissionMap.ForRole(user.Role);
        var token = jwtTokenService.CreateToken(user.Id, user.Email, user.Role, user.TokenVersion, permissions);
        var refreshTokenHash = HashToken(token.RefreshToken);
        await userRepository.RecordLoginSuccessAsync(
            user.Id,
            refreshTokenHash,
            DateTime.UtcNow.AddDays(7),
            cancellationToken: cancellationToken);

        await CachePermissionsAsync(user.Id, permissions, cancellationToken);
        return ToLoginResponse(user, token);
    }

    // Đổi refresh token sau mỗi lần dùng để token cũ không tiếp tục gia hạn phiên.
    public async Task<LoginResponse> RefreshAsync(RefreshTokenRequest request, CancellationToken cancellationToken = default)
    {
        var refreshTokenHash = HashToken(request.RefreshToken);
        var user = await userRepository.GetByRefreshTokenHashAsync(refreshTokenHash, cancellationToken)
            ?? throw new DomainException("invalid_refresh_token", "Phien dang nhap khong hop le hoac da het han.");

        if (user.Status is not UserStatus.Active)
        {
            throw new DomainException("account_inactive", "Tai khoan khong o trang thai hoat dong.");
        }

        var permissions = RolePermissionMap.ForRole(user.Role);
        var token = jwtTokenService.CreateToken(user.Id, user.Email, user.Role, user.TokenVersion, permissions);
        await userRepository.RecordLoginSuccessAsync(
            user.Id,
            HashToken(token.RefreshToken),
            DateTime.UtcNow.AddDays(7),
            cancellationToken: cancellationToken);

        await CachePermissionsAsync(user.Id, permissions, cancellationToken);
        return ToLoginResponse(user, token);
    }

    // Lấy danh tính và tập quyền từ phiên hiện tại.
    public Task<CurrentUserResponse> GetCurrentUserAsync(CancellationToken cancellationToken = default)
    {
        if (!userContext.UserId.HasValue || !Enum.TryParse<SystemRole>(userContext.Role, out var role))
        {
            throw new DomainException("unauthorized", "Nguoi dung chua dang nhap.");
        }

        var permissions = userContext.Permissions.Count > 0 ? userContext.Permissions : RolePermissionMap.ForRole(role);
        return Task.FromResult(new CurrentUserResponse(userContext.UserId.Value, userContext.Email ?? string.Empty, role, permissions));
    }

    // Thu hồi dữ liệu phiên và cache quyền để các yêu cầu sau không tiếp tục dùng phiên cũ.
    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        var userId = userContext.UserId
            ?? throw new DomainException("unauthorized", "Nguoi dung chua dang nhap.", 401);

        await userRepository.RevokeTokensAsync(userId, cancellationToken: cancellationToken);

        if (_redisCacheService is not null)
        {
            await _redisCacheService.RemoveAsync($"auth:permission:{userId}", cancellationToken);
        }
    }

    private async Task CachePermissionsAsync(Guid userId, IReadOnlySet<string> permissions, CancellationToken cancellationToken)
    {
        if (_redisCacheService is null)
        {
            return;
        }

        await _redisCacheService.SetAsync($"auth:permission:{userId}", permissions, TimeSpan.FromMinutes(15), cancellationToken);
    }

    private static LoginResponse ToLoginResponse(S2S.Core.Model.Users.UserEntity user, TokenResult token)
    {
        return new LoginResponse(user.Id, user.Email, user.Role, token.AccessToken, token.RefreshToken, token.ExpiresAt);
    }

    private static string HashToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes);
    }
}
