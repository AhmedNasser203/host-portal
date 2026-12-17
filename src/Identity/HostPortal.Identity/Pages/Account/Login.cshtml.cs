using HostPortal.Identity.Endpoints;
using HostPortal.Identity.Users;
using HostPortal.Identity.Users.External;
using HostPortal.Identity.Users.Ldap;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace HostPortal.Identity.Pages.Account;

[EnableRateLimiting(SignInLimitExtensions.PasswordPolicy)]
public sealed class LoginModel(
    PasswordSignIn passwords,
    IOptions<LdapOptions> ldap,
    IOptions<ExternalSignInOptions> external,
    IWebHostEnvironment environment) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty]
    public string UserName { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)]
    public string? Error { get; set; }

    public string? ErrorMessage { get; private set; }

    public bool ShowPasswordForm => passwords.HasSources;

    /// <summary>"Company account" when staff sign in with the directory.</summary>
    public string PasswordTitle => ldap.Value.Enabled ? ldap.Value.DisplayName : "Portal account";

    public IReadOnlyList<ExternalProviderOptions> Providers => external.Value.Providers;

    public bool ShowDemoUsers => environment.IsDevelopment();

    public void OnGet()
    {
        ErrorMessage = Error switch
        {
            "external" => "Signing in with the outside provider didn't work. Please try again.",
            "disabled" => "This account is switched off. Please ask a portal administrator.",
            _ => null,
        };
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var (account, provider, error) = await AccountSession.CheckPasswordAsync(HttpContext, UserName, Password);
        if (account is null)
        {
            ErrorMessage = error;
            return Page();
        }

        await AccountSession.SignInAsync(HttpContext, account, provider!);
        return LocalRedirect(AccountSession.SafeReturnUrl(ReturnUrl));
    }

    public IActionResult OnPostExternal(string provider)
    {
        var options = external.Value.Find(provider);
        if (options is null)
            return NotFound();
        return new ExternalChallengeResult(options, ReturnUrl, link: false);
    }
}

/// <summary>Lets a Razor page hand the browser to an outside provider.</summary>
internal sealed class ExternalChallengeResult(ExternalProviderOptions provider, string? returnUrl, bool link) : IActionResult
{
    public Task ExecuteResultAsync(ActionContext context) =>
        ExternalSignInEndpoints.Challenge(provider, returnUrl, link).ExecuteAsync(context.HttpContext);
}
