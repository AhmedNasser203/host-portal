using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Net.Http.Headers;

namespace HostPortal.Host;

/// <summary>
/// Serves the shell (built from src/Frontend/apps/shell into wwwroot) and the bridge client for legacy pages.
/// Hashed files under /assets are cached for a year; index.html, the remote entry and the bridge client are
/// revalidated on every load so a new build is picked up at once.
/// </summary>
public static class ShellHosting
{
    public static WebApplication UsePortalShell(this WebApplication app)
    {
        var shellBuilt = app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists;
        if (!shellBuilt)
        {
            app.Logger.LogWarning("The shell is not built: wwwroot/index.html is missing. Run `npm ci && npm run build` in src/Frontend.");
            app.MapGet("/", () => Results.Content(NotBuiltPage, "text/html"));
        }

        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            ContentTypeProvider = new FileExtensionContentTypeProvider(),
            OnPrepareResponse = context => context.Context.Response.Headers[HeaderNames.CacheControl] =
                CacheControlFor(context.Context.Request.Path),
        });
        return app;
    }

    internal static string CacheControlFor(PathString path) =>
        path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache";

    /// <summary>
    /// The shell's content security policy. Scripts, styles and frames come from the portal's own origin only (systems
    /// are served through the gateway on that origin); forms may also post to the identity server for sign-out.
    /// </summary>
    public static string ContentSecurityPolicy(string? identityAuthority)
    {
        var formAction = Uri.TryCreate(identityAuthority, UriKind.Absolute, out var authority)
            ? $"'self' {authority.GetLeftPart(UriPartial.Authority)}"
            : "'self'";
        return "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; "
            + "connect-src 'self'; frame-src 'self'; frame-ancestors 'self'; base-uri 'self'; object-src 'none'; "
            + $"form-action {formAction}";
    }

    private const string NotBuiltPage = """
        <!DOCTYPE html><html lang="en"><head><meta charset="utf-8"><title>Host portal</title></head>
        <body style="font-family: system-ui, sans-serif; padding: 2rem; max-width: 40rem">
        <h1>The shell is not built yet</h1>
        <p>The portal is running, but its user interface has not been built. With Node.js 22 or later:</p>
        <pre>cd src/Frontend
        npm ci
        npm run build</pre>
        <p>Then reload this page. The Docker images build it for you.</p>
        </body></html>
        """;
}
