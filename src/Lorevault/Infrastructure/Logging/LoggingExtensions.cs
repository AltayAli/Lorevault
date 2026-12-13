using Microsoft.Extensions.Options;
using Serilog;
using Serilog.Events;

namespace Lorevault.Infrastructure.Logging;

internal static class LoggingExtensions
{
    private const string HealthPathPrefix = "/health";

    private const string DashboardPathPrefix = "/hangfire";

    /// <summary>The open Hangfire dashboard POSTs here every few seconds.</summary>
    private const string DashboardStatsPath = "/hangfire/stats";

    public static WebApplicationBuilder AddLorevaultLogging(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<SeqOptions>()
            .Bind(builder.Configuration.GetSection(SeqOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddSerilog((services, logger) =>
        {
            var seq = services.GetRequiredService<IOptions<SeqOptions>>().Value;

            logger.ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .Enrich.WithProperty("Application", "Lorevault.Api")
                .WriteTo.Console(formatProvider: System.Globalization.CultureInfo.InvariantCulture);

            if (seq.ServerUrl is not null)
            {
                logger.WriteTo.Seq(seq.ServerUrl.ToString(), apiKey: seq.ApiKey, formatProvider: System.Globalization.CultureInfo.InvariantCulture);
            }
        });

        return builder;
    }

    public static IApplicationBuilder UseLorevaultRequestLogging(this IApplicationBuilder app) =>
        app.UseMiddleware<CorrelationIdMiddleware>()
            .UseSerilogRequestLogging(options =>
            {
                options.GetLevel = GetRequestLogLevel;
                options.EnrichDiagnosticContext = (diagnostics, http) =>
                {
                    diagnostics.Set("UserName", http.User.Identity?.Name ?? "anonymous");
                    diagnostics.Set("ClientIp", http.Connection.RemoteIpAddress?.ToString() ?? "unknown");
                };
            });

    /// <summary>
    /// Health probes: success → Verbose (no Seq flood), failure → Warning (an unhealthy dependency is
    /// reported once per probe, not as an application error). Successful dashboard views/polling → Debug. Everything else: 5xx/exception → Error.
    /// </summary>
    internal static LogEventLevel GetRequestLogLevel(HttpContext http, double elapsedMs, Exception? exception)
    {
        if (exception is not null)
        {
            return LogEventLevel.Error;
        }

        var status = http.Response.StatusCode;
        if (http.Request.Path.StartsWithSegments(HealthPathPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return status < StatusCodes.Status400BadRequest ? LogEventLevel.Verbose : LogEventLevel.Warning;
        }

        if (status < StatusCodes.Status400BadRequest && IsDashboardNoise(http.Request))
        {
            return LogEventLevel.Debug;
        }

        return status >= StatusCodes.Status500InternalServerError ? LogEventLevel.Error : LogEventLevel.Information;
    }

    /// <summary>
    /// Dashboard page views, assets and stats polling. Dashboard actions (retry, delete, requeue) and the
    /// login callback are POSTs and stay at Information: admin actions must remain visible.
    /// </summary>
    private static bool IsDashboardNoise(HttpRequest request) =>
        request.Path.StartsWithSegments(DashboardPathPrefix, StringComparison.OrdinalIgnoreCase)
        && (HttpMethods.IsGet(request.Method)
            || (HttpMethods.IsPost(request.Method) && request.Path.Equals(DashboardStatsPath, StringComparison.OrdinalIgnoreCase)));
}
