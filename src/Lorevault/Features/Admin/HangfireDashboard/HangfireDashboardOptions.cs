using System.ComponentModel.DataAnnotations;

namespace Lorevault.Features.Admin.HangfireDashboard;

/// <summary>
/// Confidential Keycloak client the dashboard logs in with (bound from the <c>Keycloak</c> section:
/// <c>Keycloak__HangfireClientId</c> / <c>Keycloak__HangfireClientSecret</c>; secret from <c>.env</c>).
/// </summary>
internal sealed class HangfireDashboardOptions : IValidatableObject
{
    /// <summary>Prefix of the placeholder values in <c>.env.example</c>.</summary>
    public const string PlaceholderPrefix = "change-me";

    private const int MinSecretLength = 16;

    [Required(AllowEmptyStrings = false)]
    public string HangfireClientId { get; init; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    [MinLength(MinSecretLength)]
    public string HangfireClientSecret { get; init; } = string.Empty;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (HangfireClientSecret.StartsWith(PlaceholderPrefix, StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult(
                "HangfireClientSecret is still the .env.example placeholder; set LOREVAULT_HANGFIRE_CLIENT_SECRET in .env.",
                [nameof(HangfireClientSecret)]);
        }
    }
}
