using Microsoft.AspNetCore.DataProtection;

namespace Lorevault.Infrastructure.Auth;

internal static class DataProtectionKeys
{
    public const string ApplicationName = "Lorevault";
    public const string KeysPathKey = "DataProtection:KeysPath";

    /// <summary>
    /// Persists the Data Protection key ring to <c>DataProtection:KeysPath</c> (a compose volume), so
    /// auth cookies (Hangfire dashboard login) survive container restarts. Without the setting the
    /// framework default location is used (fine for <c>dotnet run</c> and tests).
    /// Keys are stored unencrypted: local-only deployment, the volume is not shared.
    /// </summary>
    public static IServiceCollection AddLorevaultDataProtection(this IServiceCollection services, IConfiguration configuration)
    {
        var builder = services.AddDataProtection().SetApplicationName(ApplicationName);

        var keysPath = configuration[KeysPathKey];
        if (!string.IsNullOrWhiteSpace(keysPath))
        {
            builder.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }

        return services;
    }
}
