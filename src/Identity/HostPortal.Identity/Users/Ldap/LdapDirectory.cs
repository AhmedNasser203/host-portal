using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using Microsoft.Extensions.Options;
using Novell.Directory.Ldap;

namespace HostPortal.Identity.Users.Ldap;

/// <summary>A directory user whose password was just checked.</summary>
public sealed record LdapPerson(string Dn, string Id, string UserName, string? DisplayName, string? Email, IReadOnlyList<string> Groups);

public sealed record LdapAuthentication(LdapPerson? Person, bool Unavailable = false)
{
    public static LdapAuthentication NoMatch { get; } = new((LdapPerson?)null);
}

/// <summary>Checks a user name and password against the directory and reads the user's groups.</summary>
public interface ILdapDirectory
{
    Task<LdapAuthentication> AuthenticateAsync(string userName, string password, CancellationToken cancellationToken);
}

/// <summary>
/// The usual two-step LDAP sign-in: the service account finds exactly one user, then a second connection binds as that
/// user with the password they typed. Only TLS connections are used outside Development.
/// </summary>
public sealed class LdapDirectory(IOptions<LdapOptions> options, ILogger<LdapDirectory> logger) : ILdapDirectory
{
    private const int InvalidCredentials = 49;

    public async Task<LdapAuthentication> AuthenticateAsync(string userName, string password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(password))
            return LdapAuthentication.NoMatch; // an empty password is an anonymous bind, which proves nothing

        var settings = options.Value;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        try
        {
            using var service = await ConnectAsync(settings, timeout.Token);
            if (!string.IsNullOrEmpty(settings.BindDn))
                await service.BindAsync(settings.BindDn, settings.BindPassword, timeout.Token);

            var entries = await SearchAsync(service, settings.BaseDn, string.Format(settings.UserFilter, LdapFilter.Escape(userName)),
                [settings.IdAttribute, settings.UserNameAttribute, settings.DisplayNameAttribute, settings.EmailAttribute, settings.GroupsAttribute],
                maxResults: 2, timeout.Token);
            if (entries.Count != 1)
                return LdapAuthentication.NoMatch; // unknown, or the filter is not specific enough to trust

            var entry = entries[0];
            using (var user = await ConnectAsync(settings, timeout.Token))
            {
                try
                {
                    await user.BindAsync(entry.Dn, password, timeout.Token);
                }
                catch (LdapException e) when (e.ResultCode == InvalidCredentials)
                {
                    return LdapAuthentication.NoMatch;
                }
            }

            IReadOnlyList<string> groups = string.IsNullOrEmpty(settings.GroupSearchBase)
                ? Values(entry, settings.GroupsAttribute)
                : [.. (await SearchAsync(service, settings.GroupSearchBase, string.Format(settings.GroupFilter, LdapFilter.Escape(entry.Dn)),
                    ["cn"], maxResults: 1000, timeout.Token)).Select(g => g.Dn)];

            var id = Id(entry, settings.IdAttribute);
            if (string.IsNullOrEmpty(id))
            {
                logger.LogWarning("Directory user {Dn} has no {Attribute}; check Ldap:IdAttribute", entry.Dn, settings.IdAttribute);
                return LdapAuthentication.NoMatch;
            }

            return new(new LdapPerson(entry.Dn, id,
                Value(entry, settings.UserNameAttribute) ?? userName,
                Value(entry, settings.DisplayNameAttribute),
                Value(entry, settings.EmailAttribute),
                groups));
        }
        catch (Exception e) when (e is LdapException or SocketException or IOException or AuthenticationException
            || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(e, "The company directory at {Host}:{Port} could not be asked", settings.Host, settings.Port);
            return new(null, Unavailable: true);
        }
    }

    private static async Task<LdapConnection> ConnectAsync(LdapOptions settings, CancellationToken cancellationToken)
    {
        var connectionOptions = new LdapConnectionOptions()
            .ConfigureRemoteCertificateValidationCallback((_, _, _, errors) => errors == SslPolicyErrors.None);
        if (settings.Security == LdapSecurity.Ldaps)
            connectionOptions.UseSsl();

        var connection = new LdapConnection(connectionOptions) { ConnectionTimeout = settings.TimeoutSeconds * 1000 };
        try
        {
            await connection.ConnectAsync(settings.Host, settings.Port, cancellationToken);
            if (settings.Security == LdapSecurity.StartTls)
                await connection.StartTlsAsync(cancellationToken);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static async Task<List<LdapEntry>> SearchAsync(LdapConnection connection, string baseDn, string filter, string[] attributes,
        int maxResults, CancellationToken cancellationToken)
    {
        var constraints = new LdapSearchConstraints { MaxResults = maxResults, ReferralFollowing = false };
        var results = await connection.SearchAsync(baseDn, LdapConnection.ScopeSub, filter, attributes, false, constraints, cancellationToken);
        var entries = new List<LdapEntry>();
        try
        {
            while (await results.HasMoreAsync(cancellationToken))
            {
                try
                {
                    entries.Add(await results.NextAsync(cancellationToken));
                }
                catch (LdapReferralException)
                {
                    // Referrals point to other directories; only this one is asked.
                }
            }
        }
        catch (LdapException e) when (e.ResultCode == LdapException.SizeLimitExceeded)
        {
            // More than maxResults: keep what came back. A user search asks for two, so it then sees "not exactly one".
        }
        return entries;
    }

    private static string? Value(LdapEntry entry, string attribute) =>
        entry.TryGet(attribute, out var value) && value is not null && !string.IsNullOrWhiteSpace(value.StringValue) ? value.StringValue : null;

    private static IReadOnlyList<string> Values(LdapEntry entry, string attribute) =>
        entry.TryGet(attribute, out var value) && value is not null ? value.StringValueArray : [];

    /// <summary>AD's objectGUID is 16 bytes; anything else (entryUUID, uid) is read as text.</summary>
    private static string? Id(LdapEntry entry, string attribute)
    {
        if (!entry.TryGet(attribute, out var value) || value is null)
            return null;
        var bytes = value.ByteValue;
        return attribute.Equals("objectGUID", StringComparison.OrdinalIgnoreCase) && bytes is { Length: 16 }
            ? new Guid(bytes).ToString()
            : value.StringValue;
    }
}

/// <summary>Escapes a value for an LDAP search filter (RFC 4515), so <c>*</c> or <c>)</c> in a user name cannot change the search.</summary>
public static class LdapFilter
{
    public static string Escape(string value)
    {
        var escaped = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            _ = c switch
            {
                '\\' => escaped.Append(@"\5c"),
                '*' => escaped.Append(@"\2a"),
                '(' => escaped.Append(@"\28"),
                ')' => escaped.Append(@"\29"),
                '\0' => escaped.Append(@"\00"),
                _ => escaped.Append(c),
            };
        }
        return escaped.ToString();
    }
}
