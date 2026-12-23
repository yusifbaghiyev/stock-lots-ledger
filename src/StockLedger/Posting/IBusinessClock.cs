namespace StockLedger.Posting;

// "Today" for the business: the calendar date where it trades, whatever the server's time zone.
// Document dates use it, timestamps stay UTC.
public interface IBusinessClock
{
    DateOnly Today { get; }
    DateTime UtcNow { get; }
}
