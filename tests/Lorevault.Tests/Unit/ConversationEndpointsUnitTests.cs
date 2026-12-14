using System.Buffers.Binary;
using System.Buffers.Text;
using System.Security.Claims;
using Lorevault.Features.Chat.Conversations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lorevault.Tests.Unit;

public sealed class ConversationEndpointsUnitTests
{
    private static readonly ClaimsPrincipal NoSub =
        new(new ClaimsIdentity([new Claim("preferred_username", "alice")], "test"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Cursor_round_trips()
    {
        var cursor = new ConversationCursor(new DateTimeOffset(2026, 12, 14, 18, 30, 1, TimeSpan.Zero).AddTicks(1230), Guid.CreateVersion7());

        ConversationCursor.TryDecode(cursor.Encode(), out var decoded).Should().BeTrue();

        decoded.Should().Be(cursor);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-cursor")]
    [InlineData("!!!!")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public void Malformed_cursor_is_rejected(string value)
    {
        ConversationCursor.TryDecode(value, out var cursor).Should().BeFalse();
        cursor.Should().BeNull();
    }

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(-1L)]
    [InlineData(0L)]
    [InlineData(3155378975999999999L)] // DateTimeOffset.MaxValue: Npgsql would map it to infinity
    [InlineData(630822815990000000L)] // 1999-12-31
    public void Cursor_with_out_of_range_ticks_is_rejected(long ticks)
    {
        var bytes = new byte[24];
        BinaryPrimitives.WriteInt64BigEndian(bytes, ticks);

        ConversationCursor.TryDecode(Base64Url.EncodeToString(bytes), out _).Should().BeFalse();
    }

    [Fact]
    public async Task List_with_token_without_sub_is_a_server_error()
    {
        var result = await ConversationEndpoints.ListAsync(null, null, NoSub, store: null!, Ct);

        result.Result.Should().BeOfType<ProblemHttpResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }

    [Fact]
    public async Task Get_with_token_without_sub_is_a_server_error()
    {
        var result = await ConversationEndpoints.GetAsync(Guid.CreateVersion7(), NoSub, store: null!, Ct);

        result.Result.Should().BeOfType<ProblemHttpResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }

    [Fact]
    public async Task Delete_with_token_without_sub_is_a_server_error()
    {
        var result = await ConversationEndpoints.DeleteAsync(Guid.CreateVersion7(), NoSub, store: null!, NullLogger<ConversationStore>.Instance, Ct);

        result.Result.Should().BeOfType<ProblemHttpResult>()
            .Which.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }
}
