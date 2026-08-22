namespace S2S.SharedKernel.Exceptions;

public class DomainException(string code, string message, int statusCode = 400) : Exception(message)
{
    public string Code { get; } = code;

    public int StatusCode { get; } = statusCode;

    public static DomainException NotFound(string code, string message) => new(code, message, 404);

    public static DomainException Conflict(string code, string message) => new(code, message, 409);
}
