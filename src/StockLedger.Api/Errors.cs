using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using StockLedger.Domain;
using StockLedger.Persistence;

namespace StockLedger.Api;

internal sealed record ErrorBody(
    string Error, string? Code, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IDictionary<string, string[]>? Errors = null);

// Turns the failures the posting code reports into HTTP answers
internal static class Errors
{
    public static async Task HandleAsync(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (Describe(ex) is { } known && !context.Response.HasStarted)
        {
            context.Response.StatusCode = known.Status;
            await context.Response.WriteAsJsonAsync(new ErrorBody(known.Error, known.Code, known.Errors));
        }
    }

    public static IResult ToHttp(Result result, object? value = null)
    {
        if (result.IsSuccess) return value is null ? Results.NoContent() : Results.Ok(value);
        var status = result.Code switch
        {
            TradeErrors.DocumentNotFound => StatusCodes.Status404NotFound,
            TradeErrors.ConcurrentChange => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest,
        };
        return Results.Json(new ErrorBody(result.Error!, result.Code), statusCode: status);
    }

    private static (int Status, string Error, string? Code, IDictionary<string, string[]>? Errors)? Describe(Exception ex) => ex switch
    {
        ValidationException e => (400, "Validation failed", e.Code, e.Errors),
        DomainException e => (400, e.Message, e.Code, null),
        BadHttpRequestException e => (e.StatusCode, "Invalid or incomplete request", null, null),
        // Someone else changed the row after it was read: a retry reads the new state
        DbUpdateConcurrencyException => (409, "This item was changed meanwhile. Please try again.", TradeErrors.ConcurrentChange, null),
        OverflowException => (400, "A number is too large.", "NumberTooLarge", null),
        _ when PostgresErrors.IsNumericOverflow(ex) => (400, "A number is too large.", "NumberTooLarge", null),
        _ when PostgresErrors.IsForeignKeyViolation(ex) => (400, "The request names something that does not exist.", "InvalidReference", null),
        _ => null,
    };
}
