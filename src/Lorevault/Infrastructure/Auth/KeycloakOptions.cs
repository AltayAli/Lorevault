using System.ComponentModel.DataAnnotations;

namespace Lorevault.Infrastructure.Auth;

internal sealed class KeycloakOptions : IValidatableObject
{
    public const string SectionName = "Keycloak";

    /// <summary>Realm URL the API uses to fetch OIDC metadata/JWKS (internal docker URL).</summary>
    [Required]
    public Uri Authority { get; init; } = null!;

    /// <summary>Issuer stamped into tokens (browser-facing URL). Defaults to <see cref="Authority"/>.</summary>
    public Uri? PublicIssuer { get; init; }

    [Required(AllowEmptyStrings = false)]
    public string Audience { get; init; } = string.Empty;

    /// <summary>Plain HTTP metadata is only acceptable for the local docker stack.</summary>
    public bool RequireHttpsMetadata { get; init; } = true;

    public string ValidIssuer => (PublicIssuer ?? Authority).ToString().TrimEnd('/');

    /// <summary>
    /// JwtBearer only checks the Authority scheme lazily (first authenticated request → 500),
    /// so the same rules are enforced here to fail at startup instead.
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Authority is null)
        {
            yield break; // reported by [Required]
        }

        if (!IsHttpUrl(Authority))
        {
            yield return new ValidationResult("Authority must be an absolute http(s) URL.", [nameof(Authority)]);
        }
        else if (RequireHttpsMetadata && Authority.Scheme != Uri.UriSchemeHttps)
        {
            yield return new ValidationResult(
                "Authority uses http but RequireHttpsMetadata is true. Use https or set Keycloak:RequireHttpsMetadata=false (local stack only).",
                [nameof(Authority), nameof(RequireHttpsMetadata)]);
        }

        if (PublicIssuer is not null && !IsHttpUrl(PublicIssuer))
        {
            yield return new ValidationResult("PublicIssuer must be an absolute http(s) URL.", [nameof(PublicIssuer)]);
        }
    }

    private static bool IsHttpUrl(Uri uri) =>
        uri.IsAbsoluteUri && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
