namespace S2S.SharedKernel.Results;

// Tách mã lỗi khỏi lời nhắn để xử lý tự động không phải so chuỗi thông báo.
public sealed record Error(string Code, string Message)
{
    public static readonly Error None = new(string.Empty, string.Empty);
}
