using System.Globalization;

namespace Lorevault.Features.Ingestion.Events;

/// <summary>
/// DynamoDB sort key of an event item: <c>yyyy-MM-ddTHH:mm:ss.fffZ#sequencer</c>. The fixed-width UTC timestamp makes
/// string order equal time order, which the poller's range query relies on.
/// </summary>
internal static class SortKeys
{
    public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";
    public const char Separator = '#';

    public static string Format(DateTimeOffset eventTime, string sequencer) =>
        FormatTime(eventTime) + Separator + sequencer;

    public static string FormatTime(DateTimeOffset time) =>
        time.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);

    public static bool TryParseTime(string sortKey, out DateTimeOffset time)
    {
        var separator = sortKey.IndexOf(Separator, StringComparison.Ordinal);
        var timePart = separator < 0 ? sortKey : sortKey[..separator];
        return DateTimeOffset.TryParseExact(
            timePart, TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out time);
    }

    /// <summary>
    /// Exclusive lower bound for the next poll: the cursor's time minus the overlap, without a sequencer, so every
    /// key at or after that instant sorts above it. No cursor yet → null (read everything still in the table).
    /// An unparseable cursor is used as is (no overlap) rather than re-reading the whole table.
    /// </summary>
    public static string? PollStart(string? cursor, TimeSpan overlap)
    {
        if (cursor is null)
        {
            return null;
        }

        return TryParseTime(cursor, out var time) ? FormatTime(time - overlap) : cursor;
    }
}
