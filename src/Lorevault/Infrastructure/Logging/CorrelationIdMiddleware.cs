using System.Diagnostics;
using Serilog.Context;

namespace Lorevault.Infrastructure.Logging;

/// <summary>
/// Assigns every request a server-generated correlation id (the W3C trace id when tracing is active),
/// echoes it in <c>X-Correlation-Id</c> and pushes it into the Serilog log context.
/// A client-sent <c>X-Correlation-Id</c> is never adopted (a client could otherwise reuse another
/// request's id and pollute log searches); if well-formed it is logged as <c>ClientCorrelationId</c>.
/// </summary>
internal sealed class CorrelationIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Correlation-Id";
    public const string LogPropertyName = "CorrelationId";
    public const string ClientLogPropertyName = "ClientCorrelationId";
    public const string ItemKey = "Lorevault.CorrelationId";
    private const int MaxLength = 64;

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = NewId(Activity.Current);
        context.Items[ItemKey] = correlationId;
        context.TraceIdentifier = correlationId;

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        var clientId = context.Request.Headers[HeaderName].ToString();
        using (LogContext.PushProperty(LogPropertyName, correlationId))
        using (IsValid(clientId) ? LogContext.PushProperty(ClientLogPropertyName, clientId) : null)
        {
            await next(context);
        }
    }

    internal static string NewId(Activity? activity) =>
        activity is not null && activity.IdFormat == ActivityIdFormat.W3C
            ? activity.TraceId.ToHexString()
            : Guid.NewGuid().ToString("N");

    /// <summary>Client ids are only logged if short and made of safe characters (no log forging).</summary>
    public static bool IsValid(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= MaxLength
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    public static string? Get(HttpContext context) =>
        context.Items.TryGetValue(ItemKey, out var value) ? value as string : null;
}
