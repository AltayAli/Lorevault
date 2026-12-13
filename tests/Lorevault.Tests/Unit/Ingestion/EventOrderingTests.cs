using Lorevault.Features.Ingestion.Events;

namespace Lorevault.Tests.Unit.Ingestion;

public sealed class EventOrderingTests
{
    [Theory]
    [InlineData("0055AED6DCD90281E5", "0055AED6DCD90281E6", -1)]
    [InlineData("0055AED6DCD90281E5", "0055AED6DCD90281E5", 0)]
    // Different lengths: right-pad with zeros, then compare ("0A" == "0A00", "0A01" > "0A").
    [InlineData("0A", "0A00", 0)]
    [InlineData("0A01", "0A", 1)]
    // Shorter but larger: "1" pads to "10", which is above "0F".
    [InlineData("1", "0F", 1)]
    [InlineData("00ff", "00FE", 1)]
    [InlineData(null, "00", -1)]
    [InlineData(null, null, 0)]
    public void Sequencers_compare_after_right_padding(string? left, string? right, int expectedSign)
    {
        Math.Sign(Sequencers.Compare(left, right)).Should().Be(expectedSign);
        Math.Sign(Sequencers.Compare(right, left)).Should().Be(-expectedSign);
    }

    [Fact]
    public void Anything_is_newer_than_no_stored_sequencer()
    {
        Sequencers.IsNewer("00", null).Should().BeTrue();
        Sequencers.IsNewer("01", "02").Should().BeFalse();
        Sequencers.IsNewer("02", "02").Should().BeFalse();
    }

    [Fact]
    public void Sort_key_is_fixed_width_utc_time_and_sequencer()
    {
        var time = new DateTimeOffset(2026, 12, 13, 12, 5, 7, 9, TimeSpan.FromHours(3));

        SortKeys.Format(time, "00AB").Should().Be("2026-12-13T09:05:07.009Z#00AB");
    }

    [Fact]
    public void Sort_key_string_order_follows_time_order()
    {
        var earlier = SortKeys.Format(new DateTimeOffset(2026, 12, 13, 9, 59, 59, 999, TimeSpan.Zero), "FF");
        var later = SortKeys.Format(new DateTimeOffset(2026, 12, 13, 10, 0, 0, 0, TimeSpan.Zero), "00");

        string.CompareOrdinal(earlier, later).Should().BeNegative();
    }

    [Fact]
    public void Poll_start_is_cursor_time_minus_overlap_without_sequencer()
    {
        var start = SortKeys.PollStart("2026-12-13T10:00:00.000Z#00AB", TimeSpan.FromMinutes(5));

        start.Should().Be("2026-12-13T09:55:00.000Z");
        // An event exactly at the window start is still read (key > start).
        string.CompareOrdinal("2026-12-13T09:55:00.000Z#00", start).Should().BePositive();
        string.CompareOrdinal("2026-12-13T09:54:59.999Z#FF", start).Should().BeNegative();
    }

    [Fact]
    public void Poll_start_without_cursor_reads_everything()
    {
        SortKeys.PollStart(null, TimeSpan.FromMinutes(5)).Should().BeNull();
    }

    [Fact]
    public void Poll_start_with_unparseable_cursor_uses_it_unchanged()
    {
        SortKeys.PollStart("garbage#01", TimeSpan.FromMinutes(5)).Should().Be("garbage#01");
    }

    [Fact]
    public void Zero_overlap_starts_at_the_cursor_time()
    {
        SortKeys.PollStart("2026-12-13T10:00:00.000Z#00AB", TimeSpan.Zero).Should().Be("2026-12-13T10:00:00.000Z");
    }
}
