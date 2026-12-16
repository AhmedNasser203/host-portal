using System.Text.Json;
using HostPortal.Tracing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HostPortal.Audit.Outbox;

/// <summary>
/// Reads undelivered outbox rows in batches and sends them to the central store. A failed batch is retried with
/// growing delays; the central store ignores events it already has, so a retry never creates duplicates.
/// </summary>
public sealed partial class AuditOutboxDispatcher<TContext>(
    IServiceScopeFactory scopeFactory,
    IOptions<AuditOptions> options,
    TimeProvider timeProvider,
    ILogger<AuditOutboxDispatcher<TContext>> logger) : BackgroundService
    where TContext : DbContext
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.DispatchInterval, timeProvider);
        do
        {
            try
            {
                while (await DispatchBatchAsync(stoppingToken) == options.Value.BatchSize)
                {
                    // A full batch means more may be waiting; keep going without waiting for the timer.
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogDispatchLoopFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>Sends one batch. Returns how many rows it picked up.</summary>
    public async Task<int> DispatchBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<TContext>();
        var sink = scope.ServiceProvider.GetRequiredService<IAuditSink>();
        var settings = options.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;

        var batch = await context.Set<AuditOutboxMessage>()
            .Where(m => m.DispatchedAtUtc == null && m.NextAttemptAtUtc <= now && m.Attempts < settings.MaxAttempts)
            .OrderBy(m => m.CreatedAtUtc)
            .Take(settings.BatchSize)
            .ToListAsync(cancellationToken);

        if (batch.Count == 0)
            return 0;

        using var activity = PortalTelemetry.StartActivity("audit.dispatch");
        activity?.SetTag("portal.audit.batch_size", batch.Count);

        var events = batch
            .Select(m => JsonSerializer.Deserialize<AuditEvent>(m.Payload, AuditOutboxModel.Json)!)
            .ToList();

        try
        {
            await sink.SendAsync(events, cancellationToken);
            foreach (var message in batch)
            {
                message.DispatchedAtUtc = now;
                message.Attempts++;
                message.LastError = null;
            }
            PortalTelemetry.AuditEventsDispatched.Add(batch.Count);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            foreach (var message in batch)
            {
                message.Attempts++;
                message.LastError = ex.Message.Length > 2000 ? ex.Message[..2000] : ex.Message;
                message.NextAttemptAtUtc = now + Backoff(message.Attempts);
            }
            activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, ex.Message);
            LogDispatchFailed(logger, ex, batch.Count);
        }

        await context.SaveChangesAsync(cancellationToken);
        return batch.Count;
    }

    /// <summary>5s, 10s, 20s ... capped at 10 minutes.</summary>
    internal static TimeSpan Backoff(int attempts) =>
        TimeSpan.FromSeconds(Math.Min(600, 5 * Math.Pow(2, Math.Max(0, attempts - 1))));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not deliver {Count} audit events; they will be retried")]
    private static partial void LogDispatchFailed(ILogger logger, Exception exception, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "The audit outbox dispatcher failed")]
    private static partial void LogDispatchLoopFailed(ILogger logger, Exception exception);
}
