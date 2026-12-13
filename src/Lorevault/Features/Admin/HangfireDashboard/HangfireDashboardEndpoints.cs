using Hangfire;
using Lorevault.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Lorevault.Features.Admin.HangfireDashboard;

/// <summary>
/// Hangfire dashboard at <see cref="Path"/>, admin realm role only.
/// A browser does not send the SPA's bearer token on page navigation, so the dashboard has its own
/// cookie + OpenID Connect login against Keycloak (confidential client). Cookie, callback and the
/// authorization policy are all scoped to <see cref="Path"/>; the rest of the API stays bearer-only.
/// Anonymous → redirect to Keycloak, authenticated non-admin → 403.
/// </summary>
internal static class HangfireDashboardEndpoints
{
    public const string Path = "/hangfire";
    public const string CookieScheme = "HangfireCookie";
    public const string OidcScheme = "HangfireOidc";
    public const string PolicyName = "HangfireDashboard";
    public const string CookieName = "lorevault.hangfire";

    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(1);

    public static IServiceCollection AddHangfireDashboardAuth(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HangfireDashboardOptions>()
            .Bind(configuration.GetSection(KeycloakOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddAuthentication()
            .AddCookie(CookieScheme, ConfigureCookie)
            .AddOpenIdConnect(OidcScheme, _ => { });

        services.AddOptions<OpenIdConnectOptions>(OidcScheme)
            .Configure<IOptions<KeycloakOptions>, IOptions<HangfireDashboardOptions>>(
                (oidc, keycloak, dashboard) => ConfigureOidc(oidc, keycloak.Value, dashboard.Value));

        services.AddAuthorizationBuilder()
            .AddPolicy(PolicyName, policy => policy
                .AddAuthenticationSchemes(CookieScheme)
                .RequireAuthenticatedUser()
                .RequireRole(RealmRoles.Admin));

        // Hangfire validates antiforgery tokens on dashboard POSTs (retry/delete) when IAntiforgery is registered.
        services.AddAntiforgery();

        return services;
    }

    public static IEndpointRouteBuilder MapHangfireDashboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHangfireDashboard(Path, new DashboardOptions
        {
            DashboardTitle = "Lorevault jobs",
            AppPath = null,
            DisplayStorageConnectionString = false,
            Authorization = [],
            AsyncAuthorization = [new AdminDashboardAuthorizationFilter()],
        })
        .RequireAuthorization(PolicyName);

        return endpoints;
    }

    private static void ConfigureCookie(CookieAuthenticationOptions cookie)
    {
        cookie.Cookie.Name = CookieName;
        cookie.Cookie.Path = Path;
        cookie.Cookie.HttpOnly = true;
        cookie.Cookie.SameSite = SameSiteMode.Lax;
        cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest; // local stack is plain HTTP
        cookie.ExpireTimeSpan = SessionLifetime;
        cookie.SlidingExpiration = true;
        cookie.ForwardChallenge = OidcScheme;
        cookie.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    }

    private static void ConfigureOidc(OpenIdConnectOptions oidc, KeycloakOptions keycloak, HangfireDashboardOptions dashboard)
    {
        // Metadata, token and keys over the internal URL; Keycloak (KC_HOSTNAME_BACKCHANNEL_DYNAMIC)
        // still returns the browser-facing authorization endpoint and issuer.
        oidc.Authority = keycloak.Authority.ToString();
        oidc.RequireHttpsMetadata = keycloak.RequireHttpsMetadata;
        oidc.ClientId = dashboard.HangfireClientId;
        oidc.ClientSecret = dashboard.HangfireClientSecret;
        oidc.ResponseType = OpenIdConnectResponseType.Code;
        oidc.UsePkce = true;
        oidc.SignInScheme = CookieScheme;
        oidc.CallbackPath = Path + "/signin-oidc";
        oidc.SignedOutCallbackPath = Path + "/signout-callback-oidc";
        oidc.Scope.Clear();
        oidc.Scope.Add(OpenIdConnectScope.OpenId);
        oidc.Scope.Add("profile");
        oidc.SaveTokens = false;
        oidc.GetClaimsFromUserInfoEndpoint = false;
        oidc.MapInboundClaims = false;

        oidc.TokenValidationParameters.ValidIssuer = keycloak.ValidIssuer;
        oidc.TokenValidationParameters.NameClaimType = "preferred_username";
        oidc.TokenValidationParameters.RoleClaimType = KeycloakRealmRoles.RoleClaimType;

        // Keycloak (:8180) and the API (:8080) are same-site on localhost, so Lax cookies survive the
        // form_post callback; SameSite=None would need Secure, which plain HTTP cannot set.
        oidc.CorrelationCookie.SameSite = SameSiteMode.Lax;
        oidc.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        oidc.NonceCookie.SameSite = SameSiteMode.Lax;
        oidc.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

        // realm_access.roles comes from the client's id-token role mapper (docker/keycloak/lorevault-realm.json).
        oidc.Events.OnTokenValidated = OnTokenValidated;
    }

    internal static Task OnTokenValidated(TokenValidatedContext context)
    {
        if (context.Principal is null)
        {
            return Task.CompletedTask;
        }

        context.Principal = KeycloakRealmRoles.WithRoleClaims(context.Principal);

        // Admin access is audited: every dashboard login is logged, admin or not.
        var logger = context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(HangfireDashboardEndpoints));
        var userName = context.Principal.Identity?.Name ?? "unknown";
        if (context.Principal.IsInRole(RealmRoles.Admin))
        {
            HangfireDashboardLog.AdminLogin(logger, userName);
        }
        else
        {
            HangfireDashboardLog.NonAdminLogin(logger, userName);
        }

        return Task.CompletedTask;
    }
}
