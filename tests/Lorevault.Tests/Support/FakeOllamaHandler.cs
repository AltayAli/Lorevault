using System.Net;
using System.Text;

namespace Lorevault.Tests.Support;

/// <summary>Answers Ollama's <c>GET /api/tags</c> with a fixed model list (or a fixed failure).</summary>
internal sealed class FakeOllamaHandler(IReadOnlyList<string> models, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
{
    public static FakeOllamaHandler WithModels(params string[] models) => new(models);

    public static FakeOllamaHandler Failing(HttpStatusCode status) => new([], status);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri?.AbsolutePath != "/api/tags")
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        var body = "{\"models\":[" + string.Join(',', models.Select(m => $"{{\"name\":\"{m}\"}}")) + "]}";
        return Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        });
    }
}

internal sealed class ThrowingHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        throw new HttpRequestException("connection refused");
}
