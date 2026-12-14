using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace Lorevault.Features.Chat;

/// <summary>
/// Per-user question limit: a fixed one-minute window per Keycloak <c>sub</c>, applied only to
/// <c>POST /api/chat/ask</c>. Runs after authentication/authorization, so anonymous and forbidden callers get
/// 401/403 and never consume a permit; every authorized request (including ones later rejected as invalid) does.
/// State is in memory: the API runs as a single local instance.
/// </summary>
internal static class ChatRateLimiting
{
    public const string AskPolicy = "chat-ask";

    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    public static IServiceCollection AddChatRateLimiting(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = OnRejectedAsync;
            options.AddPolicy(AskPolicy, Partition);
        });

    internal static RateLimitPartition<string> Partition(HttpContext context)
    {
        var permits = context.RequestServices.GetRequiredService<IOptions<ChatRagOptions>>().Value.QuestionsPerMinute;

        // The endpoint answers 500 for a token without sub; those requests share one bucket instead of going unlimited.
        var key = ChatUser.OwnerSub(context.User) ?? string.Empty;

        return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permits,
            Window = Window,
            QueueLimit = 0,
            AutoReplenishment = true,
        });
    }

    private static async ValueTask OnRejectedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait) ? wait : Window;
        var retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));

        http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        http.Response.Headers.RetryAfter = retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(ChatRateLimiting));
        ChatLog.QuestionRateLimited(logger, ChatUser.OwnerSub(http.User) ?? "(none)", retryAfterSeconds);

        var problems = http.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails =
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many questions.",
                Detail = $"Try again in {retryAfterSeconds} seconds.",
            },
        });
    }
}
