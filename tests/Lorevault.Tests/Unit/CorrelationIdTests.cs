using System.Diagnostics;
using Lorevault.Infrastructure.Logging;

namespace Lorevault.Tests.Unit;

public sealed class CorrelationIdTests
{
    [Theory]
    [InlineData("abc-123")]
    [InlineData("A_b.C-9")]
    [InlineData("0123456789012345678901234567890123456789012345678901234567890123")] // 64 chars
    public void IsValid_accepts_short_safe_client_ids(string value)
    {
        CorrelationIdMiddleware.IsValid(value).Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("line\nbreak")]
    [InlineData("quote\"inject")]
    [InlineData("ünicode")]
    [InlineData("01234567890123456789012345678901234567890123456789012345678901234")] // 65 chars
    public void IsValid_rejects_missing_or_unsafe_client_ids(string? value)
    {
        CorrelationIdMiddleware.IsValid(value).Should().BeFalse();
    }

    [Fact]
    public void NewId_uses_the_w3c_trace_id_when_an_activity_is_running()
    {
        using var activity = new Activity("test").SetIdFormat(ActivityIdFormat.W3C).Start();

        CorrelationIdMiddleware.NewId(activity).Should().Be(activity.TraceId.ToHexString());
    }

    [Fact]
    public void NewId_generates_a_fresh_id_without_an_activity()
    {
        var first = CorrelationIdMiddleware.NewId(null);
        var second = CorrelationIdMiddleware.NewId(null);

        first.Should().MatchRegex("^[0-9a-f]{32}$").And.NotBe(second);
    }
}
