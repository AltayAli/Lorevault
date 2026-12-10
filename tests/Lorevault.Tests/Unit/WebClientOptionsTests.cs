using Lorevault.Infrastructure.Web;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Lorevault.Tests.Unit;

public sealed class WebClientOptionsTests
{
    [Theory]
    [InlineData("http://localhost:4200", true)]
    [InlineData("https://app.example.test", true)]
    [InlineData("http://localhost:4200/", false)]
    [InlineData("http://localhost:4200/app", false)]
    [InlineData("localhost:4200", false)]
    [InlineData("ftp://localhost", false)]
    [InlineData("*", false)]
    public void IsOrigin_accepts_only_bare_http_origins(string value, bool expected)
    {
        WebClientOptions.IsOrigin(value).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://localhost:4200/")]
    public void Missing_or_malformed_origins_fail_validation(string? origin)
    {
        var settings = new Dictionary<string, string?>();
        if (origin is not null)
        {
            settings["WebClient:AllowedOrigins:0"] = origin;
        }

        using var provider = new ServiceCollection()
            .AddWebClientCors(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .BuildServiceProvider();

        var act = () => provider.GetRequiredService<IOptions<WebClientOptions>>().Value;

        act.Should().Throw<OptionsValidationException>();
    }
}
