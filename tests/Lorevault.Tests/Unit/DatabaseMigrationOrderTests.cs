using System.ComponentModel.DataAnnotations;
using Lorevault.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Lorevault.Tests.Unit;

public sealed class DatabaseMigrationOrderTests
{
    /// <summary>
    /// Pins the host behaviour the migration service relies on: ValidateOnStart runs before
    /// IHostedLifecycleService.StartingAsync, so invalid config never reaches the database.
    /// </summary>
    [Fact]
    public async Task Options_validation_runs_before_lifecycle_StartingAsync()
    {
        var probe = new StartingProbe();
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddOptions<RequiredOptions>().ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton<IHostedService>(probe);
        using var host = builder.Build();

        var act = () => host.StartAsync(TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<OptionsValidationException>();
        probe.StartingCalled.Should().BeFalse();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void Migration_service_is_registered_unless_disabled(string? migrateOnStartup, bool expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Lorevault"] = "Host=localhost;Database=x;Username=x",
            [PersistenceExtensions.MigrateOnStartupKey] = migrateOnStartup,
        }).Build();

        var services = new ServiceCollection().AddLorevaultPersistence(configuration);

        services.Any(d => d.ImplementationType == typeof(DatabaseMigrationService)).Should().Be(expected);
    }

    private sealed class RequiredOptions
    {
        [Required]
        public string? Value { get; init; }
    }

    private sealed class StartingProbe : IHostedLifecycleService
    {
        public bool StartingCalled { get; private set; }

        public Task StartingAsync(CancellationToken cancellationToken)
        {
            StartingCalled = true;
            return Task.CompletedTask;
        }

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
