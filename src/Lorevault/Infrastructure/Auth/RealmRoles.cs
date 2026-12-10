namespace Lorevault.Infrastructure.Auth;

/// <summary>Keycloak realm roles (see docker/keycloak/lorevault-realm.json).</summary>
internal static class RealmRoles
{
    public const string User = "user";
    public const string Admin = "admin";
}
