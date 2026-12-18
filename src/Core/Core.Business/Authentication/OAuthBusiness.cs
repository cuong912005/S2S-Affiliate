using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;
using S2S.Contracts.Auth;
using S2S.Core.Business.Contexts;
using S2S.Core.Business.Interfaces;
using S2S.Core.DataAccess.Repositories.Users;
using S2S.Core.Model.Users;
using S2S.Security.Password;
using S2S.SharedKernel.Enums;
using S2S.SharedKernel.Exceptions;

namespace S2S.Core.Business.Authentication;

public sealed record OAuthLinkContext(Guid UserId, int TokenVersion);

public sealed partial class OAuthBusiness(
    OAuthRepository repository, IUserRepository users, IAuthBusiness auth,
    IUserContext userContext, IPasswordHasher passwordHasher)
{
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string Challenge(string verifier) => WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public static bool ValidChallenge(string? value) => value is not null && ChallengePattern().IsMatch(value);
    public static bool ValidState(string? value) => value is not null && StatePattern().IsMatch(value);

    // Xác minh lại mật khẩu trước khi cho phép gắn danh tính Google vào tài khoản.
    public async Task<OAuthLinkContext> PrepareLinkAsync(string? password, CancellationToken ct)
    {
        var user = await VerifyPasswordAsync(password, ct);
        return new(user.Id, user.TokenVersion);
    }

    // Chỉ gọi sau khi trình xử lý OIDC đã xác minh chữ ký, audience, issuer và nonce.
    // Ràng buộc vé đăng nhập với PKCE để mã bị lộ không đủ tạo phiên.
    public async Task<string> IssueTicketAsync(string subject, string email, string challenge, OAuthLinkContext? link, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 255 || string.IsNullOrWhiteSpace(email)
            || email.Length > 320 || !ValidChallenge(challenge))
            throw new DomainException("oauth_invalid_identity", "Danh tính Google không hợp lệ.", 400);
        var code = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        await repository.StoreTicketAsync(new OAuthTicket
        {
            CodeHash = Hash(code), CodeChallenge = challenge, Subject = subject, Email = email,
            LinkUserId = link?.UserId, LinkTokenVersion = link?.TokenVersion,
            ExpiresAt = DateTime.UtcNow.AddMinutes(1)
        }, ct);
        return code;
    }

    // Vé chỉ dùng một lần; liên kết còn phải khớp người dùng và phiên đã xác minh.
    public async Task<OAuthExchangeResponse> ExchangeAsync(OAuthExchangeRequest request, CancellationToken ct)
    {
        if (!ValidState(request.Code) || request.CodeVerifier is null || !VerifierPattern().IsMatch(request.CodeVerifier))
            throw InvalidCode();
        var ticket = await repository.ConsumeTicketAsync(Hash(request.Code), Challenge(request.CodeVerifier), ct)
            ?? throw InvalidCode();
        if (ticket.LinkUserId is { } userId)
        {
            var user = await users.GetByIdAsync(userId, ct);
            if (userContext.UserId != userId || user is null || user.TokenVersion != ticket.LinkTokenVersion)
                throw new DomainException("oauth_link_session_expired", "Phiên liên kết đã hết hạn. Vui lòng đăng nhập lại.", 401);
            EnsureActive(user);
            if (!await repository.LinkAsync(userId, ticket.Subject, ticket.Email, ct))
                throw new DomainException("oauth_already_linked", "Tài khoản Google hoặc người dùng đã có liên kết khác.", 409);
            return new(true, null);
        }

        var owner = await repository.FindUserAsync(ticket.Subject, ct)
            ?? throw new DomainException("oauth_not_linked", "Hãy đăng nhập bằng mật khẩu và liên kết Google trong Hồ sơ & cài đặt.", 403);
        return new(false, await auth.LoginExternalAsync(owner.Id, ct));
    }

    // Lấy các danh tính đã liên kết với tài khoản hiện tại.
    public Task<IReadOnlyList<ExternalIdentityResponse>> ListAsync(CancellationToken ct) =>
        repository.ListAsync(userContext.UserId ?? throw new DomainException("unauthorized", "Chưa đăng nhập.", 401), ct);

    // Yêu cầu mật khẩu để người có phiên truy cập không tự ý đổi cách đăng nhập.
    public async Task UnlinkAsync(string password, CancellationToken ct)
    {
        var user = await VerifyPasswordAsync(password, ct);
        await repository.UnlinkAsync(user.Id, ct);
        await auth.LogoutAsync(ct);
    }

    private async Task<UserEntity> VerifyPasswordAsync(string? password, CancellationToken ct)
    {
        var userId = userContext.UserId ?? throw new DomainException("unauthorized", "Chưa đăng nhập.", 401);
        var user = await users.GetByIdAsync(userId, ct)
            ?? throw new DomainException("unauthorized", "Chưa đăng nhập.", 401);
        EnsureActive(user);
        if (string.IsNullOrWhiteSpace(password) || !passwordHasher.Verify(password, user.PasswordHash))
            throw new DomainException("invalid_password", "Mật khẩu hiện tại không đúng.", 400);
        return user;
    }

    public static void EnsureActive(UserEntity user)
    {
        if (user.IsDeleted || user.Status != UserStatus.Active)
            throw new DomainException("account_inactive", "Tài khoản không ở trạng thái hoạt động.", 403);
        if (user.LockedUntil > DateTime.UtcNow)
            throw new DomainException("account_locked", "Tài khoản đang bị khóa tạm thời.", 403);
    }

    private static DomainException InvalidCode() => new("oauth_invalid_code", "Phiên OAuth không hợp lệ hoặc đã hết hạn. Vui lòng thử lại.", 400);
    [GeneratedRegex("^[A-Za-z0-9_-]{43}$")] private static partial Regex ChallengePattern();
    [GeneratedRegex("^[A-Za-z0-9_-]{32,128}$")] private static partial Regex StatePattern();
    [GeneratedRegex("^[A-Za-z0-9._~-]{43,128}$")] private static partial Regex VerifierPattern();
}
