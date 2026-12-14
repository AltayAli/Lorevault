using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Lorevault.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lorevault.Tests.Integration;

/// <summary><c>/api/chat/conversations</c> through HTTP with real auth and DB. Each test uses fresh users.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class ConversationEndpointsTests(LorevaultApiFactory factory)
{
    private const string BaseUrl = "/api/chat/conversations";

    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly long[] SubMillisecondTicks = [1234570, 1234560, 1234550, 1, 0];

    private readonly string alice = UniqueUser();
    private readonly string bob = UniqueUser();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task List_pages_own_conversations_newest_first_without_repeats_or_gaps()
    {
        var oldest = await SeedAsync(alice, "oldest", T0);
        // Postgres orders uuids by their bytes = canonical text order.
        var tieIds = new[] { Guid.CreateVersion7(), Guid.CreateVersion7() }.OrderBy(g => g.ToString(), StringComparer.Ordinal).ToArray();
        var tieLow = await SeedAsync(alice, "tie low", T0.AddMinutes(1), id: tieIds[0]);
        var tieHigh = await SeedAsync(alice, "tie high", T0.AddMinutes(1), id: tieIds[1]);
        var newest = await SeedAsync(alice, "newest", T0.AddMinutes(3));
        await SeedAsync(bob, "bob's", T0.AddMinutes(4));
        using var client = Client(alice);

        var seen = new List<Guid>();
        var pages = 0;
        string? cursor = null;
        do
        {
            var url = cursor is null ? $"{BaseUrl}?limit=2" : $"{BaseUrl}?limit=2&cursor={Uri.EscapeDataString(cursor)}";
            using var page = await GetJsonAsync(client, url);
            var items = page.RootElement.GetProperty("items").EnumerateArray().ToList();
            items.Should().HaveCountLessThanOrEqualTo(2);
            seen.AddRange(items.Select(i => i.GetProperty("id").GetGuid()));
            cursor = page.RootElement.GetProperty("nextCursor").GetString();
            pages++;
        }
        while (cursor is not null);

        // Ties on updated_at are ordered by id descending, and the page boundary falls between them.
        seen.Should().Equal(newest, tieHigh, tieLow, oldest);
        pages.Should().Be(2); // last page is full: the extra-row probe still ends the list
    }

    [Fact]
    public async Task Paging_survives_microsecond_timestamps_and_sub_microsecond_seeds()
    {
        // Ticks below 1 µs are dropped by timestamptz: cursors must come from the stored value, not from the seed.
        var expected = SubMillisecondTicks
            .Select(ticks => T0.AddTicks(ticks))
            .ToList();
        var ids = new List<Guid>();
        foreach (var updatedAt in expected)
        {
            ids.Add(await SeedAsync(alice, $"t{updatedAt.Ticks}", updatedAt));
        }

        using var client = Client(alice);

        var seen = new List<Guid>();
        string? cursor = null;
        do
        {
            var url = cursor is null ? $"{BaseUrl}?limit=1" : $"{BaseUrl}?limit=1&cursor={Uri.EscapeDataString(cursor)}";
            using var page = await GetJsonAsync(client, url);
            seen.AddRange(page.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()));
            cursor = page.RootElement.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null && seen.Count <= ids.Count);

        // 1 tick and 0 ticks collapse to the same µs: their relative order comes from the id tie-break.
        seen.Should().HaveCount(5).And.OnlyHaveUniqueItems();
        seen.Take(3).Should().Equal(ids[0], ids[1], ids[2]);
        seen.Skip(3).Should().BeEquivalentTo([ids[3], ids[4]]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task Limit_bounds_are_accepted(int limit)
    {
        await SeedAsync(alice, "one", T0);
        using var client = Client(alice);

        using var page = await GetJsonAsync(client, $"{BaseUrl}?limit={limit}");

        page.RootElement.GetProperty("items").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Non_numeric_limit_is_rejected()
    {
        using var client = Client(alice);

        using var response = await client.GetAsync($"{BaseUrl}?limit=abc", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task List_item_has_title_and_timestamps()
    {
        var id = await SeedAsync(alice, "Where are documents stored?", T0);
        using var client = Client(alice);

        using var page = await GetJsonAsync(client, BaseUrl);

        var item = page.RootElement.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("id").GetGuid().Should().Be(id);
        item.GetProperty("title").GetString().Should().Be("Where are documents stored?");
        item.GetProperty("updatedAt").GetDateTimeOffset().Should().Be(T0);
        item.TryGetProperty("createdAt", out _).Should().BeTrue();
        page.RootElement.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Empty_list_has_no_cursor()
    {
        using var client = Client(alice);

        using var page = await GetJsonAsync(client, BaseUrl);

        page.RootElement.GetProperty("items").GetArrayLength().Should().Be(0);
        page.RootElement.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Default_page_size_applies_without_limit()
    {
        for (var i = 0; i < 21; i++)
        {
            await SeedAsync(alice, $"c{i}", T0.AddSeconds(i));
        }

        using var client = Client(alice);

        using var page = await GetJsonAsync(client, BaseUrl);

        page.RootElement.GetProperty("items").GetArrayLength().Should().Be(20);
        page.RootElement.GetProperty("nextCursor").GetString().Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData("limit=0", "limit")]
    [InlineData("limit=101", "limit")]
    [InlineData("cursor=not-a-cursor", "cursor")]
    [InlineData("cursor=", "cursor")]
    public async Task Invalid_paging_parameters_are_rejected(string query, string field)
    {
        using var client = Client(alice);

        using var response = await client.GetAsync($"{BaseUrl}?{query}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain(field);
    }

    [Fact]
    public async Task Get_returns_messages_in_order_without_chunk_ids()
    {
        var id = await SeedAsync(alice, "Plan?", T0, ("Plan?", "Basic."), ("Price?", "10 euros."));
        using var client = Client(alice);

        using var detail = await GetJsonAsync(client, $"{BaseUrl}/{id}");

        detail.RootElement.GetProperty("id").GetGuid().Should().Be(id);
        detail.RootElement.GetProperty("title").GetString().Should().Be("Plan?");
        var messages = detail.RootElement.GetProperty("messages").EnumerateArray().ToList();
        messages.Select(m => (m.GetProperty("role").GetString(), m.GetProperty("content").GetString())).Should().Equal(
            ("user", "Plan?"), ("assistant", "Basic."), ("user", "Price?"), ("assistant", "10 euros."));
        messages.Should().AllSatisfy(m => m.TryGetProperty("retrievedChunkIds", out _).Should().BeFalse());
        detail.RootElement.GetRawText().Should().NotContain("4242");
        detail.RootElement.GetProperty("hasEarlierMessages").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Someone_elses_conversation_is_not_found()
    {
        var id = await SeedAsync(bob, "Bob's", T0, ("q", "a"));
        using var client = Client(alice);

        using var response = await client.GetAsync($"{BaseUrl}/{id}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Theory]
    [InlineData("0197d3b4-0000-7000-8000-000000000000")]
    [InlineData("not-a-guid")]
    public async Task Unknown_conversation_is_not_found(string id)
    {
        using var client = Client(alice);

        using var response = await client.GetAsync($"{BaseUrl}/{id}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_removes_own_conversation_and_its_messages_only()
    {
        var mine = await SeedAsync(alice, "mine", T0, ("q", "a"));
        var other = await SeedAsync(alice, "other", T0, ("q", "a"));
        var bobs = await SeedAsync(bob, "bob's", T0, ("q", "a"));
        using var client = Client(alice);

        using var response = await client.DeleteAsync($"{BaseUrl}/{mine}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await CountsAsync(mine)).Should().Be((0, 0));
        (await CountsAsync(other)).Should().Be((1, 2));
        (await CountsAsync(bobs)).Should().Be((1, 2));
        using var again = await client.DeleteAsync($"{BaseUrl}/{mine}", Ct);
        again.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_of_someone_elses_conversation_is_not_found_and_keeps_it()
    {
        var bobs = await SeedAsync(bob, "bob's", T0, ("q", "a"));
        using var client = Client(alice);

        using var response = await client.DeleteAsync($"{BaseUrl}/{bobs}", Ct);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await CountsAsync(bobs)).Should().Be((1, 2));
    }

    [Theory]
    [InlineData("GET", BaseUrl)]
    [InlineData("GET", $"{BaseUrl}/0197d3b4-0000-7000-8000-000000000000")]
    [InlineData("DELETE", $"{BaseUrl}/0197d3b4-0000-7000-8000-000000000000")]
    public async Task Anonymous_request_is_unauthorized(string method, string url)
    {
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("GET", BaseUrl)]
    [InlineData("GET", $"{BaseUrl}/0197d3b4-0000-7000-8000-000000000000")]
    [InlineData("DELETE", $"{BaseUrl}/0197d3b4-0000-7000-8000-000000000000")]
    public async Task Caller_without_user_role_is_forbidden(string method, string url)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.Create(alice, realmRoles: []));

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), url), Ct);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private static string UniqueUser() => $"conv-{Guid.NewGuid():N}";

    private HttpClient Client(string userName)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.Create(userName));
        return client;
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
    }

    private Task<Guid> SeedAsync(string userName, string title, DateTimeOffset updatedAt, params (string Question, string Answer)[] exchanges) =>
        SeedAsync(userName, title, updatedAt, Guid.CreateVersion7(), exchanges);

    private async Task<Guid> SeedAsync(string userName, string title, DateTimeOffset updatedAt, Guid id, params (string Question, string Answer)[] exchanges)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
        var conversation = new Conversation { Id = id, OwnerSub = $"sub-{userName}", Title = title, UpdatedAt = updatedAt };
        var ordinal = 0;
        foreach (var (question, answer) in exchanges)
        {
            conversation.Messages.Add(new Message { Ordinal = ordinal++, Role = MessageRole.User, Content = question });
            conversation.Messages.Add(new Message
            {
                Ordinal = ordinal++,
                Role = MessageRole.Assistant,
                Content = answer,
                RetrievedChunkIds = [4242],
            });
        }

        db.Conversations.Add(conversation);
        await db.SaveChangesAsync(Ct);
        return conversation.Id;
    }

    private async Task<(int Conversations, int Messages)> CountsAsync(Guid conversationId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
        return (
            await db.Conversations.CountAsync(c => c.Id == conversationId, Ct),
            await db.Messages.CountAsync(m => m.ConversationId == conversationId, Ct));
    }
}
