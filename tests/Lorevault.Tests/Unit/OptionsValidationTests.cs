using Amazon;
using Amazon.DynamoDBv2;
using Amazon.S3;
using Lorevault.Features.Admin.HangfireDashboard;
using Lorevault.Features.Chat;
using Lorevault.Features.Ingestion;
using Lorevault.Infrastructure.Auth;
using Lorevault.Infrastructure.Aws;
using Lorevault.Infrastructure.Jobs;
using Lorevault.Infrastructure.Ollama;
using Lorevault.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Lorevault.Tests.Unit;

public sealed class OptionsValidationTests
{
    private static readonly Dictionary<string, string?> ValidSettings = new()
    {
        ["Keycloak:Authority"] = "http://keycloak:8080/realms/lorevault",
        ["Keycloak:PublicIssuer"] = "http://localhost:8180/realms/lorevault/",
        ["Keycloak:Audience"] = "lorevault-api",
        ["Keycloak:RequireHttpsMetadata"] = "false",
        ["Ollama:BaseUrl"] = "http://ollama:11434",
        ["Ollama:ChatModel"] = "qwen2.5:7b",
        ["Ollama:EmbeddingModel"] = "bge-m3",
        ["Aws:Region"] = "eu-north-1",
        ["Aws:BucketName"] = "lorevault-docs",
        ["Aws:EventsTableName"] = "lorevault-s3-events",
        ["Keycloak:HangfireClientId"] = "lorevault-hangfire",
        ["Keycloak:HangfireClientSecret"] = "0123456789abcdef-secret",
        ["ConnectionStrings:Lorevault"] = "Host=localhost;Database=lorevault;Username=app;Password=unused",
    };

    private static ServiceProvider Build(Action<Dictionary<string, string?>>? change = null)
    {
        var settings = new Dictionary<string, string?>(ValidSettings);
        change?.Invoke(settings);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();

        return new ServiceCollection()
            .AddKeycloakAuth(configuration)
            .AddLorevaultOllama(configuration)
            .AddLorevaultAws(configuration)
            .AddLorevaultHangfire(configuration)
            .AddHangfireDashboardAuth(configuration)
            .AddIngestion(configuration)
            .AddChat(configuration)
            .BuildServiceProvider();
    }

    [Fact]
    public void Valid_settings_bind()
    {
        using var provider = Build();

        var keycloak = provider.GetRequiredService<IOptions<KeycloakOptions>>().Value;
        var ollama = provider.GetRequiredService<IOptions<OllamaOptions>>().Value;

        keycloak.ValidIssuer.Should().Be("http://localhost:8180/realms/lorevault");
        keycloak.RequireHttpsMetadata.Should().BeFalse();
        ollama.RequestTimeout.Should().Be(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void ValidIssuer_falls_back_to_authority()
    {
        using var provider = Build(s => s.Remove("Keycloak:PublicIssuer"));

        provider.GetRequiredService<IOptions<KeycloakOptions>>().Value.ValidIssuer
            .Should().Be("http://keycloak:8080/realms/lorevault");
    }

    [Theory]
    [InlineData("Keycloak:Authority")]
    [InlineData("Keycloak:Audience")]
    public void Missing_keycloak_setting_fails_validation(string key)
    {
        using var provider = Build(s => s.Remove(key));

        var act = () => provider.GetRequiredService<IOptions<KeycloakOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void Http_authority_fails_validation_when_https_metadata_is_required()
    {
        using var provider = Build(s => s.Remove("Keycloak:RequireHttpsMetadata"));

        var act = () => provider.GetRequiredService<IOptions<KeycloakOptions>>().Value;

        act.Should().Throw<OptionsValidationException>().WithMessage("*RequireHttpsMetadata*");
    }

    [Fact]
    public void Https_authority_passes_with_https_metadata_required()
    {
        using var provider = Build(s =>
        {
            s.Remove("Keycloak:RequireHttpsMetadata");
            s["Keycloak:Authority"] = "https://keycloak.example.test/realms/lorevault";
        });

        provider.GetRequiredService<IOptions<KeycloakOptions>>().Value.RequireHttpsMetadata.Should().BeTrue();
    }

    [Theory]
    [InlineData("Keycloak:Authority", "keycloak:8080")]
    [InlineData("Keycloak:PublicIssuer", "/realms/lorevault")]
    public void Non_http_keycloak_urls_fail_validation(string key, string value)
    {
        using var provider = Build(s => s[key] = value);

        var act = () => provider.GetRequiredService<IOptions<KeycloakOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }

    [Theory]
    [InlineData("Ollama:BaseUrl", null)]
    [InlineData("Ollama:ChatModel", "")]
    [InlineData("Ollama:EmbeddingModel", null)]
    [InlineData("Ollama:RequestTimeout", "00:00:01")]
    public void Invalid_ollama_setting_fails_validation(string key, string? value)
    {
        using var provider = Build(s => s[key] = value);

        var act = () => provider.GetRequiredService<IOptions<OllamaOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void Valid_aws_settings_bind()
    {
        using var provider = Build();

        var aws = provider.GetRequiredService<IOptions<AwsOptions>>().Value;

        aws.Region.Should().Be("eu-north-1");
        aws.BucketName.Should().Be("lorevault-docs");
        aws.EventsTableName.Should().Be("lorevault-s3-events");
    }

    [Fact]
    public void Aws_clients_use_the_configured_region_without_contacting_aws()
    {
        using var provider = Build();

        provider.GetRequiredService<IAmazonS3>().Config.RegionEndpoint.Should().Be(RegionEndpoint.EUNorth1);
        provider.GetRequiredService<IAmazonDynamoDB>().Config.RegionEndpoint.Should().Be(RegionEndpoint.EUNorth1);
    }

    [Theory]
    [InlineData("Aws:Region", null)]
    [InlineData("Aws:Region", "Frankfurt")]
    [InlineData("Aws:BucketName", "")]
    [InlineData("Aws:BucketName", "Upper_Case")]
    [InlineData("Aws:BucketName", "ab")]
    [InlineData("Aws:EventsTableName", null)]
    [InlineData("Aws:EventsTableName", "bad table")]
    public void Invalid_aws_setting_fails_validation(string key, string? value)
    {
        using var provider = Build(s => s[key] = value);

        var act = () => provider.GetRequiredService<IOptions<AwsOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void Valid_hangfire_settings_bind_with_defaults()
    {
        using var provider = Build();

        var hangfire = provider.GetRequiredService<IOptions<HangfireOptions>>().Value;
        var dashboard = provider.GetRequiredService<IOptions<HangfireDashboardOptions>>().Value;

        hangfire.WorkerCount.Should().Be(2);
        hangfire.QueuePollInterval.Should().Be(TimeSpan.FromSeconds(15));
        dashboard.HangfireClientId.Should().Be("lorevault-hangfire");
    }

    [Theory]
    [InlineData("Hangfire:WorkerCount", "0")]
    [InlineData("Hangfire:WorkerCount", "17")]
    [InlineData("Hangfire:QueuePollInterval", "00:00:00")]
    [InlineData("Hangfire:QueuePollInterval", "01:00:00")]
    public void Invalid_hangfire_setting_fails_validation(string key, string value)
    {
        using var provider = Build(s => s[key] = value);

        var act = () => provider.GetRequiredService<IOptions<HangfireOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }

    [Theory]
    [InlineData("Keycloak:HangfireClientId", null)]
    [InlineData("Keycloak:HangfireClientSecret", null)]
    [InlineData("Keycloak:HangfireClientSecret", "too-short")]
    [InlineData("Keycloak:HangfireClientSecret", "change-me-generate-a-long-random-value")]
    public void Invalid_dashboard_client_setting_fails_validation(string key, string? value)
    {
        using var provider = Build(s => s[key] = value);

        var act = () => provider.GetRequiredService<IOptions<HangfireDashboardOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void Hangfire_without_connection_string_fails_fast()
    {
        var configuration = new ConfigurationBuilder().Build();

        var act = () => new ServiceCollection().AddLorevaultHangfire(configuration);

        act.Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings:Lorevault*");
    }

    [Fact]
    public void Missing_connection_string_fails_fast()
    {
        var configuration = new ConfigurationBuilder().Build();

        var act = () => new ServiceCollection().AddLorevaultPersistence(configuration);

        act.Should().Throw<InvalidOperationException>().WithMessage("*ConnectionStrings:Lorevault*");
    }

    [Fact]
    public void Valid_ingestion_settings_bind_with_defaults()
    {
        using var provider = Build();

        var ingestion = provider.GetRequiredService<IOptions<IngestionOptions>>().Value;
        var upload = provider.GetRequiredService<IOptions<UploadOptions>>().Value;

        ingestion.PollOverlap.Should().Be(TimeSpan.FromMinutes(5));
        ingestion.ScheduleJobs.Should().BeTrue();
        ingestion.ChunkMaxTokens.Should().Be(512);
        upload.MaxBytes.Should().Be(20 * 1024 * 1024);
    }

    [Theory]
    [InlineData("Ingestion:PollOverlap", "02:00:00")]
    [InlineData("Ingestion:ChunkMaxTokens", "10")]
    [InlineData("Ingestion:ChunkOverlapTokens", "300")]
    [InlineData("Ingestion:EmbeddingBatchSize", "0")]
    [InlineData("Ingestion:MaxExtractedChars", "10")]
    public void Invalid_ingestion_setting_fails_validation(string key, string value)
    {
        using var provider = Build(s => s[key] = value);

        var act = () => provider.GetRequiredService<IOptions<IngestionOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void Valid_chat_settings_bind_with_defaults()
    {
        using var provider = Build();

        var chat = provider.GetRequiredService<IOptions<ChatRagOptions>>().Value;

        chat.TopK.Should().Be(5);
        chat.NumCtx.Should().Be(8192);
        chat.MaxQuestionChars.Should().Be(2000);
    }

    [Theory]
    [InlineData("Chat:TopK", "0")]
    [InlineData("Chat:MinScore", "1.5")]
    [InlineData("Chat:NumCtx", "1024")]
    [InlineData("Chat:MaxAnswerTokens", "5000")]
    [InlineData("Chat:HistoryMaxMessages", "-1")]
    public void Invalid_chat_setting_fails_validation(string key, string value)
    {
        using var provider = Build(s => s[key] = value);

        var act = () => provider.GetRequiredService<IOptions<ChatRagOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void Invalid_upload_limit_fails_validation(string value)
    {
        using var provider = Build(s => s["Upload:MaxBytes"] = value);

        var act = () => provider.GetRequiredService<IOptions<UploadOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }
}
