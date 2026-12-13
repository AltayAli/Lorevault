using Lorevault.Infrastructure.Auth;
using Lorevault.Infrastructure.Aws;
using Lorevault.Infrastructure.Health;
using Lorevault.Infrastructure.Jobs;
using Lorevault.Infrastructure.Logging;
using Lorevault.Infrastructure.Ollama;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Web;

namespace Lorevault.Infrastructure;

internal static class InfrastructureExtensions
{
    public static IServiceCollection AddLorevaultInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
        {
            var correlationId = CorrelationIdMiddleware.Get(context.HttpContext);
            if (correlationId is not null)
            {
                context.ProblemDetails.Extensions["correlationId"] = correlationId;
            }
        });

        return services
            .AddKeycloakAuth(configuration)
            .AddLorevaultDataProtection(configuration)
            .AddLorevaultPersistence(configuration)
            .AddLorevaultOllama(configuration)
            .AddLorevaultAws(configuration)
            .AddLorevaultHangfire(configuration)
            .AddLorevaultHealthChecks()
            .AddWebClientCors(configuration);
    }
}
