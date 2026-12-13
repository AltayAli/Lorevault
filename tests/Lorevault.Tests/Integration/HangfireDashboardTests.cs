using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Lorevault.Features.Admin.HangfireDashboard;
using Lorevault.Infrastructure.Auth;
using Lorevault.Tests.Support;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Lorevault.Tests.Integration;

[Collection(ApiTestGroup.Name)]
public sealed class HangfireDashboardTests(LorevaultApiFactory factory)
{
    private static readonly Uri DashboardUri = new("/hangfire", UriKind.Relative);

    [Fact]
    public async Task Anonymous_request_is_redirected_to_the_keycloak_login()
    {
        using var client = NoRedirectClient();

        var response = await client.GetAsync(DashboardUri, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        var location = response.Headers.Location!.ToString();
        location.Should().StartWith(LorevaultApiFactory.KeycloakAuthorizeEndpoint);
        location.Should().Contain($"client_id={LorevaultApiFactory.HangfireClientId}");
        location.Should().Contain("code_challenge_method=S256");
        location.Should().Contain(Uri.EscapeDataString("/hangfire/signin-oidc"));
    }

    [Fact]
    public async Task Correlation_cookie_is_lax_and_scoped_to_the_callback()
    {
        using var client = NoRedirectClient();

        var response = await client.GetAsync(DashboardUri, TestContext.Current.CancellationToken);

        var cookies = response.Headers.GetValues("Set-Cookie").ToList();
        cookies.Should().Contain(c => c.StartsWith(".AspNetCore.Correlation.", StringComparison.Ordinal)
            && c.Contains("samesite=lax", StringComparison.OrdinalIgnoreCase)
            && c.Contains("path=/hangfire/signin-oidc", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Admin_bearer_token_does_not_open_the_dashboard()
    {
        using var client = NoRedirectClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestJwt.Create("root", ["user", "admin"]));

        var response = await client.GetAsync(DashboardUri, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location!.ToString().Should().StartWith(LorevaultApiFactory.KeycloakAuthorizeEndpoint);
    }

    [Fact]
    public async Task User_without_admin_role_gets_403()
    {
        using var client = ClientWithDashboardCookie("bob", [RealmRoles.User]);

        var response = await client.GetAsync(DashboardUri, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin_cookie_opens_the_dashboard()
    {
        using var client = ClientWithDashboardCookie("root", [RealmRoles.User, RealmRoles.Admin]);

        var response = await client.GetAsync(DashboardUri, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        html.Should().Contain("Lorevault jobs");
    }

    [Fact]
    public async Task Tampered_cookie_is_treated_as_anonymous()
    {
        using var client = NoRedirectClient();
        client.DefaultRequestHeaders.Add("Cookie", $"{HangfireDashboardEndpoints.CookieName}=not-a-valid-ticket");

        var response = await client.GetAsync(DashboardUri, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
    }

    [Fact]
    public async Task Dashboard_cookie_does_not_authenticate_api_endpoints()
    {
        using var client = ClientWithDashboardCookie("root", [RealmRoles.User, RealmRoles.Admin]);

        var response = await client.GetAsync(new Uri("/api/me", UriKind.Relative), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private HttpClient NoRedirectClient() =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false });

    /// <summary>
    /// Builds the cookie the OIDC callback would issue: a principal shaped like the id token
    /// (realm_access projected to role claims), protected with the host's own ticket format.
    /// </summary>
    private HttpClient ClientWithDashboardCookie(string userName, IReadOnlyList<string> roles)
    {
        var realmAccess = $$"""{"roles":[{{string.Join(',', roles.Select(r => $"\"{r}\""))}}]}""";
        var identity = new ClaimsIdentity(
            [new Claim("preferred_username", userName), new Claim(KeycloakRealmRoles.RealmAccessClaim, realmAccess)],
            HangfireDashboardEndpoints.OidcScheme,
            "preferred_username",
            KeycloakRealmRoles.RoleClaimType);
        var principal = KeycloakRealmRoles.WithRoleClaims(new ClaimsPrincipal(identity));

        var cookieOptions = factory.Services
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(HangfireDashboardEndpoints.CookieScheme);
        var ticket = new AuthenticationTicket(principal, HangfireDashboardEndpoints.CookieScheme);
        var value = cookieOptions.TicketDataFormat.Protect(ticket);

        var client = NoRedirectClient();
        client.DefaultRequestHeaders.Add("Cookie", $"{HangfireDashboardEndpoints.CookieName}={value}");
        return client;
    }
}
