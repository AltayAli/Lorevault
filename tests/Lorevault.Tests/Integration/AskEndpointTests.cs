using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.ServerSentEvents;
using System.Text.Json;
using Lorevault.Features.Chat.Prompting;
using Lorevault.Infrastructure.Persistence;
using Lorevault.Infrastructure.Persistence.Model;
using Lorevault.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Pgvector;

namespace Lorevault.Tests.Integration;

/// <summary><c>POST /api/chat/ask</c> through HTTP: real auth, DB and retrieval; fake model and embedder.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class AskEndpointTests(LorevaultApiFactory factory) : IAsyncDisposable
{
    private const string SeedPrefix = "ask-tests/";
    private const int TopicAxis = 1010;

    private readonly RecordingEmbedder embedder = new(RecordingEmbedder.Axis(TopicAxis));
    private WebApplicationFactory<Program>? host;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        if (host is not null)
        {
            await host.DisposeAsync();
        }
    }

    [Fact]
    public async Task New_question_streams_meta_deltas_done_and_stores_the_exchange()
    {
        var chunkId = await SeedChunkAsync("Lorevault stores documents in S3.");
        using var client = Client(new ScriptedChatClient { Pieces = ["Stored ", "in S3."] });

        using var response = await AskAsync(client, new { question = "  Where are documents stored?  " });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.Should().Be("text/event-stream");
        var events = await ReadEventsAsync(response);
        events.Select(e => e.EventType).Should().Equal("meta", "delta", "delta", "done");
        string.Concat(events.Where(e => e.EventType == "delta").Select(e => Json(e)["text"].GetString()))
            .Should().Be("Stored in S3.");

        var meta = Json(events[0]);
        var conversationId = meta["conversationId"].GetGuid();
        var (conversation, messages) = await LoadAsync(conversationId);
        conversation.OwnerSub.Should().Be("sub-alice");
        conversation.Title.Should().Be("Where are documents stored?");
        messages.Select(m => (m.Ordinal, m.Role, m.Content)).Should().Equal(
            (0, MessageRole.User, "Where are documents stored?"),
            (1, MessageRole.Assistant, "Stored in S3."));
        messages[1].Id.Should().Be(meta["messageId"].GetGuid());
        messages[1].RetrievedChunkIds.Should().Contain(chunkId);
        messages[0].RetrievedChunkIds.Should().BeEmpty();
    }

    [Fact]
    public async Task Follow_up_sends_history_embeds_the_previous_question_and_appends()
    {
        await SeedChunkAsync("The basic plan costs 10 euros.");
        var chat = new ScriptedChatClient { Pieces = ["It costs 10 euros."] };
        using var client = Client(chat);
        var conversationId = await AskNewAsync(client, "What does the basic plan include?");
        var (first, _) = await LoadAsync(conversationId);

        using var response = await AskAsync(client, new { conversationId, question = "And its price?" });

        (await ReadEventsAsync(response)).Select(e => e.EventType).Should().Equal("meta", "delta", "done");
        embedder.Inputs[^1].Should().Be("What does the basic plan include?\nAnd its price?");
        chat.LastMessages.Select(m => m.Role).Should().Equal(ChatRole.System, ChatRole.User, ChatRole.Assistant, ChatRole.User);
        chat.LastMessages[1].Text.Should().Be("What does the basic plan include?");
        chat.LastMessages[^1].Text.Should().Contain("<question>\nAnd its price?\n</question>");
        chat.LastOptions!.AdditionalProperties.Should().ContainKey("num_ctx");

        var (conversation, messages) = await LoadAsync(conversationId);
        messages.Select(m => m.Ordinal).Should().Equal(0, 1, 2, 3);
        messages[2].Content.Should().Be("And its price?");
        conversation.UpdatedAt.Should().BeAfter(first.UpdatedAt);
        conversation.CreatedAt.Should().Be(first.CreatedAt);
    }

    [Fact]
    public async Task Someone_elses_conversation_is_not_found()
    {
        await SeedChunkAsync("Private notes.");
        using var alice = Client(new ScriptedChatClient());
        var conversationId = await AskNewAsync(alice, "Alice's question");
        using var bob = Client(new ScriptedChatClient(), "bob");

        using var response = await AskAsync(bob, new { conversationId, question = "Show me" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await LoadAsync(conversationId)).Messages.Should().HaveCount(2);
    }

    [Fact]
    public async Task Unknown_conversation_is_not_found()
    {
        using var client = Client(new ScriptedChatClient());

        using var response = await AskAsync(client, new { conversationId = Guid.CreateVersion7(), question = "Hi?" });

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n ")]
    public async Task Missing_question_is_rejected(string? question)
    {
        using var client = Client(new ScriptedChatClient());

        using var response = await AskAsync(client, new { question });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync(Ct)).Should().Contain("question");
        embedder.Inputs.Should().BeEmpty();
    }

    [Fact]
    public async Task Question_longer_than_the_limit_is_rejected()
    {
        using var client = Client(new ScriptedChatClient());

        using var response = await AskAsync(client, new { question = new string('x', 2_001) });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        embedder.Inputs.Should().BeEmpty();
    }

    [Fact]
    public async Task Question_at_the_limit_is_accepted()
    {
        using var client = Client(new ScriptedChatClient());

        using var response = await AskAsync(client, new { question = new string('x', 2_000) });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ReadEventsAsync(response)).Select(e => e.EventType).Should().EndWith("done");
    }

    [Fact]
    public async Task Anonymous_request_is_unauthorized()
    {
        using var client = Client(new ScriptedChatClient());
        client.DefaultRequestHeaders.Authorization = null;

        using var response = await AskAsync(client, new { question = "Hi?" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Failure_mid_stream_sends_an_error_event_and_stores_nothing()
    {
        using var client = Client(new ScriptedChatClient
        {
            Pieces = ["Partial"],
            FailAfterPieces = new HttpRequestException("ollama went away"),
        });

        using var response = await AskAsync(client, new { question = "Will this fail?" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var events = await ReadEventsAsync(response);
        events.Select(e => e.EventType).Should().Equal("meta", "delta", "error");
        Json(events[^1])["code"].GetString().Should().Be("generation_failed");
        (await ConversationExistsAsync(Json(events[0])["conversationId"].GetGuid())).Should().BeFalse();
    }

    [Fact]
    public async Task Empty_answer_sends_an_error_event_and_stores_nothing()
    {
        using var client = Client(new ScriptedChatClient { Pieces = ["  "] });

        using var response = await AskAsync(client, new { question = "Anything?" });

        var events = await ReadEventsAsync(response);
        events[^1].EventType.Should().Be("error");
        Json(events[^1])["code"].GetString().Should().Be("empty_answer");
        (await ConversationExistsAsync(Json(events[0])["conversationId"].GetGuid())).Should().BeFalse();
    }

    [Fact]
    public async Task Client_disconnect_cancels_generation_and_stores_nothing()
    {
        var chat = new ScriptedChatClient { Pieces = ["Thinking"], HangAfterPieces = true };
        using var client = Client(chat);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat/ask")
        {
            Content = JsonContent.Create(new { question = "Long answer please" }),
        };

        Guid conversationId;
        using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Ct))
        {
            await using var body = await response.Content.ReadAsStreamAsync(Ct);
            await using var events = SseParser.Create(body).EnumerateAsync(Ct).GetAsyncEnumerator(Ct);
            (await events.MoveNextAsync()).Should().BeTrue();
            conversationId = Json(events.Current)["conversationId"].GetGuid();
            (await events.MoveNextAsync()).Should().BeTrue();
            events.Current.EventType.Should().Be("delta");
        }

        await chat.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        // A regression that stores after cancellation would do so right after this point; give it time to show.
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);
        (await ConversationExistsAsync(conversationId)).Should().BeFalse();
    }

    [Fact]
    public async Task Question_without_matching_documents_still_gets_an_answer_with_no_chunk_ids()
    {
        await RemoveSeedAsync();
        var chat = new ScriptedChatClient { Pieces = [PromptBuilder.NotFoundEnglish] };
        // Negative on one axis: cosine similarity with every non-negative test vector is ≤ 0, far below MinScore.
        var offTopicVector = new float[DocumentChunk.EmbeddingDimensions];
        offTopicVector[TopicAxis] = -1;
        var offTopic = new RecordingEmbedder(offTopicVector);
        using var client = Client(chat, embedderOverride: offTopic);

        using var response = await AskAsync(client, new { question = "Who won the cup?" });

        var events = await ReadEventsAsync(response);
        events[^1].EventType.Should().Be("done");
        chat.LastMessages[^1].Text.Should().Contain("(no matching documents)");
        var (_, messages) = await LoadAsync(Json(events[0])["conversationId"].GetGuid());
        messages[1].RetrievedChunkIds.Should().BeEmpty();
    }

    [Fact]
    public async Task Question_with_a_nul_character_is_rejected()
    {
        using var client = Client(new ScriptedChatClient());

        using var response = await AskAsync(client, new { question = "bad\u0000question" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        embedder.Inputs.Should().BeEmpty();
    }

    [Fact]
    public async Task Nul_characters_in_the_answer_are_dropped_from_stream_and_store()
    {
        using var client = Client(new ScriptedChatClient { Pieces = ["A\u0000B", "\u0000"] });

        using var response = await AskAsync(client, new { question = "Odd model output?" });

        var events = await ReadEventsAsync(response);
        events.Select(e => e.EventType).Should().Equal("meta", "delta", "done");
        Json(events[1])["text"].GetString().Should().Be("AB");
        (await LoadAsync(Json(events[0])["conversationId"].GetGuid())).Messages[1].Content.Should().Be("AB");
    }

    [Fact]
    public async Task Conversation_deleted_while_answering_sends_an_error_event()
    {
        using var setup = Client(new ScriptedChatClient());
        var conversationId = await AskNewAsync(setup, "Keep this?");
        using var client = Client(new ScriptedChatClient
        {
            OnStart = async () =>
            {
                await using var scope = factory.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
                await db.Conversations.Where(c => c.Id == conversationId).ExecuteDeleteAsync(Ct);
            },
        });

        using var response = await AskAsync(client, new { conversationId, question = "Still there?" });

        var events = await ReadEventsAsync(response);
        events[^1].EventType.Should().Be("error");
        Json(events[^1])["code"].GetString().Should().Be("conversation_not_found");
        (await ConversationExistsAsync(conversationId)).Should().BeFalse();
    }

    [Fact]
    public async Task Stalled_generation_times_out_with_an_error_event()
    {
        var chat = new ScriptedChatClient { Pieces = ["Slow"], HangAfterPieces = true };
        using var client = Client(chat, answerTimeout: "00:00:01");

        using var response = await AskAsync(client, new { question = "Will this hang?" });

        var events = await ReadEventsAsync(response);
        events.Select(e => e.EventType).Should().Equal("meta", "delta", "error");
        Json(events[^1])["code"].GetString().Should().Be("answer_timeout");
        (await ConversationExistsAsync(Json(events[0])["conversationId"].GetGuid())).Should().BeFalse();
    }

    private HttpClient Client(
        ScriptedChatClient chat,
        string userName = "alice",
        RecordingEmbedder? embedderOverride = null,
        string? answerTimeout = null)
    {
        host ??= factory.WithWebHostBuilder(builder => builder
            .UseSetting("Chat:AnswerTimeout", answerTimeout ?? "00:02:00")
            .ConfigureTestServices(services =>
        {
            services.AddSingleton<SwitchableChatClient>();
            services.AddSingleton<IChatClient>(sp => sp.GetRequiredService<SwitchableChatClient>());
            services.AddSingleton<SwitchableEmbedder>();
            services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(sp => sp.GetRequiredService<SwitchableEmbedder>());
        }));

        host.Services.GetRequiredService<SwitchableChatClient>().Inner = chat;
        host.Services.GetRequiredService<SwitchableEmbedder>().Inner = embedderOverride ?? embedder;

        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.Create(userName));
        return client;
    }

    private static Task<HttpResponseMessage> AskAsync(HttpClient client, object body) =>
        client.PostAsJsonAsync("/api/chat/ask", body, Ct);

    private static async Task<Guid> AskNewAsync(HttpClient client, string question)
    {
        using var response = await AskAsync(client, new { question });
        var events = await ReadEventsAsync(response);
        events[^1].EventType.Should().Be("done");
        return Json(events[0])["conversationId"].GetGuid();
    }

    private static async Task<List<SseItem<string>>> ReadEventsAsync(HttpResponseMessage response)
    {
        await using var body = await response.Content.ReadAsStreamAsync(Ct);
        var items = new List<SseItem<string>>();
        await foreach (var item in SseParser.Create(body).EnumerateAsync(Ct))
        {
            items.Add(item);
        }

        return items;
    }

    private static Dictionary<string, JsonElement> Json(SseItem<string> item) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(item.Data)!;

    private async Task<long> SeedChunkAsync(string text)
    {
        await RemoveSeedAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
        var document = new Document { S3Key = $"{SeedPrefix}{Guid.NewGuid():N}.txt", Status = DocumentStatus.Indexed };
        document.Chunks.Add(new DocumentChunk
        {
            Ordinal = 0,
            Text = text,
            Embedding = new Vector(RecordingEmbedder.Axis(TopicAxis)),
            TokenCount = 1,
        });
        db.Documents.Add(document);
        await db.SaveChangesAsync(Ct);
        return document.Chunks[0].Id;
    }

    private async Task RemoveSeedAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
        await db.Documents.Where(d => d.S3Key.StartsWith(SeedPrefix)).ExecuteDeleteAsync(Ct);
    }

    private async Task<(Conversation Conversation, List<Message> Messages)> LoadAsync(Guid conversationId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
        var conversation = await db.Conversations.AsNoTracking().SingleAsync(c => c.Id == conversationId, Ct);
        var messages = await db.Messages.AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderBy(m => m.Ordinal)
            .ToListAsync(Ct);
        return (conversation, messages);
    }

    private async Task<bool> ConversationExistsAsync(Guid conversationId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();
        return await db.Conversations.AnyAsync(c => c.Id == conversationId, Ct);
    }

    /// <summary>One host per test class instance; each test swaps in its own fakes.</summary>
    private sealed class SwitchableChatClient : IChatClient
    {
        public ScriptedChatClient Inner { get; set; } = new();

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Inner.GetResponseAsync(messages, options, cancellationToken);

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Inner.GetStreamingResponseAsync(messages, options, cancellationToken);

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class SwitchableEmbedder : IEmbeddingGenerator<string, Embedding<float>>
    {
        public RecordingEmbedder Inner { get; set; } = new(new float[DocumentChunk.EmbeddingDimensions]);

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default) =>
            Inner.GenerateAsync(values, options, cancellationToken);

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
