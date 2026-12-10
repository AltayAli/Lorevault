using Microsoft.EntityFrameworkCore;

namespace Lorevault.Infrastructure.Persistence;

/// <summary>
/// Applies pending migrations in <see cref="IHostedLifecycleService.StartingAsync"/>:
/// after options validation (ValidateOnStart) and before the server accepts traffic.
/// A failure aborts host start; <c>RunAsync</c> then disposes the host, which flushes the Seq sink.
/// </summary>
internal sealed partial class DatabaseMigrationService(
    IServiceScopeFactory scopeFactory,
    ILogger<DatabaseMigrationService> logger) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        try
        {
            await MigrateAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Covers connection/auth failures too, not just failing migration scripts.
            LogMigrationFailed(logger, ex);
            throw;
        }
    }

    private async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<LorevaultDbContext>();

        // Note: on an empty database EF logs one handled "Failed executing DbCommand" error while
        // probing the not-yet-created history table. It is expected on first boot only.
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        LogApplyingMigrations(logger, pending.Length, pending);
        await db.Database.MigrateAsync(cancellationToken);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying {Count} database migration(s): {Migrations}")]
    private static partial void LogApplyingMigrations(ILogger logger, int count, IReadOnlyList<string> migrations);

    [LoggerMessage(Level = LogLevel.Critical, Message = "Database migration failed; the API cannot start")]
    private static partial void LogMigrationFailed(ILogger logger, Exception exception);
}
