using Lorevault.Infrastructure.Aws;

namespace Lorevault.Tests.Unit;

/// <summary>
/// Mutates process environment variables: both tests live in this one class so they never run in
/// parallel with each other; nothing else in the suite reads <c>AWS_*</c> variables.
/// </summary>
public sealed class EnvironmentAwsCredentialsTests : IDisposable
{
    private static readonly string[] Variables = ["AWS_ACCESS_KEY_ID", "AWS_SECRET_ACCESS_KEY", "AWS_SESSION_TOKEN"];

    private readonly Dictionary<string, string?> saved = Variables.ToDictionary(v => v, Environment.GetEnvironmentVariable);

    public void Dispose()
    {
        foreach (var (name, value) in saved)
        {
            Environment.SetEnvironmentVariable(name, value);
        }
    }

    private static void SetAll(string? accessKey, string? secretKey)
    {
        Environment.SetEnvironmentVariable("AWS_ACCESS_KEY_ID", accessKey);
        Environment.SetEnvironmentVariable("AWS_SECRET_ACCESS_KEY", secretKey);
        Environment.SetEnvironmentVariable("AWS_SESSION_TOKEN", null);
    }

    [Fact]
    public void Missing_variables_throw_a_descriptive_exception_and_are_retried_later()
    {
        SetAll(null, null);
        var credentials = new EnvironmentAwsCredentials();

        var act = () => credentials.GetCredentials();

        act.Should().Throw<MissingAwsCredentialsException>().WithMessage("*AWS_ACCESS_KEY_ID*");

        SetAll("late-access-key", "late-secret-key");

        credentials.GetCredentials().AccessKey.Should().Be("late-access-key");
    }

    [Fact]
    public void Variables_are_read_once_and_cached()
    {
        SetAll("test-access-key", "test-secret-key");
        var credentials = new EnvironmentAwsCredentials();

        var first = credentials.GetCredentials();
        SetAll(null, null);
        var second = credentials.GetCredentials();

        first.AccessKey.Should().Be("test-access-key");
        first.SecretKey.Should().Be("test-secret-key");
        second.Should().BeSameAs(first);
    }
}
