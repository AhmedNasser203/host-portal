namespace HostPortal.Audit;

/// <summary>
/// One audit record, in the same shape for every system. It answers who did what, to which resource, from which
/// system, with what outcome, and links to the logs and trace of the same request.
/// </summary>
public sealed record AuditEvent
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>The system that wrote the event, for example <c>system-a</c>.</summary>
    public required string SourceSystem { get; init; }

    /// <summary>A verb in <c>resource.action</c> form, for example <c>order.approved</c>.</summary>
    public required string Action { get; init; }

    public required string ResourceType { get; init; }
    public string? ResourceId { get; init; }
    public string Outcome { get; init; } = AuditOutcome.Success;

    /// <summary>The user's subject id, or null for work done by a service on its own.</summary>
    public string? ActorId { get; init; }
    public string? ActorName { get; init; }

    /// <summary>The application that made the call (an OIDC client id or API key client).</summary>
    public string? ClientId { get; init; }

    public string? CorrelationId { get; init; }
    public string? TraceId { get; init; }

    /// <summary>Extra facts about the action. Never put secrets or personal data the auditors do not need here.</summary>
    public IReadOnlyDictionary<string, string?> Data { get; init; } = new Dictionary<string, string?>();
}

public static class AuditOutcome
{
    public const string Success = "success";
    public const string Failure = "failure";
    public const string Denied = "denied";
}
