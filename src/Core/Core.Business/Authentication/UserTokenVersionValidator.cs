using S2S.Core.DataAccess.Repositories.Users;
using S2S.Security.Tokens;

namespace S2S.Core.Business.Authentication;

public sealed class UserTokenVersionValidator(IUserRepository userRepository) : ITokenVersionValidator
{
    // Đối chiếu phiên bản trong DB để JWT cũ mất hiệu lực khi tài khoản thu hồi phiên.
    public async Task<bool> IsCurrentAsync(Guid userId, int tokenVersion, CancellationToken cancellationToken = default)
    {
        var user = await userRepository.GetByIdAsync(userId, cancellationToken);
        return user is not null && user.TokenVersion == tokenVersion;
    }
}
