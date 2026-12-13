using System.Security.Claims;
using Lorevault.Features.Admin.HangfireDashboard;
using Lorevault.Infrastructure.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Lorevault.Tests.Unit;

public sealed class HangfireDashboardOidcTests
{
    private static ServiceProvider Build()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Keycloak:Authority"] = "http://keycloak:8080/realms/lorevault",
            ["Keycloak:PublicIssuer"] = "http://localhost:8180/realms/lorevault",
            ["Keycloak:Audience"] = "lorevault-api",
            ["Keycloak:RequireHttpsMetadata"] = "false",
            ["Keycloak:HangfireClientId"] = "lorevault-hangfire",
            ["Keycloak:HangfireClientSecret"] = "0123456789abcdef-secret",
        }).Build();

        return new ServiceCollection()
            .AddLogging()
            .AddKeycloakAuth(configuration)
            .AddHangfireDashboardAuth(configuration)
            .BuildServiceProvider();
    }

    [Fact]
    public void Oidc_scheme_uses_the_confidential_client_with_pkce_and_cookie_sign_in()
    {
        using var provider = Build();

        var oidc = provider.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(HangfireDashboardEndpoints.OidcScheme);

        oidc.Authority.Should().Be("http://keycloak:8080/realms/lorevault");
        oidc.ClientId.Should().Be("lorevault-hangfire");
        oidc.ClientSecret.Should().Be("0123456789abcdef-secret");
        oidc.UsePkce.Should().BeTrue();
        oidc.SaveTokens.Should().BeFalse();
        oidc.SignInScheme.Should().Be(HangfireDashboardEndpoints.CookieScheme);
        oidc.CallbackPath.Should().Be(new PathString("/hangfire/signin-oidc"));
        oidc.TokenValidationParameters.ValidIssuer.Should().Be("http://localhost:8180/realms/lorevault");
    }

    [Fact]
    public void Cookie_is_scoped_to_the_dashboard_and_forwards_challenges_to_oidc()
    {
        using var provider = Build();

        var cookie = provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(HangfireDashboardEndpoints.CookieScheme);

        cookie.Cookie.Path.Should().Be("/hangfire");
        cookie.Cookie.HttpOnly.Should().BeTrue();
        cookie.Cookie.SameSite.Should().Be(SameSiteMode.Lax);
        cookie.ForwardChallenge.Should().Be(HangfireDashboardEndpoints.OidcScheme);
    }

    [Theory]
    [InlineData(new[] { "user", "admin" }, true)]
    [InlineData(new[] { "user" }, false)]
    public async Task Token_validation_projects_id_token_realm_roles_to_role_claims(string[] roles, bool isAdmin)
    {
        using var provider = Build();
        var oidc = provider.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(HangfireDashboardEndpoints.OidcScheme);
        var realmAccess = $$"""{"roles":[{{string.Join(',', roles.Select(r => $"\"{r}\""))}}]}""";
        var identity = new ClaimsIdentity(
            [new Claim("preferred_username", "carol"), new Claim(KeycloakRealmRoles.RealmAccessClaim, realmAccess)],
            HangfireDashboardEndpoints.OidcScheme,
            "preferred_username",
            KeycloakRealmRoles.RoleClaimType);
        var context = new TokenValidatedContext(
            new DefaultHttpContext { RequestServices = provider },
            new AuthenticationScheme(HangfireDashboardEndpoints.OidcScheme, null, typeof(OpenIdConnectHandler)),
            oidc,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties());

        await oidc.Events.OnTokenValidated(context);

        context.Principal!.IsInRole(RealmRoles.Admin).Should().Be(isAdmin);
        context.Principal.IsInRole(RealmRoles.User).Should().BeTrue();
    }
}
