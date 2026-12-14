using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Lorevault.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Lorevault.Tests.Integration;

/// <summary>
/// Per-user question limit on <c>POST /api/chat/ask</c>. Each test gets its own host, so limiter state starts empty.
/// Requests use an empty question: it is rejected with 400 after the limiter, so a permit is spent without a model call.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class AskRateLimitTests(LorevaultApiFactory factory) : IAsyncDisposable
{
    private const int DefaultLimit = 10;

    private WebApplicationFactory<Program>? host;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        if (host is not null)
        {
            await host.DisposeAsync();
        }
    }

    [Fact]
    public async Task Eleventh_question_in_a_minute_gets_429_problem_with_retry_after()
    {
        using var alice = Client("alice");

        for (var i = 0; i < DefaultLimit; i++)
        {
            using var allowed = await AskAsync(alice);
            allowed.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"request {i + 1} is within the limit");
        }

        using var rejected = await AskAsync(alice);

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        rejected.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var retryAfter = rejected.Headers.RetryAfter!.Delta!.Value;
        retryAfter.Should().BeGreaterThan(TimeSpan.Zero).And.BeLessThanOrEqualTo(TimeSpan.FromMinutes(1));

        using var problem = JsonDocument.Parse(await rejected.Content.ReadAsStringAsync(Ct));
        problem.RootElement.GetProperty("status").GetInt32().Should().Be(429);
        problem.RootElement.GetProperty("title").GetString().Should().Be("Too many questions.");
        problem.RootElement.GetProperty("detail").GetString().Should().Be($"Try again in {(int)retryAfter.TotalSeconds} seconds.");
        problem.RootElement.GetProperty("correlationId").GetString().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Limit_is_per_user_and_only_on_ask()
    {
        using var alice = Client("alice", limit: 2);
        using var bob = Client("bob");
        await SpendAsync(alice, 2);

        using var aliceAgain = await AskAsync(alice);
        using var bobFirst = await AskAsync(bob);
        using var aliceList = await alice.GetAsync("/api/chat/conversations", Ct);

        aliceAgain.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        bobFirst.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        aliceList.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Configured_limit_is_used()
    {
        using var alice = Client("alice", limit: 1);

        using var first = await AskAsync(alice);
        using var second = await AskAsync(alice);

        first.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        second.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Unauthorized_callers_get_401_and_403_not_429()
    {
        using var anonymous = Client(userName: null, limit: 1);
        using var noRole = Client("norole", limit: 1, realmRoles: []);

        for (var i = 0; i < 3; i++)
        {
            using var anonymousResponse = await AskAsync(anonymous);
            using var noRoleResponse = await AskAsync(noRole);
            anonymousResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            noRoleResponse.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
    }

    private HttpClient Client(string? userName, int? limit = null, string[]? realmRoles = null)
    {
        // One host per test; the first call decides the limit.
        host ??= factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Chat:QuestionsPerMinute", (limit ?? DefaultLimit).ToString(System.Globalization.CultureInfo.InvariantCulture)));

        var client = host.CreateClient();
        if (userName is not null)
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", TestJwt.Create(userName, realmRoles: realmRoles));
        }

        return client;
    }

    private static async Task SpendAsync(HttpClient client, int count)
    {
        for (var i = 0; i < count; i++)
        {
            using var response = await AskAsync(client);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    private static Task<HttpResponseMessage> AskAsync(HttpClient client) =>
        client.PostAsJsonAsync("/api/chat/ask", new { question = "" }, Ct);
}
