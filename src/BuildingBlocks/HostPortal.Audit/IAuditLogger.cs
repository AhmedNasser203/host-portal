using System.Diagnostics;
using HostPortal.Audit.Outbox;
using HostPortal.Common.Context;
using HostPortal.Common.Security;
using HostPortal.Tracing;
using Microsoft.Extensions.Options;

namespace HostPortal.Audit;

/// <summary>Names the actor explicitly, for actions where the caller is not yet the signed in user (for example a sign-in).</summary>
public sealed record AuditActor(string Id, string? Name = null);

/// <summary>What a system calls to record an audited action. The actor, correlation id and trace id are filled in for you.</summary>
public interface IAuditLogger
{
    /// <summary>
    /// Adds the event to the outbox in the current unit of work. It is stored when your own <c>SaveChanges</c> runs,
    /// so the business change and its audit record are committed together or not at all.
    /// </summary>
    AuditEvent Record(string action, string resourceType, string? resourceId = null,
        string outcome = AuditOutcome.Success, IReadOnlyDictionary<string, string?>? data = null, AuditActor? actor = null);

    /// <summary>Adds the event to the outbox and saves it straight away. Use it when there is no business change to save.</summary>
    Task<AuditEvent> WriteAsync(string action, string resourceType, string? resourceId = null,
        string outcome = AuditOutcome.Success, IReadOnlyDictionary<string, string?>? data = null,
        AuditActor? actor = null, CancellationToken cancellationToken = default);
}

public sealed class AuditOptions
{
    public const string SectionName = "Audit";

    /// <summary>This system's id, written on every event.</summary>
    public string SourceSystem { get; set; } = string.Empty;

    /// <summary>Base address of the central audit store (the host portal). Supports Aspire service names, for example <c>https+http://host-portal</c>.</summary>
    public string CentralStoreUrl { get; set; } = string.Empty;

    public TimeSpan DispatchInterval { get; set; } = TimeSpan.FromSeconds(5);
    public int BatchSize { get; set; } = 100;
    public int MaxAttempts { get; set; } = 20;
}

internal sealed class AuditLogger(
    IAuditOutbox outbox,
    IUserContext user,
    ICorrelationIdAccessor correlation,
    IOptions<AuditOptions> options) : IAuditLogger
{
    public AuditEvent Record(string action, string resourceType, string? resourceId = null,
        string outcome = AuditOutcome.Success, IReadOnlyDictionary<string, string?>? data = null, AuditActor? actor = null)
    {
        var auditEvent = Create(action, resourceType, resourceId, outcome, data, actor);
        outbox.Add(auditEvent);
        PortalTelemetry.AuditEventsWritten.Add(1, new KeyValuePair<string, object?>("action", action));
        return auditEvent;
    }

    public async Task<AuditEvent> WriteAsync(string action, string resourceType, string? resourceId = null,
        string outcome = AuditOutcome.Success, IReadOnlyDictionary<string, string?>? data = null,
        AuditActor? actor = null, CancellationToken cancellationToken = default)
    {
        var auditEvent = Record(action, resourceType, resourceId, outcome, data, actor);
        await outbox.SaveAsync(cancellationToken);
        return auditEvent;
    }

    private AuditEvent Create(string action, string resourceType, string? resourceId, string outcome,
        IReadOnlyDictionary<string, string?>? data, AuditActor? actor) => new()
    {
        SourceSystem = options.Value.SourceSystem,
        Action = action,
        ResourceType = resourceType,
        ResourceId = resourceId,
        Outcome = outcome,
        ActorId = actor?.Id ?? user.UserId,
        ActorName = actor is null ? user.UserName : actor.Name,
        ClientId = user.ClientId,
        CorrelationId = correlation.CorrelationId,
        TraceId = Activity.Current?.TraceId.ToString(),
        Data = data ?? new Dictionary<string, string?>(),
    };
}
