using System.Net;
using Amazon.S3;
using Lorevault.Features.Admin.HangfireDashboard;
using Lorevault.Infrastructure.Ollama;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Testcontainers.PostgreSql;

namespace Lorevault.Tests.Support;

/// <summary>
/// Real API host against a throwaway pgvector Postgres (Testcontainers, one per test run via <see cref="ApiTestGroup"/>).
/// Keycloak is replaced by a locally trusted signing key; Ollama by a fake HTTP handler.
/// </summary>
public sealed class LorevaultApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string ChatModel = "qwen2.5:7b";
    public const string EmbeddingModel = "bge-m3";
    public const string HangfireClientId = "lorevault-hangfire";
    public const string KeycloakAuthorizeEndpoint = "http://localhost:8180/realms/lorevault/protocol/openid-connect/auth";

    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17")
        .WithDatabase("lorevault")
        .Build();

    public string ConnectionString => postgres.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await postgres.StartAsync(TestContext.Current.CancellationToken);

        // Start the host eagerly: WebApplicationFactory's lazy start is not thread-safe.
        _ = Server;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Lorevault", ConnectionString);
        builder.UseSetting("Keycloak:Authority", "http://keycloak.test/realms/lorevault");
        builder.UseSetting("Keycloak:PublicIssuer", TestJwt.Issuer);
        builder.UseSetting("Keycloak:Audience", TestJwt.Audience);
        builder.UseSetting("Keycloak:RequireHttpsMetadata", "false");
        builder.UseSetting("Ollama:BaseUrl", "http://ollama.test/");
        builder.UseSetting("Ollama:ChatModel", ChatModel);
        builder.UseSetting("Ollama:EmbeddingModel", EmbeddingModel);
        builder.UseSetting("Aws:Region", "eu-north-1");
        builder.UseSetting("Aws:BucketName", FakeS3.Bucket);
        builder.UseSetting("Aws:EventsTableName", "lorevault-s3-events");
        builder.UseSetting("Keycloak:HangfireClientId", HangfireClientId);
        builder.UseSetting("Keycloak:HangfireClientSecret", "test-hangfire-client-secret");
        builder.UseSetting("Hangfire:QueuePollInterval", "00:00:00.200");
        // No recurring poller / startup reconcile against the fake AWS endpoints; ingestion tests drive jobs directly.
        builder.UseSetting("Ingestion:ScheduleJobs", "false");
        builder.UseSetting("Serilog:MinimumLevel:Default", "Warning");

        builder.ConfigureTestServices(services =>
        {
            services.AddHttpClient(OllamaExtensions.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => FakeOllamaHandler.WithModels($"{ChatModel}", $"{EmbeddingModel}:latest"));

            // HeadBucket (ready check) succeeds without AWS credentials or network.
            services.AddSingleton<IAmazonS3>(_ => FakeS3.Create(new StatusHandler(HttpStatusCode.OK)));

            // Trust the test signing key directly; no OIDC metadata fetch from Keycloak.
            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                var configuration = new OpenIdConnectConfiguration { Issuer = TestJwt.Issuer };
                configuration.SigningKeys.Add(TestJwt.SigningKey);
                options.Configuration = configuration;
                // The framework post-configure already created a metadata-fetching manager, which wins over Configuration.
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });

            // Dashboard login: no discovery request; only the browser-facing authorize endpoint is needed to challenge.
            services.PostConfigure<OpenIdConnectOptions>(HangfireDashboardEndpoints.OidcScheme, options =>
            {
                var configuration = new OpenIdConnectConfiguration
                {
                    Issuer = TestJwt.Issuer,
                    AuthorizationEndpoint = KeycloakAuthorizeEndpoint,
                };
                options.Configuration = configuration;
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
            });
        });
    }
}
