using System.Security.Claims;
using Lorevault.Infrastructure.Auth;

namespace Lorevault.Tests.Unit;

public sealed class KeycloakRealmRolesTests
{
    private static ClaimsPrincipal PrincipalWith(params Claim[] claims) =>
        new(new ClaimsIdentity(claims, "jwt", "preferred_username", ClaimTypes.Role));

    private static Claim RealmAccess(string json) => new(KeycloakRealmRoles.RealmAccessClaim, json, "JSON");

    [Fact]
    public void Extract_reads_roles_from_the_realm_access_json()
    {
        var principal = PrincipalWith(RealmAccess("""{"roles":["user","admin","user"]}"""));

        KeycloakRealmRoles.Extract(principal).Should().Equal("user", "admin");
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""["user"]""")]
    [InlineData("""{"roles":"user"}""")]
    [InlineData("""{"other":["user"]}""")]
    [InlineData("""{"roles":[1, null, ""]}""")]
    public void Extract_returns_no_roles_for_malformed_claims(string json)
    {
        KeycloakRealmRoles.Extract(PrincipalWith(RealmAccess(json))).Should().BeEmpty();
    }

    [Fact]
    public void Extract_ignores_client_roles()
    {
        var principal = PrincipalWith(new Claim("resource_access", """{"account":{"roles":["manage-account"]}}""", "JSON"));

        KeycloakRealmRoles.Extract(principal).Should().BeEmpty();
    }

    [Fact]
    public void WithRoleClaims_adds_a_role_identity_without_touching_the_original()
    {
        var original = PrincipalWith(new Claim("preferred_username", "alice"), RealmAccess("""{"roles":["user"]}"""));
        var originalClaimCount = original.Claims.Count();

        var result = KeycloakRealmRoles.WithRoleClaims(original);

        result.Should().NotBeSameAs(original);
        result.IsInRole("user").Should().BeTrue();
        result.IsInRole("admin").Should().BeFalse();
        result.Identity!.Name.Should().Be("alice");
        original.Claims.Should().HaveCount(originalClaimCount);
        original.IsInRole("user").Should().BeFalse();
    }

    [Fact]
    public void WithRoleClaims_returns_the_same_principal_when_there_are_no_roles()
    {
        var original = PrincipalWith(new Claim("preferred_username", "alice"));

        KeycloakRealmRoles.WithRoleClaims(original).Should().BeSameAs(original);
    }
}
