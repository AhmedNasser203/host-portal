using HostPortal.Common.Contracts;
using HostPortal.Common.Security;
using HostPortal.Exceptions;
using HostPortal.Host.Configuration;
using HostPortal.Host.Systems;
using Microsoft.AspNetCore.Authorization;
using HostPortal.Security.TrustedHeaders;
using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Transforms;
using Yarp.ReverseProxy.Transforms.Builder;

namespace HostPortal.Host.Gateway;

/// <summary>
/// The gateway: every system is reached at <c>/systems/{id}/...</c> on the portal's own origin. Routes are built
/// from <see cref="PortalOptions"/>. Each route requires the system's role (as an admin may have changed it, see
/// <see cref="SystemRegistry"/>), and a transform signs the user in to the system the way that system understands.
/// </summary>
public static class GatewaySetup
{
    public const string MetadataSystemId = "portal.systemId";
    public const string PolicyPrefix = "system:";

    public static IHostApplicationBuilder AddPortalGateway(this IHostApplicationBuilder builder)
    {
        var portal = builder.Configuration.GetSection(PortalOptions.SectionName).Get<PortalOptions>() ?? new PortalOptions();

        var routes = new List<RouteConfig>();
        var clusters = new List<ClusterConfig>();
        var authorization = builder.Services.AddAuthorizationBuilder();

        foreach (var (id, system) in portal.Systems)
        {
            // The role and whether the system is switched on are read on each request, so admins can change them.
            var policy = PolicyPrefix + id;
            authorization.AddPolicy(policy, p => p.RequireAuthenticatedUser().AddRequirements(new SystemAccessRequirement(id)));

            routes.Add(new RouteConfig
            {
                RouteId = id,
                ClusterId = id,
                AuthorizationPolicy = policy,
                Match = new RouteMatch { Path = $"/systems/{id}/{{**catch-all}}" },
                Metadata = new Dictionary<string, string> { [MetadataSystemId] = id },
                Transforms =
                [
                    new Dictionary<string, string> { ["PathRemovePrefix"] = $"/systems/{id}" },
                    // Standard X-Forwarded-For/Proto/Host, but not YARP's own X-Forwarded-Prefix (the portal's empty
                    // path base), which would overwrite the one below.
                    new Dictionary<string, string> { ["X-Forwarded"] = "Set", ["Prefix"] = "Off" },
                    // Tells the system where it lives so it can build its own links (see UsePortalForwardedHeaders).
                    new Dictionary<string, string> { ["RequestHeader"] = "X-Forwarded-Prefix", ["Set"] = $"/systems/{id}" },
                ],
            });

            clusters.Add(new ClusterConfig
            {
                ClusterId = id,
                Destinations = new Dictionary<string, DestinationConfig> { ["primary"] = new() { Address = system.Destination } },
            });
        }

        builder.Services.AddSingleton<SystemRegistry>();
        builder.Services.AddSingleton<IAuthorizationHandler, SystemAccessHandler>();
        builder.Services.AddSingleton<SystemTokenService>();
        builder.Services.AddReverseProxy()
            .LoadFromMemory(routes, clusters)
            .AddTransforms<PortalIdentityTransformProvider>();

        return builder;
    }

    /// <summary>Rejects state changing calls without the <c>X-CSRF</c> header for systems that require it.</summary>
    public static IReverseProxyApplicationBuilder UsePortalCsrfCheck(this IReverseProxyApplicationBuilder proxy)
    {
        proxy.Use(async (context, next) =>
        {
            var systemId = context.GetReverseProxyFeature().Route.Config.Metadata?[MetadataSystemId];
            var options = context.RequestServices.GetRequiredService<IOptionsMonitor<PortalOptions>>().CurrentValue;
            var unsafeMethod = !(HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method)
                || HttpMethods.IsOptions(context.Request.Method));

            if (unsafeMethod && systemId is not null && options.Systems.TryGetValue(systemId, out var system)
                && system.RequireCsrfHeader && !context.Request.Headers.ContainsKey(PortalHeaders.Csrf))
            {
                throw new PortalException(ErrorCodes.Forbidden, "The request is missing the X-CSRF header.", System.Net.HttpStatusCode.Forbidden);
            }

            await next();
        });
        return proxy;
    }
}

/// <summary>Adds the sign-in for each system and removes anything a browser could use to impersonate someone.</summary>
public sealed class PortalIdentityTransformProvider(IOptionsMonitor<PortalOptions> portalOptions, TimeProvider timeProvider) : ITransformProvider
{
    private const string PortalCookiePrefix = "hp.portal";

    public void ValidateRoute(TransformRouteValidationContext context) { }

    public void ValidateCluster(TransformClusterValidationContext context) { }

    public void Apply(TransformBuilderContext context)
    {
        var systemId = context.Route.Metadata?.GetValueOrDefault(GatewaySetup.MetadataSystemId);
        if (systemId is null)
            return;

        context.AddRequestTransform(async transform =>
        {
            var headers = transform.ProxyRequest.Headers;
            var httpContext = transform.HttpContext;

            // 1. Never trust identity sent by the browser.
            foreach (var header in headers.Select(h => h.Key).Where(IsIdentityHeader).ToList())
                headers.Remove(header);
            headers.Authorization = null;
            StripPortalCookies(transform);

            if (!portalOptions.CurrentValue.Systems.TryGetValue(systemId, out var system))
                return;

            headers.TryAddWithoutValidation(PortalHeaders.SystemId, systemId);
            var user = httpContext.User;
            var userId = user.FindFirst(PortalClaimTypes.Subject)!.Value;
            var name = user.FindFirst(PortalClaimTypes.Name)?.Value ?? userId;
            var email = user.FindFirst(PortalClaimTypes.Email)?.Value;
            var roles = user.FindAll(PortalClaimTypes.Role).Select(c => c.Value).Distinct().ToArray();

            // 2. Sign the user in the way the system understands.
            switch (system.AuthMode)
            {
                case SystemAuthMode.BearerToken:
                    var tokens = httpContext.RequestServices.GetRequiredService<SystemTokenService>();
                    var token = await tokens.GetTokenAsync(httpContext, systemId, system.Audience ?? systemId, system.Scope);
                    headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                    break;

                case SystemAuthMode.TrustedHeaders:
                    var identity = new GatewayIdentity(systemId, userId, name, email, roles);
                    var now = timeProvider.GetUtcNow();
                    headers.TryAddWithoutValidation(PortalHeaders.UserId, userId);
                    headers.TryAddWithoutValidation(PortalHeaders.UserName, TrustedHeadersAuthenticationHandler.Encode(name));
                    if (email is not null)
                        headers.TryAddWithoutValidation(PortalHeaders.UserEmail, TrustedHeadersAuthenticationHandler.Encode(email));
                    headers.TryAddWithoutValidation(PortalHeaders.UserRoles, string.Join(',', roles));
                    headers.TryAddWithoutValidation(PortalHeaders.Timestamp, now.ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
                    headers.TryAddWithoutValidation(PortalHeaders.Signature, TrustedHeaderSigner.Sign(identity, now, system.SharedSecret!));
                    break;

                case SystemAuthMode.ApiKey:
                    headers.TryAddWithoutValidation(PortalHeaders.ApiKey, system.ApiKey);
                    headers.TryAddWithoutValidation(PortalHeaders.UserId, userId);
                    headers.TryAddWithoutValidation(PortalHeaders.UserName, TrustedHeadersAuthenticationHandler.Encode(name));
                    if (email is not null)
                        headers.TryAddWithoutValidation(PortalHeaders.UserEmail, TrustedHeadersAuthenticationHandler.Encode(email));
                    headers.TryAddWithoutValidation(PortalHeaders.UserRoles, string.Join(',', roles));
                    break;
            }
        });
    }

    internal static bool IsIdentityHeader(string name) =>
        name.StartsWith(PortalHeaders.IdentityPrefix, StringComparison.OrdinalIgnoreCase)
        || name.Equals(PortalHeaders.ApiKey, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The portal's own cookies (session and sign-in state) are for the portal only; systems never see them.
    /// The raw header is filtered so the other cookies reach the system byte for byte.
    /// </summary>
    private static void StripPortalCookies(RequestTransformContext transform)
    {
        var raw = transform.HttpContext.Request.Headers.Cookie.ToString();
        transform.ProxyRequest.Headers.Remove("Cookie");
        var kept = FilterCookieHeader(raw);
        if (kept.Length > 0)
            transform.ProxyRequest.Headers.TryAddWithoutValidation("Cookie", kept);
    }

    internal static string FilterCookieHeader(string rawCookieHeader) => string.Join("; ", rawCookieHeader
        .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(cookie => !PortalCookiePrefixes.Any(prefix => cookie.StartsWith(prefix, StringComparison.Ordinal))));

    private static readonly string[] PortalCookiePrefixes =
        [PortalCookiePrefix, ".AspNetCore.Correlation.", ".AspNetCore.OpenIdConnect.Nonce."];
}
