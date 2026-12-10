using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Lorevault.Features.Account;
using Lorevault.Infrastructure.Auth;
using Lorevault.Tests.Support;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;

namespace Lorevault.Tests.Integration;

[Collection(ApiTestGroup.Name)]
public sealed class AuthTests(LorevaultApiFactory factory)
{
    private static readonly Uri MeUri = new("/api/me", UriKind.Relative);

    [Fact]
    public async Task Me_returns_401_without_a_token()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync(MeUri, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Me_returns_the_user_and_realm_roles_for_a_valid_token()
    {
        using var client = ClientWith(TestJwt.Create("alice", ["user", "admin", "offline_access"]));

        var me = await client.GetFromJsonAsync<MeResponse>(MeUri, TestContext.Current.CancellationToken);

        me.Should().NotBeNull();
        me!.UserName.Should().Be("alice");
        me.UserId.Should().Be("sub-alice");
        me.Email.Should().Be("alice@example.test");
        me.Roles.Should().BeEquivalentTo("user", "admin", "offline_access");
    }

    [Fact]
    public async Task Me_returns_403_when_the_user_role_is_missing()
    {
        using var client = ClientWith(TestJwt.Create("bob", ["offline_access"]));

        var response = await client.GetAsync(MeUri, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    public static TheoryData<string, string> InvalidTokens()
    {
        using var otherRsa = RSA.Create(2048);
        return new TheoryData<string, string>
        {
            { "wrong issuer", TestJwt.Create(issuer: "http://evil.test/realms/lorevault") },
            { "wrong audience", TestJwt.Create(audience: "account") },
            { "expired", TestJwt.Create(expires: DateTime.UtcNow.AddMinutes(-5)) },
            { "foreign signing key", TestJwt.Create(signingKey: new RsaSecurityKey(otherRsa.ExportParameters(true)) { KeyId = "test-key" }) },
            { "garbage", "not-a-jwt" },
        };
    }

    [Theory]
    [MemberData(nameof(InvalidTokens))]
    public async Task Me_returns_401_for_an_invalid_token(string reason, string token)
    {
        using var client = ClientWith(token);

        var response = await client.GetAsync(MeUri, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, reason);
    }

    [Theory]
    [InlineData(new[] { "user" }, false)]
    [InlineData(new[] { "user", "admin" }, true)]
    public async Task AdminPolicy_requires_the_admin_realm_role(string[] roles, bool expected)
    {
        var authorization = factory.Services.GetRequiredService<IAuthorizationService>();
        var identity = new ClaimsIdentity(
            roles.Select(r => new Claim(KeycloakRealmRoles.RoleClaimType, r)),
            authenticationType: "test",
            nameType: null,
            roleType: KeycloakRealmRoles.RoleClaimType);

        var result = await authorization.AuthorizeAsync(new ClaimsPrincipal(identity), AuthPolicies.Admin);

        result.Succeeded.Should().Be(expected);
    }

    private HttpClient ClientWith(string token)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }
}
