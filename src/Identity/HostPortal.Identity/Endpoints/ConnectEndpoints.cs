using System.Security.Claims;
using HostPortal.Common.Security;
using HostPortal.Identity.Users;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.IdentityModel.Tokens;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace HostPortal.Identity.Endpoints;

/// <summary>
/// The OIDC endpoints. OpenIddict validates every request before these handlers run (client, redirect URI, PKCE,
/// scopes, permissions); the handlers only decide who the user is and what goes into the tokens.
/// </summary>
public static class ConnectEndpoints
{
    /// <summary>The identity server's own sign-in session (the SSO session shared by every client).</summary>
    public const string SessionScheme = "PortalIdentitySession";

    private const string ServerScheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    /// <summary>Lifetime of a token the gateway gets by exchange. Short, because the gateway can always get another.</summary>
    public static readonly TimeSpan ExchangedTokenLifetime = TimeSpan.FromMinutes(5);

    public static IEndpointRouteBuilder MapConnectEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapMethods("/connect/authorize", [HttpMethods.Get, HttpMethods.Post], (Delegate)AuthorizeAsync);
        endpoints.MapPost("/connect/token", (Delegate)TokenAsync);
        endpoints.MapMethods("/connect/userinfo", [HttpMethods.Get, HttpMethods.Post], (Delegate)UserInfoAsync);
        endpoints.MapMethods("/connect/endsession", [HttpMethods.Get, HttpMethods.Post], (Delegate)EndSessionAsync);
        return endpoints;
    }

    private static async Task<IResult> AuthorizeAsync(
        HttpContext context,
        IPortalUserStore users,
        IOpenIddictScopeManager scopes,
        TimeProvider timeProvider)
    {
        var request = context.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        var session = await context.AuthenticateAsync(SessionScheme);
        var tooOld = request.MaxAge is not null && session.Properties?.IssuedUtc is { } issued
            && timeProvider.GetUtcNow() - issued > TimeSpan.FromSeconds(request.MaxAge.Value);

        if (!session.Succeeded || request.HasPromptValue(PromptValues.Login) || tooOld)
        {
            if (request.HasPromptValue(PromptValues.None))
                return Forbid(Errors.LoginRequired, "The user is not signed in.");

            // Send the user to the login page and come back here afterwards, without prompt=login to avoid a loop.
            var parameters = (context.Request.HasFormContentType ? context.Request.Form.AsEnumerable() : context.Request.Query)
                .Where(p => p.Key != Parameters.Prompt)
                .ToDictionary(p => p.Key, p => p.Value);
            var returnUrl = context.Request.PathBase + context.Request.Path + QueryString.Create(parameters);
            return Results.Challenge(new AuthenticationProperties { RedirectUri = returnUrl }, [SessionScheme]);
        }

        var user = await users.FindByIdAsync(session.Principal!.FindFirstValue(Claims.Subject)!, context.RequestAborted);
        if (user is null)
        {
            await context.SignOutAsync(SessionScheme);
            return Results.Challenge(new AuthenticationProperties { RedirectUri = context.Request.GetEncodedPathAndQuery() }, [SessionScheme]);
        }

        var identity = ClaimsFactory.CreateUserIdentity(user, TokenValidationParameters.DefaultAuthenticationType);
        identity.SetScopes(request.GetScopes());
        identity.SetResources(await ClaimsFactory.ResourcesForAsync(scopes, identity.GetScopes(), context.RequestAborted));
        ClaimsFactory.SetDestinations(identity);

        return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: ServerScheme);
    }

    private static async Task<IResult> TokenAsync(
        HttpContext context,
        IPortalUserStore users,
        IOpenIddictApplicationManager applications,
        IOpenIddictScopeManager scopes)
    {
        var request = context.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        if (request.IsAuthorizationCodeGrantType() || request.IsRefreshTokenGrantType())
        {
            // The code or refresh token was already validated; reload the user so a disabled user gets no new tokens.
            var principal = (await context.AuthenticateAsync(ServerScheme)).Principal!;
            var user = await users.FindByIdAsync(principal.GetClaim(Claims.Subject)!, context.RequestAborted);
            if (user is null)
                return Forbid(Errors.InvalidGrant, "The user is no longer allowed to sign in.");

            var identity = ClaimsFactory.CreateUserIdentity(user, TokenValidationParameters.DefaultAuthenticationType);
            identity.SetScopes(principal.GetScopes()).SetResources(principal.GetResources());
            ClaimsFactory.SetDestinations(identity);
            return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: ServerScheme);
        }

        if (request.IsClientCredentialsGrantType())
        {
            // A system acting as itself, for example to send audit events to the host portal.
            var application = await applications.FindByClientIdAsync(request.ClientId!, context.RequestAborted)
                ?? throw new InvalidOperationException("The client cannot be found.");

            var identity = new ClaimsIdentity(TokenValidationParameters.DefaultAuthenticationType, Claims.Name, Claims.Role);
            identity.SetClaim(Claims.Subject, request.ClientId)
                .SetClaim(Claims.Name, await applications.GetDisplayNameAsync(application, context.RequestAborted));
            identity.SetScopes(request.GetScopes());
            identity.SetResources(await ClaimsFactory.ResourcesForAsync(scopes, identity.GetScopes(), context.RequestAborted));
            identity.SetDestinations(_ => [Destinations.AccessToken]);
            return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: ServerScheme);
        }

        if (request.IsTokenExchangeGrantType())
        {
            // RFC 8693: the gateway trades the user's portal token for a short lived token whose audience is one system.
            // OpenIddict has already checked the subject token and that the client may ask for these scopes and audiences.
            var subject = (await context.AuthenticateAsync(ServerScheme)).Principal!;
            var user = await users.FindByIdAsync(subject.GetClaim(Claims.Subject)!, context.RequestAborted);
            if (user is null)
                return Forbid(Errors.InvalidGrant, "The user is no longer allowed to sign in.");

            var identity = ClaimsFactory.CreateUserIdentity(user, TokenValidationParameters.DefaultAuthenticationType);
            identity.SetScopes(request.GetScopes());
            var resources = await ClaimsFactory.ResourcesForAsync(scopes, identity.GetScopes(), context.RequestAborted);
            identity.SetResources([.. resources.Union(request.GetAudiences()).Union(request.GetResources())]);
            identity.SetAccessTokenLifetime(ExchangedTokenLifetime);
            identity.SetDestinations(_ => [Destinations.AccessToken]);
            return Results.SignIn(new ClaimsPrincipal(identity), authenticationScheme: ServerScheme);
        }

        return Forbid(Errors.UnsupportedGrantType, "The grant type is not supported.");
    }

    private static async Task<IResult> UserInfoAsync(HttpContext context, IPortalUserStore users)
    {
        var principal = (await context.AuthenticateAsync(ServerScheme)).Principal;
        var user = principal is null ? null : await users.FindByIdAsync(principal.GetClaim(Claims.Subject)!, context.RequestAborted);
        if (user is null)
        {
            return Results.Challenge(
                new AuthenticationProperties(new Dictionary<string, string?>
                {
                    [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidToken,
                    [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The token is no longer valid.",
                }),
                [ServerScheme]);
        }

        var claims = new Dictionary<string, object>(StringComparer.Ordinal) { [Claims.Subject] = user.Id };
        if (principal!.HasScope(Scopes.Profile))
        {
            claims[Claims.Name] = user.DisplayName;
            claims[Claims.PreferredUsername] = user.UserName;
        }
        if (principal!.HasScope(Scopes.Email) && user.Email is not null)
            claims[Claims.Email] = user.Email;
        if (principal!.HasScope(Scopes.Roles))
            claims[PortalClaimTypes.Role] = user.Roles;

        return Results.Ok(claims);
    }

    private static async Task<IResult> EndSessionAsync(HttpContext context)
    {
        // Ends the SSO session, then OpenIddict sends the browser back to the client's post logout redirect URI.
        await context.SignOutAsync(SessionScheme);
        return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [ServerScheme]);
    }

    private static IResult Forbid(string error, string description) => Results.Forbid(
        new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
        }),
        [ServerScheme]);
}
