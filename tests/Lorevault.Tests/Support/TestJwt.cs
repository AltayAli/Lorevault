using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Lorevault.Tests.Support;

/// <summary>Issues Keycloak-shaped tokens signed with an in-memory RSA key the test host trusts.</summary>
internal static class TestJwt
{
    public const string Issuer = "http://localhost:8180/realms/lorevault";
    public const string Audience = "lorevault-api";

    public static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "test-key" };

    public static string Create(
        string userName = "alice",
        IReadOnlyList<string>? realmRoles = null,
        string issuer = Issuer,
        string audience = Audience,
        SecurityKey? signingKey = null,
        DateTime? expires = null)
    {
        var now = DateTime.UtcNow;
        var claims = new Dictionary<string, object>
        {
            ["sub"] = $"sub-{userName}",
            ["preferred_username"] = userName,
            ["email"] = $"{userName}@example.test",
            ["realm_access"] = new Dictionary<string, object> { ["roles"] = realmRoles ?? ["user"] },
        };

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = now.AddMinutes(-1),
            NotBefore = now.AddMinutes(-1),
            Expires = expires ?? now.AddMinutes(5),
            Claims = claims,
            SigningCredentials = new SigningCredentials(signingKey ?? SigningKey, SecurityAlgorithms.RsaSha256),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
