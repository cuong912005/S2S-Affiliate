namespace S2S.Security.Tokens;

public interface ITokenVersionValidator
{
    Task<bool> IsCurrentAsync(Guid userId, int tokenVersion, CancellationToken cancellationToken = default);
}
