using System.Net;
using Lorevault.Infrastructure.Logging;
using Lorevault.Tests.Support;

namespace Lorevault.Tests.Integration;

[Collection(ApiTestGroup.Name)]
public sealed class HttpPipelineTests(LorevaultApiFactory factory)
{
    private static readonly Uri LiveUri = new("/health/live", UriKind.Relative);

    [Fact]
    public async Task Client_correlation_id_is_not_adopted()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, LiveUri);
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, "abc-123");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Should().ContainSingle()
            .Which.Should().NotBe("abc-123").And.MatchRegex("^[0-9a-f]{32}$");
    }

    [Fact]
    public async Task Response_gets_a_generated_correlation_id_when_the_client_sends_none()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(LiveUri, TestContext.Current.CancellationToken);

        response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Should().ContainSingle().Which.Should().MatchRegex("^[0-9a-f]{32}$");
    }

    [Fact]
    public async Task Problem_details_carry_the_correlation_id()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/api/me", UriKind.Relative));
        request.Headers.Add(CorrelationIdMiddleware.HeaderName, "trace-me");
        request.Headers.Accept.ParseAdd("application/problem+json");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var correlationId = response.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single();
        body.Should().Contain($"\"correlationId\":\"{correlationId}\"").And.NotContain("trace-me");
    }

    [Fact]
    public async Task Cors_preflight_allows_the_spa_origin()
    {
        var response = await SendPreflightAsync("http://localhost:4200");

        response.Headers.GetValues("Access-Control-Allow-Origin").Should().ContainSingle().Which.Should().Be("http://localhost:4200");
        response.Headers.Contains("Access-Control-Allow-Credentials").Should().BeFalse();
    }

    [Fact]
    public async Task Cors_response_exposes_correlation_id_and_retry_after_to_the_spa()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri("/health/live", UriKind.Relative));
        request.Headers.Add("Origin", "http://localhost:4200");

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        var exposed = response.Headers.GetValues("Access-Control-Expose-Headers")
            .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries));
        exposed.Should().Contain([CorrelationIdMiddleware.HeaderName, "Retry-After"]);
    }

    [Fact]
    public async Task Cors_preflight_rejects_unknown_origins()
    {
        var response = await SendPreflightAsync("http://evil.test");

        response.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    private async Task<HttpResponseMessage> SendPreflightAsync(string origin)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, new Uri("/api/me", UriKind.Relative));
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "authorization");
        return await client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
