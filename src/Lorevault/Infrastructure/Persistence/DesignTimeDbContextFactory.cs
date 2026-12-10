using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Lorevault.Infrastructure.Persistence;

/// <summary>
/// Lets <c>dotnet ef</c> build the context without booting the web host (which validates
/// Keycloak/Ollama options). <c>migrations add</c> never connects; for <c>database update</c>
/// set <c>ConnectionStrings__Lorevault</c>.
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<LorevaultDbContext>
{
    private const string PlaceholderConnectionString = "Host=localhost;Port=5432;Database=lorevault;Username=design_time";

    public LorevaultDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable(
            $"ConnectionStrings__{PersistenceExtensions.ConnectionStringName}") ?? PlaceholderConnectionString;

        var options = new DbContextOptionsBuilder<LorevaultDbContext>();
        PersistenceExtensions.Configure(options, connectionString);
        return new LorevaultDbContext(options.Options);
    }
}
