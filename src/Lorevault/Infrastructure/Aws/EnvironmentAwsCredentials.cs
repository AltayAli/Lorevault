using Amazon.Runtime;

namespace Lorevault.Infrastructure.Aws;

/// <summary>
/// Reads credentials from the <c>AWS_*</c> environment variables only, never from profiles or
/// instance metadata. Unlike <see cref="EnvironmentVariablesAWSCredentials"/> it does not throw at
/// construction, so a missing key surfaces as a failed AWS call (and an unhealthy ready check)
/// instead of a DI resolution failure. A successful read is cached; a failure is retried next call.
/// </summary>
internal sealed class EnvironmentAwsCredentials : AWSCredentials
{
    private ImmutableCredentials? cached;

    public override ImmutableCredentials GetCredentials()
    {
        var snapshot = Volatile.Read(ref cached);
        if (snapshot is not null)
        {
            return snapshot;
        }

        try
        {
            snapshot = new EnvironmentVariablesAWSCredentials().GetCredentials();
        }
        catch (InvalidOperationException ex)
        {
            throw new MissingAwsCredentialsException(ex);
        }

        Volatile.Write(ref cached, snapshot);
        return snapshot;
    }
}

internal sealed class MissingAwsCredentialsException(Exception innerException)
    : InvalidOperationException("AWS credentials are not configured (AWS_ACCESS_KEY_ID / AWS_SECRET_ACCESS_KEY).", innerException);
