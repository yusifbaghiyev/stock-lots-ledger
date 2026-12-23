using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace StockLedger.Persistence;

// PostgreSQL SQLSTATE checks, so that the callers do not handle Npgsql types themselves
public static class PostgresErrors
{
    // SQLSTATE 23514 on the named CHECK constraint
    public static bool IsCheckViolation(Exception ex, string constraintName)
    {
        var pg = ex as PostgresException ?? (ex as DbUpdateException)?.InnerException as PostgresException;
        return pg is { SqlState: "23514" } && string.Equals(pg.ConstraintName, constraintName, StringComparison.Ordinal);
    }

    // SQLSTATE 22003: a number does not fit its column (an amount over numeric(18,2), a typo of many digits)
    public static bool IsNumericOverflow(Exception ex) => SqlState(ex) == "22003";

    // SQLSTATE 23503: a row names a customer, account or product that does not exist
    public static bool IsForeignKeyViolation(Exception ex) => SqlState(ex) == "23503";

    private static string? SqlState(Exception ex) =>
        (ex as PostgresException ?? (ex as DbUpdateException)?.InnerException as PostgresException)?.SqlState;
}
