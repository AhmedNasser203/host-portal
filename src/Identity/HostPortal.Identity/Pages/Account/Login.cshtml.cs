using System.Security.Claims;
using HostPortal.Audit;
using HostPortal.Identity.Endpoints;
using HostPortal.Identity.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace HostPortal.Identity.Pages.Account;

public sealed class LoginModel(IPortalUserStore users, IAuditLogger audit, IWebHostEnvironment environment) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    [BindProperty]
    public string UserName { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    public string? ErrorMessage { get; private set; }

    public bool ShowDemoUsers => environment.IsDevelopment();

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        var user = await users.ValidateCredentialsAsync(UserName, Password, cancellationToken);
        if (user is null)
        {
            await audit.WriteAsync("user.sign_in", "session", outcome: AuditOutcome.Failure,
                data: new Dictionary<string, string?> { ["userName"] = UserName }, cancellationToken: cancellationToken);
            ErrorMessage = "The user name or password is not right.";
            return Page();
        }

        var identity = new ClaimsIdentity(ConnectEndpoints.SessionScheme, Claims.Name, Claims.Role);
        identity.AddClaim(new Claim(Claims.Subject, user.Id));
        identity.AddClaim(new Claim(Claims.Name, user.DisplayName));
        await HttpContext.SignInAsync(ConnectEndpoints.SessionScheme, new ClaimsPrincipal(identity));

        await audit.WriteAsync("user.sign_in", "session", user.Id, actor: new AuditActor(user.Id, user.DisplayName),
            cancellationToken: cancellationToken);

        // Only ever go back to a page on this server (normally /connect/authorize).
        return LocalRedirect(Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : "/");
    }
}
