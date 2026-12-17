using HostPortal.Identity.Endpoints;
using HostPortal.Identity.Users;
using HostPortal.Identity.Users.External;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace HostPortal.Identity.Pages.Account;

/// <summary>
/// Shown the first time someone signs in with an outside provider nobody is linked to. They prove they own an
/// existing account by signing in to it, or, when the provider allows it, continue as a new user.
/// </summary>
[EnableRateLimiting(SignInLimitExtensions.PasswordPolicy)]
public sealed class LinkModel(AccountService accounts, PasswordSignIn passwords, IOptions<ExternalSignInOptions> external) : PageModel
{
    [BindProperty]
    public string UserName { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    public string? ErrorMessage { get; private set; }
    public ExternalIdentity Pending { get; private set; } = null!;
    public ExternalProviderOptions Provider { get; private set; } = null!;
    public bool CanLinkWithPassword => passwords.HasSources;

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() is null ? RedirectToPage("Login") : Page();

    public async Task<IActionResult> OnPostLinkAsync()
    {
        if (await LoadAsync() is not { } returnUrl)
            return RedirectToPage("Login");

        var (account, _, error) = await AccountSession.CheckPasswordAsync(HttpContext, UserName, Password);
        if (account is null)
        {
            ErrorMessage = error;
            return Page();
        }

        var outcome = await accounts.LinkAsync(account.Id, Pending, HttpContext.RequestAborted);
        if (outcome is not (LinkOutcome.Linked or LinkOutcome.AlreadyLinked))
        {
            ErrorMessage = "This sign-in is already linked to another portal account.";
            return Page();
        }
        return await FinishAsync(account, returnUrl);
    }

    public async Task<IActionResult> OnPostCreateAsync()
    {
        if (await LoadAsync() is not { } returnUrl)
            return RedirectToPage("Login");
        if (!Provider.CreateAccounts)
            return Forbid();

        var account = await accounts.CreateAsync(Pending, accountId: null, HttpContext.RequestAborted);
        return await FinishAsync(account, returnUrl);
    }

    public async Task<IActionResult> OnPostCancelAsync()
    {
        await HttpContext.SignOutAsync(AccountSession.PendingScheme);
        return RedirectToPage("Login");
    }

    private async Task<IActionResult> FinishAsync(PortalAccount account, string returnUrl)
    {
        await HttpContext.SignOutAsync(AccountSession.PendingScheme);
        await AccountSession.SignInAsync(HttpContext, account, Pending.Provider);
        return LocalRedirect(returnUrl);
    }

    private async Task<string?> LoadAsync()
    {
        if (await AccountSession.PendingAsync(HttpContext) is not { } pending
            || external.Value.Find(pending.Identity.Provider) is not { } provider)
            return null;
        Pending = pending.Identity;
        Provider = provider;
        return AccountSession.SafeReturnUrl(pending.ReturnUrl);
    }
}
