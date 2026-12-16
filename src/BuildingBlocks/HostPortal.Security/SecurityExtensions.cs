using HostPortal.Common.Security;
using HostPortal.Security.ApiKeys;
using HostPortal.Security.ServiceTokens;
using HostPortal.Security.TrustedHeaders;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace HostPortal.Security;

public static class SecurityExtensions
{
    /// <summary>Registers <see cref="IUserContext"/> backed by the current request.</summary>
    public static IServiceCollection AddPortalUserContext(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddScoped<IUserContext, HttpUserContext>();
        return services;
    }

    /// <summary>
    /// Validates OIDC access tokens issued by the portal identity server. Reads <c>Identity:Authority</c> from configuration.
    /// Claims keep their OIDC names (<c>sub</c>, <c>name</c>, <c>role</c>).
    /// </summary>
    public static AuthenticationBuilder AddPortalJwtBearer(this AuthenticationBuilder builder, IConfiguration configuration, IHostEnvironment environment, string audience) =>
        builder.AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
        {
            options.Authority = configuration["Identity:Authority"];
            options.Audience = audience;
            options.MapInboundClaims = false;
            options.RequireHttpsMetadata = !environment.IsDevelopment() && !environment.IsEnvironment("Testing");
            options.TokenValidationParameters.NameClaimType = PortalClaimTypes.Name;
            options.TokenValidationParameters.RoleClaimType = PortalClaimTypes.Role;
            options.TokenValidationParameters.ValidTypes = ["at+jwt"];
        });

    /// <summary>Accepts the gateway's signed identity headers. For legacy systems behind the portal.</summary>
    public static AuthenticationBuilder AddPortalTrustedHeaders(this AuthenticationBuilder builder, Action<TrustedHeadersOptions> configure) =>
        builder.AddScheme<TrustedHeadersOptions, TrustedHeadersAuthenticationHandler>(TrustedHeadersAuthenticationHandler.SchemeName, configure);

    /// <summary>Accepts API keys in <c>X-Api-Key</c>.</summary>
    public static AuthenticationBuilder AddPortalApiKeys(this AuthenticationBuilder builder, Action<ApiKeyOptions> configure) =>
        builder.AddScheme<ApiKeyOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, configure);

    /// <summary>
    /// Lets this system call other portal services as itself with a client credentials token.
    /// Reads the <c>ServiceClient</c> config section. Add <see cref="ServiceTokenHandler"/> to the HttpClients that need it.
    /// </summary>
    public static IServiceCollection AddPortalServiceTokens(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ServiceClientOptions>().Bind(configuration.GetSection(ServiceClientOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(ServiceTokenProvider.HttpClientName);
        services.TryAddSingleton<ServiceTokenProvider>();
        services.TryAddTransient<ServiceTokenHandler>();
        return services;
    }
}
