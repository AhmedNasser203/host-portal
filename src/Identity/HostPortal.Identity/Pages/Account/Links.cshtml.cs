using System.Security.Claims;
using HostPortal.Identity.Data;
using HostPortal.Identity.Endpoints;
using HostPortal.Identity.Users;
using HostPortal.Identity.Users.External;
using HostPortal.Identity.Users.Ldap;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace HostPortal.Identity.Pages.Account;

/// <summary>The signed-in person's ways of signing in: see them, link another, or remove one.</summary>
[EnableRateLimiting(SignInLimitExtensions.PasswordPolicy)]
[Authorize(AuthenticationSchemes = ConnectEndpoints.SessionScheme)]
public sealed class LinksModel(
    AccountService accounts,
    IOptions<LdapOptions> ldap,
    IOptions<ExternalSignInOptions> external,
    IOptions<ClientsOptions> clients,
    SignInLockout lockout) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Result { get; set; }

    [BindProperty]
    public string UserName { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    public PortalAccount Account { get; private set; } = null!;
    public string? ErrorMessage { get; private set; }

    public string? Message => Result switch
    {
        nameof(LinkOutcome.Linked) => "Linked. You can now sign in either way.",
        nameof(LinkOutcome.AlreadyLinked) => "That sign-in was already linked to your account.",
        nameof(UnlinkOutcome.Unlinked) => "Removed.",
        _ => null,
    };

    public string? ResultError => Result switch
    {
        nameof(LinkOutcome.LinkedToAnotherAccount) => "That sign-in is already linked to another portal account.",
        nameof(UnlinkOutcome.LastSignIn) => "This is your only way to sign in, so it stays.",
        _ => null,
    };

    /// <summary>The directory can be linked if staff sign in with it and this account has no directory sign-in yet.</summary>
    public bool CanLinkDirectory => ldap.Value.Enabled && Account.Logins.All(l => l.Provider != LdapOptions.ProviderName);
    public string DirectoryName => ldap.Value.DisplayName;

    public IEnumerable<ExternalProviderOptions> LinkableProviders =>
        external.Value.Providers.Where(p => Account.Logins.All(l => l.Provider != p.Name));

    /// <summary>The portal's address, for the way back.</summary>
    public string? PortalUrl => clients.Value.HostPortal.BaseUrls.FirstOrDefault();

    public string ProviderName(string provider) => provider switch
    {
        LdapOptions.ProviderName => ldap.Value.DisplayName,
        ConfiguredUserSource.ProviderName => "Portal account",
        _ => external.Value.Find(provider)?.DisplayName ?? provider,
    };

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : Challenge();

    public async Task<IActionResult> OnPostUnlinkAsync(string provider, string providerKey)
    {
        if (!await LoadAsync())
            return Challenge();
        var outcome = await accounts.UnlinkAsync(Account.Id, provider, providerKey, HttpContext.RequestAborted);
        return RedirectToPage(new { result = outcome.ToString() });
    }

    public async Task<IActionResult> OnPostLinkExternalAsync(string provider)
    {
        var options = external.Value.Find(provider);
        if (options is null || !await LoadAsync())
            return NotFound();
        return new ExternalChallengeResult(options, "/account/links", link: true);
    }

    /// <summary>Links the company directory: the password proves the directory account is theirs.</summary>
    public async Task<IActionResult> OnPostLinkDirectoryAsync([FromServices] LdapSignInSource directory)
    {
        if (!await LoadAsync())
            return Challenge();
        if (await AccountSession.LockedMessageAsync(HttpContext, UserName) is { } locked)
        {
            ErrorMessage = locked;
            return Page();
        }
        var check = string.IsNullOrWhiteSpace(UserName) || string.IsNullOrEmpty(Password)
            ? PasswordCheckResult.NoMatch
            : await directory.CheckAsync(UserName.Trim(), Password, HttpContext.RequestAborted);
        if (check.Identity is null)
        {
            ErrorMessage = check.Unavailable
                ? "The company directory can't be reached right now. Please try again in a minute."
                : await AccountSession.WrongPasswordMessageAsync(HttpContext, UserName, Password);
            return Page();
        }
        await lockout.ResetAsync(UserName, HttpContext.RequestAborted);
        var outcome = await accounts.LinkAsync(Account.Id, check.Identity, HttpContext.RequestAborted);
        return RedirectToPage(new { result = outcome.ToString() });
    }

    private async Task<bool> LoadAsync()
    {
        var id = User.FindFirstValue(Claims.Subject);
        if (id is null || await accounts.FindAsync(id, HttpContext.RequestAborted) is not { IsActive: true } account)
            return false;
        Account = account;
        return true;
    }
}
