using System.Runtime.CompilerServices;
using Hangfire;
using Hangfire.Common;
using Hangfire.States;
using Lorevault.Features.Ingestion.Events;
using Lorevault.Features.Ingestion.Jobs;
using Lorevault.Features.Ingestion.Storage;
using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.Extensions.AI;

namespace Lorevault.Tests.Support;

/// <summary>In-memory bucket. ETags are unquoted, like the store contract.</summary>
internal sealed class FakeObjectStore : IObjectStore
{
    private readonly Dictionary<string, (byte[] Content, string ContentType, string ETag)> objects = new(StringComparer.Ordinal);

    public List<string> Downloads { get; } = [];

    public Exception? FailListWith { get; set; }

    public string Put(string key, byte[] content, string contentType)
    {
        var eTag = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content)[..16]);
        objects[key] = (content, contentType, eTag);
        return eTag;
    }

    public string Put(string key, string text, string contentType = "text/plain") =>
        Put(key, System.Text.Encoding.UTF8.GetBytes(text), contentType);

    public void Delete(string key) => objects.Remove(key);

    public Task<ObjectDownload> DownloadAsync(string key, string? expectedETag, long maxBytes, CancellationToken cancellationToken)
    {
        Downloads.Add(key);
        if (!objects.TryGetValue(key, out var item))
        {
            return Task.FromResult(new ObjectDownload(DownloadStatus.NotFound));
        }

        if (expectedETag is not null && expectedETag != item.ETag)
        {
            return Task.FromResult(new ObjectDownload(DownloadStatus.Changed));
        }

        return Task.FromResult(item.Content.Length > maxBytes
            ? new ObjectDownload(DownloadStatus.TooLarge, item.ETag, item.ContentType, item.Content.Length)
            : new ObjectDownload(DownloadStatus.Ok, item.ETag, item.ContentType, item.Content.Length, item.Content));
    }

    public Task<bool> ExistsAsync(string key, CancellationToken cancellationToken) => Task.FromResult(objects.ContainsKey(key));

    public async IAsyncEnumerable<StoredObjectInfo> ListAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        if (FailListWith is not null)
        {
            throw FailListWith;
        }

        foreach (var (key, item) in objects)
        {
            yield return new StoredObjectInfo(key, item.ETag, item.Content.Length);
        }
    }
}

/// <summary>Deterministic 1024-dim vectors: one axis per distinct text (hash), so equal texts get equal vectors.</summary>
internal sealed class FakeEmbedder(int dimensions = DocumentChunk.EmbeddingDimensions) : IEmbeddingGenerator<string, Embedding<float>>
{
    public Exception? FailWith { get; set; }

    public int Calls { get; private set; }

    public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (FailWith is not null)
        {
            throw FailWith;
        }

        var embeddings = values.Select(text =>
        {
            var vector = new float[dimensions];
            vector[(int)((uint)StringComparer.Ordinal.GetHashCode(text) % (uint)dimensions)] = 1f;
            return new Embedding<float>(vector);
        });
        return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => null;

    public void Dispose()
    {
    }
}

internal sealed class FakeEventSource : IS3EventSource
{
    public List<S3ObjectEvent> Events { get; } = [];

    public List<string?> Requests { get; } = [];

    public Exception? FailWith { get; set; }

    public Task<IReadOnlyList<S3ObjectEvent>> ReadAfterAsync(string? exclusiveStartSortKey, CancellationToken cancellationToken)
    {
        Requests.Add(exclusiveStartSortKey);
        if (FailWith is not null)
        {
            throw FailWith;
        }

        IReadOnlyList<S3ObjectEvent> result = Events
            .Where(e => exclusiveStartSortKey is null || string.CompareOrdinal(e.SortKey, exclusiveStartSortKey) > 0)
            .OrderBy(e => e.SortKey, StringComparer.Ordinal)
            .ToList();
        return Task.FromResult(result);
    }
}

/// <summary>Records enqueued jobs instead of storing them.</summary>
internal sealed class RecordingJobClient : IBackgroundJobClient
{
    public List<Job> Created { get; } = [];

    public IEnumerable<ObjectChange> Changes => Created.Select(j => j.Args[0]).OfType<ObjectChange>();

    public string Create(Job job, IState state)
    {
        Created.Add(job);
        return Created.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public bool ChangeState(string jobId, IState state, string expectedState) => true;
}

internal sealed class RecordingRecurringJobManager : IRecurringJobManager
{
    public List<(string Id, Job Job, string Cron)> Registered { get; } = [];

    public void AddOrUpdate(string recurringJobId, Job job, string cronExpression, RecurringJobOptions options) =>
        Registered.Add((recurringJobId, job, cronExpression));

    public void Trigger(string recurringJobId)
    {
    }

    public void RemoveIfExists(string recurringJobId)
    {
    }
}
