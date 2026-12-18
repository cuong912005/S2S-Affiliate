using S2S.Contracts.Auth;
using S2S.Core.Model.Users;
using S2S.Infrastructure.Database;

namespace S2S.Core.DataAccess.Repositories.Users;

public sealed class OAuthTicket
{
    public string CodeHash { get; set; } = "";
    public string CodeChallenge { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Email { get; set; } = "";
    public Guid? LinkUserId { get; set; }
    public int? LinkTokenVersion { get; set; }
    public DateTime ExpiresAt { get; set; }
}

public sealed class OAuthRepository(IDbExecutor db)
{
    // Chỉ lưu hash vé và dọn vé hết hạn để dữ liệu lưu trữ không trở thành mã đăng nhập dùng được.
    public async Task StoreTicketAsync(OAuthTicket ticket, CancellationToken ct)
    {
        await db.ExecuteCommandAsync("delete from oauth_login_tickets where expires_at <= now()", cancellationToken: ct);
        await db.ExecuteCommandAsync("""
            insert into oauth_login_tickets
                (code_hash, code_challenge, subject, email, link_user_id, link_token_version, expires_at)
            values (@CodeHash, @CodeChallenge, @Subject, @Email, @LinkUserId, @LinkTokenVersion, @ExpiresAt)
            """, ticket, cancellationToken: ct);
    }

    // DELETE ... RETURNING bảo đảm đổi mã nguyên tử giữa các bản sao API khi có yêu cầu đồng thời.
    public Task<OAuthTicket?> ConsumeTicketAsync(string codeHash, string challenge, CancellationToken ct) =>
        db.QuerySingleAsync<OAuthTicket>("""
            delete from oauth_login_tickets
            where code_hash = @codeHash and code_challenge = @challenge and expires_at > now()
            returning *
            """, new { codeHash, challenge }, cancellationToken: ct);

    // Tra tài khoản đã liên kết theo nhà cung cấp và định danh bên ngoài.
    public Task<UserEntity?> FindUserAsync(string subject, CancellationToken ct) =>
        db.QuerySingleAsync<UserEntity>("""
            select u.* from users u join user_external_identities i on i.user_id = u.id
            where i.provider = 'google' and i.subject = @subject and u.is_deleted = false
            """, new { subject }, cancellationToken: ct);

    // Lưu liên kết OAuth nếu tài khoản và định danh còn khả dụng.
    public async Task<bool> LinkAsync(Guid userId, string subject, string email, CancellationToken ct)
    {
        // Phải thỏa cả hai ràng buộc duy nhất. Một danh tính chỉ thuộc một người dùng,
        // và muốn thay danh tính của nhà cung cấp cho tài khoản thì phải gỡ liên kết cũ trước.
        await db.ExecuteCommandAsync("""
            insert into user_external_identities (provider, subject, user_id, email)
            values ('google', @subject, @userId, @email) on conflict do nothing
            """, new { userId, subject, email }, cancellationToken: ct);
        var owner = await FindUserAsync(subject, ct);
        return owner?.Id == userId;
    }

    // Đọc danh tính bên ngoài đã liên kết với tài khoản.
    public Task<IReadOnlyList<ExternalIdentityResponse>> ListAsync(Guid userId, CancellationToken ct) =>
        db.QueryAsync<ExternalIdentityResponse>("""
            select provider, email, linked_at from user_external_identities where user_id = @userId
            """, new { userId }, cancellationToken: ct);

    // Xóa liên kết của người dùng với nhà cung cấp được chọn.
    public Task<int> UnlinkAsync(Guid userId, CancellationToken ct) =>
        db.ExecuteCommandAsync("delete from user_external_identities where user_id = @userId and provider = 'google'",
            new { userId }, cancellationToken: ct);
}
