using System.Security.Claims;
using System.Text.Json;

namespace Lorevault.Infrastructure.Auth;

/// <summary>
/// Keycloak puts realm roles in a nested JSON claim: <c>"realm_access": { "roles": [..] }</c>.
/// ASP.NET Core role checks need one flat role claim per role, so they are projected here.
/// </summary>
internal static class KeycloakRealmRoles
{
    public const string RealmAccessClaim = "realm_access";
    public const string RoleClaimType = ClaimTypes.Role;
    public const string IdentityAuthenticationType = "keycloak-realm-roles";

    public static IReadOnlyList<string> Extract(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var roles = new List<string>();
        foreach (var claim in principal.FindAll(RealmAccessClaim))
        {
            roles.AddRange(ParseRoles(claim.Value));
        }

        return roles.Distinct(StringComparer.Ordinal).ToArray();
    }

    /// <summary>
    /// Returns a principal that carries an extra identity with one role claim per realm role.
    /// The original identities are left untouched.
    /// </summary>
    public static ClaimsPrincipal WithRoleClaims(ClaimsPrincipal principal)
    {
        var roles = Extract(principal);
        if (roles.Count == 0)
        {
            return principal;
        }

        var roleIdentity = new ClaimsIdentity(
            roles.Select(role => new Claim(RoleClaimType, role)),
            IdentityAuthenticationType,
            nameType: null,
            roleType: RoleClaimType);

        var result = new ClaimsPrincipal(principal.Identities);
        result.AddIdentity(roleIdentity);
        return result;
    }

    private static string[] ParseRoles(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("roles", out var rolesElement)
                || rolesElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return rolesElement.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()!)
                .Where(role => role.Length > 0)
                .ToArray();
        }
        catch (JsonException)
        {
            // Malformed claim → no roles. The token signature was valid, so this is a
            // Keycloak mapper misconfiguration, not an attack; the user simply gets 403.
            return [];
        }
    }
}
