using System.Security.Claims;
using HostPortal.Audit;
using HostPortal.Identity.Users;
using HostPortal.Identity.Users.External;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Client.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace HostPortal.Identity.Endpoints;

/// <summary>Starts and ends the identity server's own sign-in session, whichever way the person proved who they are.</summary>
public static class AccountSession
{
    /// <summary>
    /// A short-lived cookie that holds an outside sign-in nobody is linked to yet, while the person decides on the
    /// link page. It carries no portal identity, so it cannot be used to get tokens.
    /// </summary>
    public const string PendingScheme = "PortalIdentityPendingLink";

    /// <summary>Set on a challenge to an outside provider: link the result to the signed-in account instead of signing in.</summary>
    public const string ModeItem = "hp.mode";
    public const string LinkMode = "link";

    public static async Task SignInAsync(HttpContext context, PortalAccount account, string provider)
    {
        var identity = new ClaimsIdentity(ConnectEndpoints.SessionScheme, Claims.Name, Claims.Role);
        identity.AddClaim(new Claim(Claims.Subject, account.Id));
        identity.AddClaim(new Claim(Claims.Name, account.DisplayName));
        identity.AddClaim(new Claim(PortalIdentityClaims.SignInProvider, provider));
        await context.SignInAsync(ConnectEndpoints.SessionScheme, new ClaimsPrincipal(identity));

        var audit = context.RequestServices.GetRequiredService<IAuditLogger>();
        await audit.WriteAsync("user.sign_in", "session", account.Id, actor: new AuditActor(account.Id, account.DisplayName),
            data: new Dictionary<string, string?> { ["provider"] = provider }, cancellationToken: context.RequestAborted);
    }

    /// <summary>
    /// Checks a user name and password with the directory or the demo users and finds (or creates) the account.
    /// Returns the account, or the message to show. Failures are audited.
    /// </summary>
    public static async Task<(PortalAccount? Account, string? Provider, string? Error)> CheckPasswordAsync(HttpContext context,
        string userName, string password)
    {
        var services = context.RequestServices;
        var audit = services.GetRequiredService<IAuditLogger>();
        if (await LockedMessageAsync(context, userName) is { } locked)
            return (null, null, locked);

        var check = await services.GetRequiredService<PasswordSignIn>().CheckAsync(userName, password, context.RequestAborted);
        if (check.Identity is null)
        {
            await audit.WriteAsync("user.sign_in", "session", outcome: AuditOutcome.Failure,
                data: new Dictionary<string, string?> { ["userName"] = userName, ["reason"] = check.Unavailable ? "directory unavailable" : "wrong user name or password" },
                cancellationToken: context.RequestAborted);
            if (check.Unavailable)
                return (null, null, "The company directory can't be reached right now. Please try again in a minute.");
            return (null, null, await WrongPasswordMessageAsync(context, userName, password));
        }

        await services.GetRequiredService<SignInLockout>().ResetAsync(userName, context.RequestAborted);
        var result = await services.GetRequiredService<AccountService>().SignInAsync(check.Identity, check.Policy, context.RequestAborted);
        if (result.Outcome == SignInOutcome.SignedIn)
            return (result.Account, check.Identity.Provider, null);

        await audit.WriteAsync("user.sign_in", "session", result.Account?.Id, AuditOutcome.Failure,
            new Dictionary<string, string?> { ["provider"] = check.Identity.Provider, ["reason"] = result.Outcome.ToString() },
            cancellationToken: context.RequestAborted);
        return (null, null, result.Outcome == SignInOutcome.Disabled
            ? "This account is switched off. Please ask a portal administrator."
            : "There is no portal account for this user yet. Please ask a portal administrator.");
    }

    /// <summary>
    /// The message for a user name locked after too many wrong passwords, or null when it may try. A locked name is
    /// refused before the directory is asked, so the portal adds nothing to the directory's own lockout count.
    /// </summary>
    public static async Task<string?> LockedMessageAsync(HttpContext context, string userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
            return null;
        var lockout = context.RequestServices.GetRequiredService<SignInLockout>();
        if (await lockout.LockedForAsync(userName, context.RequestAborted) is not { } wait)
            return null;

        await context.RequestServices.GetRequiredService<IAuditLogger>().WriteAsync("user.sign_in", "session",
            outcome: AuditOutcome.Failure,
            data: new Dictionary<string, string?> { ["userName"] = userName.Trim(), ["reason"] = "locked after too many wrong passwords" },
            cancellationToken: context.RequestAborted);
        return $"Too many wrong passwords for this user name. Please try again in {SignInLockout.Describe(wait)}.";
    }

    /// <summary>Counts a wrong password against the user name and says so when this one locked it.</summary>
    public static async Task<string> WrongPasswordMessageAsync(HttpContext context, string userName, string password)
    {
        const string wrong = "The user name or password is not right.";
        // An empty field never reached the directory, so it is not a guess.
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
            return wrong;

        var lockout = context.RequestServices.GetRequiredService<SignInLockout>();
        if (!await lockout.RecordFailureAsync(userName, context.RequestAborted))
            return wrong;

        var options = context.RequestServices.GetRequiredService<IOptions<SignInLimitOptions>>().Value;
        await context.RequestServices.GetRequiredService<IAuditLogger>().WriteAsync("user.locked_out", "session",
            outcome: AuditOutcome.Failure,
            data: new Dictionary<string, string?>
            {
                ["userName"] = userName.Trim(),
                ["failures"] = options.MaxFailures.ToString(),
                ["minutes"] = ((int)options.LockoutDuration.TotalMinutes).ToString(),
            },
            cancellationToken: context.RequestAborted);
        return $"{wrong} After too many wrong passwords this user name is locked for {SignInLockout.Describe(options.LockoutDuration)}.";
    }

    /// <summary>Keeps an outside sign-in for the link page, as claims in the pending cookie.</summary>
    public static Task HoldForLinkAsync(HttpContext context, ExternalIdentity identity, string? returnUrl)
    {
        var claims = new ClaimsIdentity(PendingScheme);
        claims.AddClaim(new Claim(PortalIdentityClaims.SignInProvider, identity.Provider));
        claims.AddClaim(new Claim(Claims.Subject, identity.ProviderKey));
        claims.AddClaim(new Claim(Claims.PreferredUsername, identity.UserName));
        claims.AddClaim(new Claim(Claims.Name, identity.DisplayName));
        if (identity.Email is not null)
            claims.AddClaim(new Claim(Claims.Email, identity.Email));
        claims.AddClaim(new Claim(Claims.EmailVerified, identity.EmailVerified ? "true" : "false"));
        foreach (var role in identity.Roles)
            claims.AddClaim(new Claim(Claims.Role, role));
        return context.SignInAsync(PendingScheme, new ClaimsPrincipal(claims),
            new AuthenticationProperties { Items = { ["returnUrl"] = returnUrl } });
    }

    /// <summary>The outside sign-in waiting on the link page, if any.</summary>
    public static async Task<(ExternalIdentity Identity, string? ReturnUrl)?> PendingAsync(HttpContext context)
    {
        var result = await context.AuthenticateAsync(PendingScheme);
        if (!result.Succeeded)
            return null;
        var p = result.Principal;
        var identity = new ExternalIdentity
        {
            Provider = p.FindFirstValue(PortalIdentityClaims.SignInProvider)!,
            ProviderKey = p.FindFirstValue(Claims.Subject)!,
            UserName = p.FindFirstValue(Claims.PreferredUsername)!,
            DisplayName = p.FindFirstValue(Claims.Name)!,
            Email = p.FindFirstValue(Claims.Email),
            EmailVerified = p.FindFirstValue(Claims.EmailVerified) == "true",
            Roles = [.. p.FindAll(Claims.Role).Select(c => c.Value)],
        };
        return (identity, result.Properties.Items.TryGetValue("returnUrl", out var url) ? url : null);
    }

    /// <summary>Only ever go back to a page on this server (normally /connect/authorize).</summary>
    public static string SafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal)
            && !returnUrl.StartsWith("/\\", StringComparison.Ordinal) ? returnUrl : "/account/links";
}

public static class PortalIdentityClaims
{
    /// <summary>How the person signed in to the identity server this time: <c>ldap</c>, <c>local</c> or an outside provider's name.</summary>
    public const string SignInProvider = "hp_idp";
}

/// <summary>Where outside providers send the browser back to. OpenIddict validates the response before this runs.</summary>
public static class ExternalSignInEndpoints
{
    public static IEndpointRouteBuilder MapExternalSignInEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapMethods("/callback/login/{provider}", [HttpMethods.Get, HttpMethods.Post], (Delegate)CallbackAsync);
        return endpoints;
    }

    /// <summary>Sends the browser to an outside provider. <paramref name="link"/> links the result to the signed-in account.</summary>
    public static IResult Challenge(ExternalProviderOptions provider, string? returnUrl, bool link) => Results.Challenge(
        new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictClientAspNetCoreConstants.Properties.ProviderName] = provider.Name,
            [AccountSession.ModeItem] = link ? AccountSession.LinkMode : null,
        })
        { RedirectUri = AccountSession.SafeReturnUrl(returnUrl) },
        [OpenIddictClientAspNetCoreDefaults.AuthenticationScheme]);

    private static async Task<IResult> CallbackAsync(HttpContext context, AccountService accounts,
        IOptions<ExternalSignInOptions> options, IAuditLogger audit)
    {
        var result = await context.AuthenticateAsync(OpenIddictClientAspNetCoreDefaults.AuthenticationScheme);
        var provider = options.Value.Find(result.Principal?.FindFirstValue(Claims.Private.ProviderName));
        var identity = result.Succeeded && provider is not null ? provider.ToIdentity(result.Principal!) : null;
        if (provider is null || identity is null)
        {
            await audit.WriteAsync("user.sign_in", "session", outcome: AuditOutcome.Failure,
                data: new Dictionary<string, string?> { ["provider"] = provider?.Name, ["reason"] = "outside sign-in failed" },
                cancellationToken: context.RequestAborted);
            return Results.Redirect("/account/login?error=external");
        }

        var returnUrl = AccountSession.SafeReturnUrl(result.Properties?.RedirectUri);
        if (result.Properties?.Items.TryGetValue(AccountSession.ModeItem, out var mode) == true && mode == AccountSession.LinkMode)
        {
            // Linking from the account page: only for the person already signed in here.
            var session = await context.AuthenticateAsync(ConnectEndpoints.SessionScheme);
            var accountId = session.Principal?.FindFirstValue(Claims.Subject);
            if (accountId is null)
                return Results.Redirect("/account/login");
            var outcome = await accounts.LinkAsync(accountId, identity, context.RequestAborted);
            return Results.Redirect($"/account/links?result={outcome}");
        }

        var signIn = await accounts.SignInAsync(identity, new SignInPolicy { AutoLinkByVerifiedEmail = provider.AutoLinkByVerifiedEmail },
            context.RequestAborted);
        switch (signIn.Outcome)
        {
            case SignInOutcome.SignedIn:
                await AccountSession.SignInAsync(context, signIn.Account!, provider.Name);
                return Results.LocalRedirect(returnUrl);
            case SignInOutcome.Disabled:
                await audit.WriteAsync("user.sign_in", "session", signIn.Account!.Id, AuditOutcome.Failure,
                    new Dictionary<string, string?> { ["provider"] = provider.Name, ["reason"] = "account switched off" },
                    cancellationToken: context.RequestAborted);
                return Results.Redirect("/account/login?error=disabled");
            default:
                // First time here: the person links an account they already have, or (if allowed) starts a new one.
                await AccountSession.HoldForLinkAsync(context, identity, returnUrl);
                return Results.Redirect("/account/link");
        }
    }
}
