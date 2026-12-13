using Lorevault.Infrastructure.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lorevault.Tests.Unit;

public sealed class DataProtectionKeysTests : IDisposable
{
    private readonly DirectoryInfo keysDirectory = Directory.CreateTempSubdirectory("lorevault-dp-");

    public void Dispose() => keysDirectory.Delete(recursive: true);

    private static ServiceProvider Build(string? keysPath)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["DataProtection:KeysPath"] = keysPath })
            .Build();

        return new ServiceCollection()
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddLorevaultDataProtection(configuration)
            .BuildServiceProvider();
    }

    [Fact]
    public void Keys_are_written_to_the_configured_directory()
    {
        using var provider = Build(keysDirectory.FullName);

        _ = provider.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Protect("payload");

        keysDirectory.GetFiles("key-*.xml").Should().NotBeEmpty();
    }

    [Fact]
    public void Payload_survives_a_restart_with_the_same_key_directory()
    {
        string protectedPayload;
        using (var first = Build(keysDirectory.FullName))
        {
            protectedPayload = first.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Protect("payload");
        }

        using var second = Build(keysDirectory.FullName);

        second.GetRequiredService<IDataProtectionProvider>().CreateProtector("test").Unprotect(protectedPayload)
            .Should().Be("payload");
    }

    [Fact]
    public void Without_a_keys_path_the_framework_default_is_kept()
    {
        using var provider = Build(keysPath: null);

        provider.GetRequiredService<IDataProtectionProvider>().Should().NotBeNull();
        keysDirectory.GetFiles().Should().BeEmpty();
    }
}
