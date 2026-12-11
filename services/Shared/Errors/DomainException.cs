namespace Shared.Errors;

/// <summary>
/// Бизнес-ошибка, которая превращается в Problem Details с заданным HTTP-кодом.
/// </summary>
public class DomainException : Exception
{
    public int StatusCode { get; }
    public string Code { get; }

    public DomainException(int statusCode, string code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
        Code = code;
    }
}
