using Amazon.DynamoDBv2;
using Amazon.DynamoDBv2.Model;
using Lorevault.Infrastructure.Aws;
using Microsoft.Extensions.Options;

namespace Lorevault.Features.Ingestion.Events;

/// <summary>Reads S3 events from the DynamoDB table with a key-condition Query (no Scan), following pagination.</summary>
internal sealed class DynamoDbS3EventSource(
    IAmazonDynamoDB dynamoDb,
    IOptions<AwsOptions> awsOptions,
    ILogger<DynamoDbS3EventSource> logger) : IS3EventSource
{
    internal const int PageSize = 100;

    public async Task<IReadOnlyList<S3ObjectEvent>> ReadAfterAsync(string? exclusiveStartSortKey, CancellationToken cancellationToken)
    {
        var aws = awsOptions.Value;
        var request = new QueryRequest
        {
            TableName = aws.EventsTableName,
            KeyConditionExpression = exclusiveStartSortKey is null ? "#b = :b" : "#b = :b AND #sk > :start",
            ExpressionAttributeNames = exclusiveStartSortKey is null
                ? new() { ["#b"] = S3EventItem.Bucket }
                : new() { ["#b"] = S3EventItem.Bucket, ["#sk"] = S3EventItem.SortKey },
            ExpressionAttributeValues = exclusiveStartSortKey is null
                ? new() { [":b"] = new AttributeValue { S = aws.BucketName } }
                : new() { [":b"] = new AttributeValue { S = aws.BucketName }, [":start"] = new AttributeValue { S = exclusiveStartSortKey } },
            ScanIndexForward = true,
            // Small pages: the table is provisioned at 1 RCU, so a first run over 14 days of events stays within burst.
            Limit = PageSize,
        };

        var events = new List<S3ObjectEvent>();
        do
        {
            var response = await dynamoDb.QueryAsync(request, cancellationToken);
            foreach (var item in response.Items ?? [])
            {
                var parsed = S3EventItem.Parse(item, out var error);
                if (parsed is null)
                {
                    IngestionLog.InvalidEventItem(logger, item.GetValueOrDefault(S3EventItem.SortKey)?.S, error);
                    continue;
                }

                events.Add(parsed);
            }

            request.ExclusiveStartKey = response.LastEvaluatedKey is { Count: > 0 } next ? next : null;
        }
        while (request.ExclusiveStartKey is not null);

        return events;
    }
}
