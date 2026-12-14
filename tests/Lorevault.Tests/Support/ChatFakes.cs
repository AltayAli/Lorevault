using System.Runtime.CompilerServices;
using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.Extensions.AI;

namespace Lorevault.Tests.Support;

/// <summary>Streams a fixed answer in pieces; can fail midway or hang until the request is cancelled.</summary>
internal sealed class ScriptedChatClient : IChatClient
{
    public IReadOnlyList<string> Pieces { get; init; } = ["Hello", " world."];

    /// <summary>Thrown after all <see cref="Pieces"/> were streamed.</summary>
    public Exception? FailAfterPieces { get; init; }

    /// <summary>After the pieces, wait until the caller cancels (client disconnect).</summary>
    public bool HangAfterPieces { get; init; }

    /// <summary>Runs before the first piece (e.g. to change the database while the answer is "generated").</summary>
    public Func<Task>? OnStart { get; init; }

    public List<ChatMessage> LastMessages { get; } = [];

    public ChatOptions? LastOptions { get; private set; }

    /// <summary>Completed when a hanging stream observed cancellation.</summary>
    public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        LastMessages.Clear();
        LastMessages.AddRange(messages);
        LastOptions = options;

        if (OnStart is not null)
        {
            await OnStart();
        }

        foreach (var piece in Pieces)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, piece);
        }

        yield return new ChatResponseUpdate
        {
            Role = ChatRole.Assistant,
            Contents = [new UsageContent(new UsageDetails { InputTokenCount = 120, OutputTokenCount = 7 })],
        };

        if (FailAfterPieces is not null)
        {
            throw FailAfterPieces;
        }

        if (HangAfterPieces)
        {
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally
            {
                Cancelled.TrySetResult();
            }
        }
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("The ask endpoint streams.");

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

/// <summary>Returns one fixed vector for every input and records the inputs.</summary>
internal sealed class RecordingEmbedder(float[] vector) : IEmbeddingGenerator<string, Embedding<float>>
{
    public List<string> Inputs { get; } = [];

    public static float[] Axis(int index)
    {
        var values = new float[DocumentChunk.EmbeddingDimensions];
        values[index] = 1;
        return values;
    }

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        var inputs = values.ToList();
        Inputs.AddRange(inputs);
        return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(inputs.Select(_ => new Embedding<float>(vector))));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}
