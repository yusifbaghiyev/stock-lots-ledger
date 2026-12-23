namespace StockLedger.Domain;

/// <summary>A business rule was broken. Code is stable, so a client can show its own text for it.</summary>
public class DomainException(string message, string? code = null) : Exception(message)
{
    public string? Code { get; } = code;
}

/// <summary>Several things are wrong at once and each is named: every product a sale is short of.</summary>
public class ValidationException(IDictionary<string, string[]> errors, string? code = null)
    : Exception("One or more validation failures have occurred.")
{
    public IDictionary<string, string[]> Errors { get; } = errors;

    public string? Code { get; } = code;
}
