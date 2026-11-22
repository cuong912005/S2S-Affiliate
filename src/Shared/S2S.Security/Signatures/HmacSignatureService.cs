using System.Security.Cryptography;
using System.Text;

namespace S2S.Security.Signatures;

public sealed class HmacSignatureService : IHmacSignatureService
{
    public string Sign(string payload, string secret)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    // So chữ ký theo thời gian cố định để kết quả từng byte không lộ qua thời gian phản hồi.
    public bool Verify(string payload, string signature, string secret)
    {
        var expected = Sign(payload, secret);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(signature.ToLowerInvariant());
        return expectedBytes.Length == actualBytes.Length
            && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }
}
