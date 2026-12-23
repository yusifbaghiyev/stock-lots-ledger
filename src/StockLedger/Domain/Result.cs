namespace StockLedger.Domain;

/// <summary>
/// The answer of a command that can fail without a rule being broken: the document is gone, or someone
/// changed it meanwhile. Broken rules are thrown as DomainException.
/// </summary>
public class Result
{
    public bool IsSuccess { get; }
    public string? Error { get; }
    public string? Code { get; }
    public bool IsFailure => !IsSuccess;

    protected Result(bool isSuccess, string? error, string? code = null)
    {
        if (isSuccess && error != null)
            throw new InvalidOperationException("Success result cannot have an error");
        if (!isSuccess && error == null)
            throw new InvalidOperationException("Failure result must have an error");

        IsSuccess = isSuccess;
        Error = error;
        Code = code;
    }

    public static Result Success() => new(true, null);
    public static Result Failure(string error, string code) => new(false, error, code);

    public static Result<T> Success<T>(T value) => new(value, true, null);
    public static Result<T> Failure<T>(string error, string code) => new(default, false, error, code);
}

public class Result<T> : Result
{
    public T? Value { get; }

    internal Result(T? value, bool isSuccess, string? error, string? code = null) : base(isSuccess, error, code)
    {
        Value = value;
    }
}
