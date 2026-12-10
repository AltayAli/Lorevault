using System.Net;
using Lorevault.Infrastructure.Ollama;
using Lorevault.Tests.Support;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Lorevault.Tests.Unit;

public sealed class OllamaHealthCheckTests
{
    private static readonly OllamaOptions Options = new()
    {
        BaseUrl = new Uri("http://ollama.test/"),
        ChatModel = "qwen2.5:7b",
        EmbeddingModel = "bge-m3",
    };

    private static Task<HealthCheckResult> CheckAsync(HttpMessageHandler handler) =>
        new OllamaHealthCheck(new SingleClientFactory(handler), Microsoft.Extensions.Options.Options.Create(Options))
            .CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Healthy_when_both_models_are_pulled()
    {
        var result = await CheckAsync(FakeOllamaHandler.WithModels("qwen2.5:7b", "bge-m3:latest"));

        result.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task Unhealthy_and_names_the_missing_model()
    {
        var result = await CheckAsync(FakeOllamaHandler.WithModels("qwen2.5:7b"));

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Contain("bge-m3").And.NotContain("qwen2.5:7b");
    }

    [Fact]
    public async Task Unhealthy_when_ollama_is_unreachable()
    {
        var result = await CheckAsync(new ThrowingHandler());

        result.Status.Should().Be(HealthStatus.Unhealthy);
        result.Description.Should().Be("Ollama is not reachable.");
    }

    [Fact]
    public async Task Unhealthy_when_ollama_returns_an_error_status()
    {
        var result = await CheckAsync(FakeOllamaHandler.Failing(HttpStatusCode.InternalServerError));

        result.Status.Should().Be(HealthStatus.Unhealthy);
    }

    [Theory]
    [InlineData("bge-m3", new[] { "bge-m3:latest" }, true)]
    [InlineData("bge-m3", new[] { "bge-m3" }, true)]
    [InlineData("qwen2.5:7b", new[] { "qwen2.5:latest" }, false)]
    [InlineData("qwen2.5:7b", new[] { "qwen2.5:7b" }, true)]
    public void IsInstalled_treats_untagged_names_as_latest(string model, string[] installed, bool expected)
    {
        OllamaHealthCheck.IsInstalled(model, installed.ToHashSet(StringComparer.OrdinalIgnoreCase)).Should().Be(expected);
    }

    private sealed class SingleClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = Options.BaseUrl };
    }
}
