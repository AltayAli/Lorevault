using System.Net;
using Amazon.Runtime;
using Amazon.S3;

namespace Lorevault.Tests.Support;

/// <summary>Routes AWS SDK traffic to an in-memory handler (no network, no real credentials).</summary>
internal sealed class FakeAwsHttpClientFactory(HttpMessageHandler handler) : HttpClientFactory
{
    public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(handler, disposeHandler: false);

    public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;

    public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => true;
}

/// <summary>Answers every request with a fixed status code (empty body).</summary>
internal sealed class StatusHandler(HttpStatusCode status) : HttpMessageHandler
{
    public List<HttpRequestMessage> Requests { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(new HttpResponseMessage(status) { RequestMessage = request });
    }
}

internal static class FakeS3
{
    public const string Bucket = "lorevault-test-bucket";

    public static AmazonS3Client Create(HttpMessageHandler handler, AWSCredentials? credentials = null) =>
        new(credentials ?? new BasicAWSCredentials("test-access-key", "test-secret-key"), new AmazonS3Config
        {
            ServiceURL = "http://s3.test",
            ForcePathStyle = true,
            AuthenticationRegion = "eu-north-1",
            MaxErrorRetry = 0,
            HttpClientFactory = new FakeAwsHttpClientFactory(handler),
        });
}

internal sealed class MissingCredentials : AWSCredentials
{
    public override ImmutableCredentials GetCredentials() =>
        throw new Lorevault.Infrastructure.Aws.MissingAwsCredentialsException(new InvalidOperationException("no env vars"));
}
