using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace Lorevault.Infrastructure.Ollama;

internal static class OllamaExtensions
{
    public const string HttpClientName = "ollama";
    private static readonly TimeSpan PooledConnectionLifetime = TimeSpan.FromMinutes(2);

    /// <summary>
    /// Registers Ollama behind the Microsoft.Extensions.AI abstractions:
    /// <see cref="IChatClient"/> (chat model) and <see cref="IEmbeddingGenerator{TInput,TEmbedding}"/> (embedding model).
    /// Feature code depends only on the abstractions, so tests can substitute fakes.
    /// </summary>
    public static IServiceCollection AddLorevaultOllama(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OllamaOptions>()
            .Bind(configuration.GetSection(OllamaOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient(HttpClientName, (sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<OllamaOptions>>().Value;
            client.BaseAddress = options.BaseUrl;
            client.Timeout = options.RequestTimeout;
        })
        // The chat/embedding clients are singletons holding one HttpClient for the process lifetime,
        // so handler rotation never happens; recycle pooled connections instead (DNS changes after
        // an ollama container restart are picked up).
        .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { PooledConnectionLifetime = PooledConnectionLifetime })
        .SetHandlerLifetime(Timeout.InfiniteTimeSpan);

        services.AddChatClient(sp => new OllamaApiClient(
                CreateHttpClient(sp),
                sp.GetRequiredService<IOptions<OllamaOptions>>().Value.ChatModel))
            .UseLogging();

        services.AddEmbeddingGenerator(sp => new OllamaApiClient(
                CreateHttpClient(sp),
                sp.GetRequiredService<IOptions<OllamaOptions>>().Value.EmbeddingModel))
            .UseLogging();

        return services;
    }

    private static HttpClient CreateHttpClient(IServiceProvider sp) =>
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(HttpClientName);
}
