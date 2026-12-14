using Lorevault.Infrastructure.Logging;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;

namespace Lorevault.Infrastructure.Web;

internal static class WebClientCors
{
    public const string PolicyName = "web-client";

    /// <summary>Bearer tokens travel in the Authorization header, so no credentials (cookies) are allowed.</summary>
    public static IServiceCollection AddWebClientCors(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<WebClientOptions>()
            .Bind(configuration.GetSection(WebClientOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddCors();
        services.AddOptions<CorsOptions>()
            .Configure<IOptions<WebClientOptions>>((cors, webClient) => cors.AddPolicy(PolicyName, policy => policy
                .WithOrigins(webClient.Value.AllowedOrigins)
                .WithMethods("GET", "POST", "PUT", "DELETE")
                .WithHeaders("Authorization", "Content-Type", CorrelationIdMiddleware.HeaderName)
                // Retry-After: the SPA shows when a rate-limited (429) question can be sent again.
                .WithExposedHeaders(CorrelationIdMiddleware.HeaderName, "Retry-After")
                .SetPreflightMaxAge(TimeSpan.FromMinutes(10))));

        return services;
    }
}
