using System.ComponentModel.DataAnnotations;

namespace Lorevault.Infrastructure.Aws;

/// <summary>
/// AWS resource names (not secrets). Credentials come only from the <c>AWS_ACCESS_KEY_ID</c> /
/// <c>AWS_SECRET_ACCESS_KEY</c> environment variables, see <see cref="EnvironmentAwsCredentials"/>.
/// </summary>
internal sealed class AwsOptions
{
    public const string SectionName = "Aws";

    [Required(AllowEmptyStrings = false)]
    [RegularExpression("^[a-z]{2}(-[a-z]+)+-[0-9]+$", ErrorMessage = "Aws:Region must be an AWS region code such as eu-north-1.")]
    public string Region { get; init; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [RegularExpression("^[a-z0-9][a-z0-9.-]{1,61}[a-z0-9]$", ErrorMessage = "Aws:BucketName must be a valid S3 bucket name.")]
    public string BucketName { get; init; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [RegularExpression("^[A-Za-z0-9_.-]{3,255}$", ErrorMessage = "Aws:EventsTableName must be a valid DynamoDB table name.")]
    public string EventsTableName { get; init; } = string.Empty;
}
