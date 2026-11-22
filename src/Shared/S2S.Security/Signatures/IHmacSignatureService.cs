namespace S2S.Security.Signatures;

// Hai bên phải dùng cùng payload chuẩn hóa vì chữ ký xác nhận chính xác chuỗi byte đã gửi.
public interface IHmacSignatureService
{
    string Sign(string payload, string secret);

    bool Verify(string payload, string signature, string secret);
}
