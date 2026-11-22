using S2S.SharedKernel.Enums;

namespace S2S.Security.Tokens;

// Gắn quyền và token version lúc phát hành để các API xác thực nhất quán một phiên.
public interface IJwtTokenService
{
    TokenResult CreateToken(Guid userId, string email, SystemRole role, int tokenVersion, IReadOnlySet<string> permissions);
}
