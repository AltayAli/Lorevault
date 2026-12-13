namespace Lorevault.Features.Ingestion.Events;

/// <summary>
/// S3 event <c>sequencer</c> values order events of one object key. They are hex strings of varying length:
/// per the S3 docs, right-pad the shorter one with zeros, then compare lexicographically.
/// </summary>
internal static class Sequencers
{
    public static int Compare(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return (left is null ? 0 : 1) - (right is null ? 0 : 1);
        }

        var length = Math.Max(left.Length, right.Length);
        return string.Compare(left.PadRight(length, '0'), right.PadRight(length, '0'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when <paramref name="incoming"/> is later than <paramref name="stored"/> (nothing stored = always newer).</summary>
    public static bool IsNewer(string incoming, string? stored) => Compare(incoming, stored) > 0;
}
