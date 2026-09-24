using S2S.Core.DataAccess.Repositories.Users;
using S2S.Security.Tokens;

namespace S2S.Core.Business.Authentication;

public sealed class UserTokenVersionValidator(IUserRepository userRepository) : ITokenVersionValidator
{
    public async Task<bool> IsCurrentAsync(Guid userId, int tokenVersion, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByIdAsync(userId, cancellationToken);
        return user is not null && user.TokenVersion == tokenVersion;
    }
}
