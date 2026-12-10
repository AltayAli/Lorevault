using Lorevault.Infrastructure.Persistence;
using Lorevault.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lorevault.Tests.Integration;

[Collection(ApiTestGroup.Name)]
public sealed class DatabaseTests(LorevaultApiFactory factory)
{
    [Fact]
    public async Task Startup_applies_all_migrations_into_the_app_schema()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();

        var pending = await db.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken);
        var historyRows = await db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM app.__ef_migrations_history")
            .SingleAsync(TestContext.Current.CancellationToken);

        pending.Should().BeEmpty();
        historyRows.Should().Be(db.Database.GetMigrations().Count());
    }

    [Fact]
    public async Task Pgvector_extension_is_usable()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();

        var distance = await db.Database
            .SqlQuery<double>($"SELECT ('[1,2,3]'::vector <-> '[1,2,5]'::vector) AS \"Value\"")
            .SingleAsync(TestContext.Current.CancellationToken);

        distance.Should().BeApproximately(2.0, 1e-9);
    }
}
