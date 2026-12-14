using Lorevault.Features.Chat.Ask;
using Lorevault.Features.Chat.Conversations;
using Lorevault.Features.Chat.Prompting;
using Lorevault.Features.Chat.Retrieval;
using Lorevault.Infrastructure.Auth;

namespace Lorevault.Features.Chat;

internal static class ChatExtensions
{
    /// <summary>Retrieval-augmented chat. Needs <c>AddLorevaultInfrastructure</c> (DB, Ollama).</summary>
    public static IServiceCollection AddChat(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ChatRagOptions>()
            .Bind(configuration.GetSection(ChatRagOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddScoped<ChunkRetriever>();
        services.AddSingleton<PromptBuilder>();
        services.AddScoped<ConversationStore>();
        services.AddScoped<AnswerStreamer>();
        services.AddChatRateLimiting();

        return services;
    }

    public static IEndpointRouteBuilder MapChatEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var chat = endpoints.MapGroup("/api/chat")
            .RequireAuthorization(AuthPolicies.User)
            .WithTags("Chat");
        chat.MapAskEndpoint();
        chat.MapConversationEndpoints();
        return endpoints;
    }
}
