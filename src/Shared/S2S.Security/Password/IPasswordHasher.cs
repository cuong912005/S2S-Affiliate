namespace S2S.Security.Password;

// Nghiệp vụ chỉ cần hash và xác minh để không phụ thuộc định dạng lưu mật khẩu.
public interface IPasswordHasher
{
    string Hash(string password);

    bool Verify(string password, string passwordHash);
}
