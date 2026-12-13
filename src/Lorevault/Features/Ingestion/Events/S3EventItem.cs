using System.Globalization;
using Amazon.DynamoDBv2.Model;

namespace Lorevault.Features.Ingestion.Events;

/// <summary>
/// Item layout of the events table — the contract with the <c>S3Notifier</c> Lambda:
/// <c>bucket</c> (S, partition key), <c>sk</c> (S, sort key, see <see cref="SortKeys"/>), <c>eventName</c> (S, e.g.
/// <c>ObjectCreated:Put</c>), <c>key</c> (S, URL-decoded), <c>eTag</c> (S, creates only), <c>size</c> (N, creates only),
/// <c>sequencer</c> (S), <c>expiresAt</c> (N, epoch seconds, TTL).
/// </summary>
internal static class S3EventItem
{
    public const string Bucket = "bucket";
    public const string SortKey = "sk";
    public const string EventName = "eventName";
    public const string Key = "key";
    public const string ETag = "eTag";
    public const string Size = "size";
    public const string Sequencer = "sequencer";

    private const string CreatedPrefix = "ObjectCreated:";
    private const string RemovedPrefix = "ObjectRemoved:";

    /// <summary>Maps an item to an event; returns null with a reason when the item breaks the contract.</summary>
    public static S3ObjectEvent? Parse(Dictionary<string, AttributeValue> item, out string? error)
    {
        error = null;
        var sortKey = GetString(item, SortKey);
        var eventName = GetString(item, EventName);
        var key = GetString(item, Key);
        var sequencer = GetString(item, Sequencer);

        if (sortKey is null || eventName is null || string.IsNullOrEmpty(key) || string.IsNullOrEmpty(sequencer))
        {
            error = "missing sk, eventName, key or sequencer";
            return null;
        }

        var name = eventName.StartsWith("s3:", StringComparison.Ordinal) ? eventName[3..] : eventName;
        S3EventKind kind;
        if (name.StartsWith(CreatedPrefix, StringComparison.Ordinal))
        {
            kind = S3EventKind.Created;
        }
        else if (name.StartsWith(RemovedPrefix, StringComparison.Ordinal))
        {
            kind = S3EventKind.Removed;
        }
        else
        {
            error = $"unsupported eventName '{eventName}'";
            return null;
        }

        var eTag = GetString(item, ETag)?.Trim('"');
        if (kind == S3EventKind.Created && string.IsNullOrEmpty(eTag))
        {
            error = "create event without eTag";
            return null;
        }

        long? size = item.TryGetValue(Size, out var sizeValue)
            && long.TryParse(sizeValue.N, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : null;

        return new S3ObjectEvent(sortKey, kind, key, kind == S3EventKind.Created ? eTag : null, size, sequencer);
    }

    private static string? GetString(Dictionary<string, AttributeValue> item, string name) =>
        item.TryGetValue(name, out var value) ? value.S : null;
}
