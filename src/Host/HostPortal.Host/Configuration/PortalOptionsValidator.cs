using System.Text.RegularExpressions;
using HostPortal.Common.Contracts;
using HostPortal.Common.Security;
using Microsoft.Extensions.Options;

namespace HostPortal.Host.Configuration;

/// <summary>Checks the systems at start-up, so a mistake in configuration stops the host instead of breaking the shell.</summary>
public sealed partial class PortalOptionsValidator : IValidateOptions<PortalOptions>
{
    public ValidateOptionsResult Validate(string? name, PortalOptions options)
    {
        var errors = new List<string>();
        foreach (var (id, system) in options.Systems)
        {
            if (!SystemId().IsMatch(id))
                errors.Add($"Portal:Systems:{id}: the id must be lower case letters, digits and dashes, because it is a URL segment.");
            if (ReservedIds.Contains(id))
                errors.Add($"Portal:Systems:{id}: '{id}' is reserved for the shell's own pages; choose another id.");
            if (!string.IsNullOrEmpty(system.RequiredRole) && !PortalRoles.IsValidName(system.RequiredRole))
                errors.Add($"Portal:Systems:{id}:RequiredRole must be a role name: lower-case letters, digits, dots, dashes and underscores.");

            var frontend = system.Frontend;
            if (frontend.Type != SystemFrontendType.Federated)
                continue;
            if (string.IsNullOrEmpty(frontend.RemoteName) || !RemoteName().IsMatch(frontend.RemoteName))
                errors.Add($"Portal:Systems:{id}:Frontend:RemoteName must be the remote's federation name (letters, digits, underscores).");
            if (!IsRelativePath(frontend.RemoteEntry))
                errors.Add($"Portal:Systems:{id}:Frontend:RemoteEntry must be a path inside the system starting with '/', such as /remoteEntry.js. "
                    + "The shell loads it through the gateway, on the portal's own origin.");
            if (!frontend.ExposedModule.StartsWith("./", StringComparison.Ordinal))
                errors.Add($"Portal:Systems:{id}:Frontend:ExposedModule must start with './', such as ./mount.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    /// <summary>The shell's own pages (<c>#/admin</c>) share the hash route with systems (<c>#/{id}/...</c>).</summary>
    public static readonly IReadOnlySet<string> ReservedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "admin" };

    internal static bool IsRelativePath(string? path) =>
        !string.IsNullOrEmpty(path) && path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal)
        && !path.Contains('\\') && !path.Contains("..", StringComparison.Ordinal);

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,62}$")]
    private static partial Regex SystemId();

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,62}$")]
    private static partial Regex RemoteName();
}
