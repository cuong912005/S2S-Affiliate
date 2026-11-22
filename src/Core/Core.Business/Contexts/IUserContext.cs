namespace S2S.Core.Business.Contexts;

// Tách danh tính đã xác thực khỏi HTTP để nghiệp vụ dùng chung thông tin audit và phân quyền.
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
