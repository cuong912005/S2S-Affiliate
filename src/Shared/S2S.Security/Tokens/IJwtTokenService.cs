using S2S.SharedKernel.Enums;

namespace S2S.Security.Tokens;

public interface IJwtTokenService
{
    TokenResult CreateToken(Guid userId, string email, SystemRole role, IReadOnlySet<string> permissions);
}
