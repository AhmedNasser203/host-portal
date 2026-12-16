using HostPortal.Audit;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SystemB.Legacy.Legacy;

namespace SystemB.Legacy.Pages;

public sealed class LoginModel(LegacyAccountDirectory accounts, IAuditLogger audit) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    [BindProperty] public string Login { get; set; } = string.Empty;
    [BindProperty] public string Password { get; set; } = string.Empty;
    public string? Error { get; private set; }

    public void OnGet() { }

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        var account = accounts.ValidatePassword(Login, Password);
        if (account is null)
        {
            Error = "Wrong login or password.";
            return Page();
        }

        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, Program.CreateLegacyPrincipal(account, "local", null));
        await audit.WriteAsync("legacy.sign_in", "session", account.Number, actor: new AuditActor($"legacy:{account.Number}", account.DisplayName), cancellationToken: ct);
        return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : Url.Content("~/"));
    }
}
