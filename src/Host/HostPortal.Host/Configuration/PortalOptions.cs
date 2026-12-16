using HostPortal.Common.Contracts;

namespace HostPortal.Host.Configuration;

/// <summary>The systems the portal hosts. Adding a system to the portal is a configuration change here.</summary>
public sealed class PortalOptions
{
    public const string SectionName = "Portal";

    /// <summary>Keyed by system id, which is also the URL segment: <c>/systems/{id}/</c>.</summary>
    public Dictionary<string, PortalSystemOptions> Systems { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class PortalSystemOptions
{
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;

    /// <summary>A short icon name the shell understands (for example <c>chart</c>, <c>archive</c>, <c>key</c>).</summary>
    public string Icon { get; set; } = "app";

    /// <summary>The system's own base address, as the gateway reaches it.</summary>
    public string Destination { get; set; } = string.Empty;

    /// <summary>Users need this role to see the system in the menu and to reach it through the gateway.</summary>
    public string? RequiredRole { get; set; }

    public SystemAuthMode AuthMode { get; set; } = SystemAuthMode.BearerToken;

    /// <summary>Where the shell opens the system, relative to <c>/systems/{id}</c>.</summary>
    public string EntryPath { get; set; } = "/";

    /// <summary>
    /// Requires the <c>X-CSRF</c> header on POST/PUT/PATCH/DELETE through the gateway. Turn it off only for systems
    /// that post plain HTML forms and protect them with their own anti-forgery tokens.
    /// </summary>
    public bool RequireCsrfHeader { get; set; } = true;

    /// <summary>BearerToken mode: the audience and scope the gateway asks for when it exchanges the user's token.</summary>
    public string? Audience { get; set; }
    public string? Scope { get; set; }

    /// <summary>TrustedHeaders mode: the HMAC secret shared with the system.</summary>
    public string? SharedSecret { get; set; }

    /// <summary>ApiKey mode: the key the gateway presents.</summary>
    public string? ApiKey { get; set; }

    /// <summary>How the shell shows the system. An iframe unless the system ships a federated module.</summary>
    public PortalFrontendOptions Frontend { get; set; } = new();
}

public sealed class PortalFrontendOptions
{
    public SystemFrontendType Type { get; set; } = SystemFrontendType.Iframe;

    /// <summary>Federated: the remote entry's path inside the system, for example <c>/remoteEntry.js</c>.</summary>
    public string? RemoteEntry { get; set; }

    /// <summary>Federated: the remote's federation name, as set in its build (letters, digits and underscores).</summary>
    public string? RemoteName { get; set; }

    /// <summary>Federated: the exposed module that exports <c>mount</c>.</summary>
    public string ExposedModule { get; set; } = "./mount";
}
