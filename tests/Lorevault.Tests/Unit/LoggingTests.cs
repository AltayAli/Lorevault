using Lorevault.Infrastructure.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Serilog.Events;

namespace Lorevault.Tests.Unit;

public sealed class LoggingTests
{
    [Theory]
    [InlineData("/health/live", 200, LogEventLevel.Verbose)]
    [InlineData("/health/ready", 503, LogEventLevel.Warning)]
    [InlineData("/health/ready", 500, LogEventLevel.Warning)]
    [InlineData("/api/me", 200, LogEventLevel.Information)]
    [InlineData("/api/me", 401, LogEventLevel.Information)]
    [InlineData("/api/me", 500, LogEventLevel.Error)]
    public void Request_log_level_demotes_only_successful_health_probes(string path, int status, LogEventLevel expected)
    {
        var http = new DefaultHttpContext();
        http.Request.Path = path;
        http.Response.StatusCode = status;

        LoggingExtensions.GetRequestLogLevel(http, 1, exception: null).Should().Be(expected);
    }

    [Theory]
    [InlineData("GET", "/hangfire", 200, LogEventLevel.Debug)]
    [InlineData("GET", "/hangfire/js1825.js", 200, LogEventLevel.Debug)]
    [InlineData("POST", "/hangfire/stats", 200, LogEventLevel.Debug)]
    [InlineData("GET", "/hangfire", 302, LogEventLevel.Debug)]
    [InlineData("GET", "/hangfire", 403, LogEventLevel.Information)]
    [InlineData("POST", "/hangfire/jobs/actions/requeue", 204, LogEventLevel.Information)]
    [InlineData("POST", "/hangfire/signin-oidc", 302, LogEventLevel.Information)]
    [InlineData("POST", "/hangfire/stats", 500, LogEventLevel.Error)]
    public void Request_log_level_demotes_dashboard_views_and_polling_but_not_admin_actions(
        string method, string path, int status, LogEventLevel expected)
    {
        var http = new DefaultHttpContext();
        http.Request.Method = method;
        http.Request.Path = path;
        http.Response.StatusCode = status;

        LoggingExtensions.GetRequestLogLevel(http, 1, exception: null).Should().Be(expected);
    }

    [Fact]
    public void Request_log_level_is_error_when_an_exception_escaped()
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/health/live";

        LoggingExtensions.GetRequestLogLevel(http, 1, new InvalidOperationException()).Should().Be(LogEventLevel.Error);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("http://seq:80", true)]
    [InlineData("https://seq.example.test", true)]
    [InlineData("seq:80", false)]
    [InlineData("ftp://seq", false)]
    public void Seq_server_url_must_be_absolute_http(string? url, bool isValid)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Seq:ServerUrl"] = url })
            .Build();
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        builder.Configuration.AddConfiguration(configuration);
        builder.AddLorevaultLogging();
        using var provider = builder.Services.BuildServiceProvider();

        var act = () => provider.GetRequiredService<IOptions<SeqOptions>>().Value;

        if (isValid)
        {
            act.Should().NotThrow();
        }
        else
        {
            act.Should().Throw<OptionsValidationException>().WithMessage("*ServerUrl*");
        }
    }
}
