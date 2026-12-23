namespace EDUERP.Application;

public sealed class AppException(string code,string message,int statusCode) : Exception(message)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
}

public sealed class ConcurrencyConflictException(string message) : Exception(message) { }
