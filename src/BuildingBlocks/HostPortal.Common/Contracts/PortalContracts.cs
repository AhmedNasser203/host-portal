namespace HostPortal.Common.Contracts;

/// <summary>How the gateway signs a user in to a system it forwards to.</summary>
public enum SystemAuthMode
{
    /// <summary>The gateway sends an OIDC access token (exchanged for the system's audience) as a bearer token.</summary>
    BearerToken = 0,

    /// <summary>The gateway sends the user's identity as HMAC signed headers. For legacy systems with their own login.</summary>
    TrustedHeaders = 1,

    /// <summary>The gateway authenticates itself with an API key and passes the user's id for auditing.</summary>
    ApiKey = 2,
}

/// <summary>One entry in the shell's menu.</summary>
public sealed record SystemManifestEntry(
    string Id,
    string Name,
    string Description,
    string Icon,
    string EntryUrl,
    SystemAuthMode AuthMode);

public sealed record ManifestUser(string Id, string Name, string? Email, IReadOnlyCollection<string> Roles);

/// <summary>What the shell receives at start-up: who is signed in and which systems they may open.</summary>
public sealed record PortalManifest(ManifestUser User, IReadOnlyList<SystemManifestEntry> Systems);

/// <summary>A notification as delivered to the shell over SignalR and to the host's internal API.</summary>
public sealed record PortalNotification
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string UserId { get; init; }
    public required string Title { get; init; }
    public required string Message { get; init; }
    public string Severity { get; init; } = NotificationSeverity.Info;
    public string? SourceSystem { get; init; }

    /// <summary>Optional link inside the portal, for example <c>/systems/system-a/orders/42</c>.</summary>
    public string? Link { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

public static class NotificationSeverity
{
    public const string Info = "info";
    public const string Success = "success";
    public const string Warning = "warning";
    public const string Error = "error";
}
