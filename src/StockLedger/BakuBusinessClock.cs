using StockLedger.Posting;

namespace StockLedger;

// The business trades in Baku, so its day is the Baku calendar day. The zone is looked up by its IANA id,
// so that a change in the time zone database is picked up without a code change.
public sealed class BakuBusinessClock(TimeProvider time) : IBusinessClock
{
    private static readonly TimeZoneInfo Baku = TimeZoneInfo.FindSystemTimeZoneById("Asia/Baku");

    public DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(UtcNow, Baku));
}
