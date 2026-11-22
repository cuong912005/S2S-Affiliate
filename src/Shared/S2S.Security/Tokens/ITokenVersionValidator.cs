namespace S2S.Security.Tokens;

// Tách kiểm thu hồi khỏi giải mã JWT để host chọn nguồn phiên bản tài khoản có thẩm quyền.
public interface ITokenVersionValidator
{
    Task<bool> IsCurrentAsync(Guid userId, int tokenVersion, CancellationToken cancellationToken = default);
}
