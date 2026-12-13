using Lorevault.Features.Ingestion.Chunking;
using Lorevault.Features.Ingestion.Parsing;
using Lorevault.Features.Ingestion.Storage;
using Lorevault.Infrastructure.Persistence.Model;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Pgvector;

namespace Lorevault.Features.Ingestion.Jobs;

/// <summary>download → validate (extension, size, content type) → parse → chunk → embed. Writes nothing.</summary>
internal sealed class DocumentProcessor(
    IObjectStore store,
    IEmbeddingGenerator<string, Embedding<float>> embedder,
    IOptions<IngestionOptions> ingestionOptions,
    IOptions<UploadOptions> uploadOptions,
    ILogger<DocumentProcessor> logger)
{
    /// <returns>The outcome to store, or null when the object changed or vanished since the event (a newer event covers it).</returns>
    public async Task<IngestionOutcome?> ProcessAsync(ObjectChange change, CancellationToken cancellationToken)
    {
        var maxBytes = uploadOptions.Value.MaxBytes;
        var format = DocumentFormats.FindByKey(change.Key);
        if (format is null)
        {
            return IngestionOutcome.Skipped("File extension is not allowed.", change.ETag, null, change.Size ?? 0);
        }

        if (change.Size > maxBytes)
        {
            return IngestionOutcome.Skipped(TooLarge(change.Size.Value, maxBytes), change.ETag, null, change.Size.Value);
        }

        var download = await store.DownloadAsync(change.Key, change.ETag, maxBytes, cancellationToken);
        switch (download.Status)
        {
            case DownloadStatus.NotFound or DownloadStatus.Changed:
                IngestionLog.ObjectChangedSinceEvent(logger, change.Key, download.Status);
                return null;
            case DownloadStatus.TooLarge:
                return IngestionOutcome.Skipped(TooLarge(download.Size, maxBytes), download.ETag, download.ContentType, download.Size);
        }

        if (!format.Accepts(download.ContentType))
        {
            return IngestionOutcome.Skipped(
                $"Content type '{download.ContentType}' is not allowed for {format.Extension}.", download.ETag, download.ContentType, download.Size);
        }

        return await ParseAndEmbedAsync(format, download, cancellationToken);
    }

    private async Task<IngestionOutcome> ParseAndEmbedAsync(DocumentFormat format, ObjectDownload download, CancellationToken cancellationToken)
    {
        var options = ingestionOptions.Value;
        string text;
        try
        {
            text = download.Size == 0
                ? string.Empty
                : TextExtractor.Extract(format.Kind, download.Content!, options.ParseLimits, cancellationToken);
        }
        catch (DocumentLimitExceededException ex)
        {
            return IngestionOutcome.Skipped(ex.Message, download.ETag, download.ContentType, download.Size);
        }
        catch (DocumentParseException ex)
        {
            return new IngestionOutcome(DocumentStatus.Failed, download.ETag, download.ContentType, download.Size, ex.Message);
        }

        var chunks = new TextChunker(options.ChunkMaxTokens, options.ChunkOverlapTokens).Chunk(text);
        if (chunks.Count == 0)
        {
            return new IngestionOutcome(DocumentStatus.Empty, download.ETag, download.ContentType, download.Size);
        }

        var embedded = await EmbedAsync(chunks, options.EmbeddingBatchSize, cancellationToken);
        return new IngestionOutcome(DocumentStatus.Indexed, download.ETag, download.ContentType, download.Size, Chunks: embedded);
    }

    private async Task<IReadOnlyList<EmbeddedChunk>> EmbedAsync(IReadOnlyList<TextChunk> chunks, int batchSize, CancellationToken cancellationToken)
    {
        var result = new List<EmbeddedChunk>(chunks.Count);
        foreach (var batch in chunks.Chunk(batchSize))
        {
            var embeddings = await embedder.GenerateAsync(batch.Select(c => c.Text), cancellationToken: cancellationToken);
            if (embeddings.Count != batch.Length)
            {
                throw new InvalidOperationException($"Embedding model returned {embeddings.Count} vectors for {batch.Length} inputs.");
            }

            for (var i = 0; i < batch.Length; i++)
            {
                var vector = embeddings[i].Vector;
                if (vector.Length != DocumentChunk.EmbeddingDimensions)
                {
                    throw new InvalidOperationException(
                        $"Embedding model returned {vector.Length} dimensions; document_chunks.embedding is vector({DocumentChunk.EmbeddingDimensions}).");
                }

                result.Add(new EmbeddedChunk(batch[i], new Vector(vector)));
            }
        }

        return result;
    }

    private static string TooLarge(long size, long maxBytes) => $"Object is {size} bytes; the limit is {maxBytes} bytes.";
}
