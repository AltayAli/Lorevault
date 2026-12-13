using Amazon.DynamoDBv2.Model;
using Lorevault.Features.Ingestion.Events;

namespace Lorevault.Tests.Unit.Ingestion;

public sealed class S3EventItemTests
{
    [Fact]
    public void Created_item_maps_to_event_with_unquoted_etag_and_size()
    {
        var item = Item("ObjectCreated:Put", key: "docs/a b.pdf", eTag: "\"abc\"", size: "123");

        var parsed = S3EventItem.Parse(item, out var error);

        error.Should().BeNull();
        parsed.Should().Be(new S3ObjectEvent("2026-12-13T10:00:00.000Z#00A1", S3EventKind.Created, "docs/a b.pdf", "abc", 123, "00A1"));
    }

    [Theory]
    [InlineData("ObjectRemoved:Delete")]
    [InlineData("ObjectRemoved:DeleteMarkerCreated")]
    [InlineData("s3:ObjectRemoved:Delete")]
    public void Removed_item_maps_without_etag(string eventName)
    {
        var parsed = S3EventItem.Parse(Item(eventName, eTag: "ignored"), out _);

        parsed!.Kind.Should().Be(S3EventKind.Removed);
        parsed.ETag.Should().BeNull();
    }

    [Theory]
    [InlineData("ObjectRestore:Completed", "unsupported eventName")]
    [InlineData(null, "missing")]
    public void Unsupported_or_incomplete_items_are_rejected(string? eventName, string reason)
    {
        var parsed = S3EventItem.Parse(Item(eventName), out var error);

        parsed.Should().BeNull();
        error.Should().Contain(reason);
    }

    [Fact]
    public void Item_without_key_or_sequencer_is_rejected()
    {
        var withoutKey = Item("ObjectCreated:Put", eTag: "abc");
        withoutKey.Remove(S3EventItem.Key);
        var withoutSequencer = Item("ObjectCreated:Put", eTag: "abc");
        withoutSequencer.Remove(S3EventItem.Sequencer);

        S3EventItem.Parse(withoutKey, out _).Should().BeNull();
        S3EventItem.Parse(withoutSequencer, out _).Should().BeNull();
    }

    [Fact]
    public void Created_item_without_etag_is_rejected()
    {
        S3EventItem.Parse(Item("ObjectCreated:Put"), out var error).Should().BeNull();
        error.Should().Contain("eTag");
    }

    [Fact]
    public void Non_numeric_size_is_ignored()
    {
        S3EventItem.Parse(Item("ObjectCreated:Put", eTag: "abc", size: "-5"), out _)!.Size.Should().BeNull();
    }

    private static Dictionary<string, AttributeValue> Item(string? eventName, string key = "docs/a.pdf", string? eTag = null, string? size = null)
    {
        var item = new Dictionary<string, AttributeValue>
        {
            [S3EventItem.Bucket] = new() { S = "bucket" },
            [S3EventItem.SortKey] = new() { S = "2026-12-13T10:00:00.000Z#00A1" },
            [S3EventItem.Key] = new() { S = key },
            [S3EventItem.Sequencer] = new() { S = "00A1" },
        };
        if (eventName is not null)
        {
            item[S3EventItem.EventName] = new() { S = eventName };
        }

        if (eTag is not null)
        {
            item[S3EventItem.ETag] = new() { S = eTag };
        }

        if (size is not null)
        {
            item[S3EventItem.Size] = new() { N = size };
        }

        return item;
    }
}
