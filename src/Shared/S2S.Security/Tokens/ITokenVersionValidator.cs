namespace S2S.Security.Tokens;

// Tách bước kiểm tra thu hồi token khỏi bước giải mã JWT để mỗi dịch vụ chọn nguồn phiên bản tài khoản.
public interface ITokenVersionValidator
{
    Task<bool> IsCurrentAsync(Guid userId, int tokenVersion, CancellationToken cancellationToken = default);
}
