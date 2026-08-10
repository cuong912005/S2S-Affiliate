namespace S2S.Security.Signatures;

public interface IHmacSignatureService
{
    string Sign(string payload, string secret);

    bool Verify(string payload, string signature, string secret);
}
