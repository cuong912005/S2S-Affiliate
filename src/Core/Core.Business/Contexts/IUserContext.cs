namespace S2S.Core.Business.Contexts;

public interface IUserContext
{
    Guid? UserId { get; }

    string? Email { get; }

    string Role { get; }

    IReadOnlySet<string> Permissions { get; }

    string? IpAddress { get; }

    string? UserAgent { get; }

    string CorrelationId { get; }
}
