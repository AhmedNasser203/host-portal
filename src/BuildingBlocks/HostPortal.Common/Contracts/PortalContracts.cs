using System.Text.Json.Serialization;

namespace HostPortal.Common.Contracts;

/// <summary>How the gateway signs a user in to a system it forwards to. Sent to the shell by name.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SystemAuthMode>))]
public enum SystemAuthMode
{
    /// <summary>The gateway sends an OIDC access token (exchanged for the system's audience) as a bearer token.</summary>
    BearerToken = 0,

    /// <summary>The gateway sends the user's identity as HMAC signed headers. For legacy systems with their own login.</summary>
    TrustedHeaders = 1,

    /// <summary>The gateway authenticates itself with an API key and passes the user's id for auditing.</summary>
    ApiKey = 2,
}

/// <summary>How the shell shows a system's user interface. Sent to the shell by name.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SystemFrontendType>))]
public enum SystemFrontendType
{
    /// <summary>The system's own pages in an iframe on the portal's origin. Works for any system, legacy ones included.</summary>
    Iframe = 0,

    /// <summary>A Module Federation remote the shell loads at run time and mounts in its own page.</summary>
    Federated = 1,
}

/// <summary>Where the shell finds a system's user interface.</summary>
/// <param name="Type">Iframe or Federated.</param>
/// <param name="RemoteEntryUrl">Federated: the remote entry on the portal's origin, for example <c>/systems/leave-requests/remoteEntry.js</c>.</param>
/// <param name="RemoteName">Federated: the remote's federation name, for example <c>leave_requests</c>.</param>
/// <param name="ExposedModule">Federated: the exposed module that exports <c>mount</c>, for example <c>./mount</c>.</param>
public sealed record SystemFrontend(
    SystemFrontendType Type,
    string? RemoteEntryUrl = null,
    string? RemoteName = null,
    string? ExposedModule = null)
{
    public static readonly SystemFrontend Iframe = new(SystemFrontendType.Iframe);
}

/// <summary>
/// One entry in the shell's menu. <c>BasePath</c> is where the system lives on the portal's origin
/// (<c>/systems/{id}</c>); <c>Frontend</c> says whether the shell mounts a federated module or shows an iframe.
/// </summary>
public sealed record SystemManifestEntry(
    string Id,
    string Name,
    string Description,
    string Icon,
    string EntryUrl,
    SystemAuthMode AuthMode,
    string BasePath,
    SystemFrontend Frontend);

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
