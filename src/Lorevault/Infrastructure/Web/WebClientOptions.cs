using System.ComponentModel.DataAnnotations;

namespace Lorevault.Infrastructure.Web;

internal sealed class WebClientOptions : IValidatableObject
{
    public const string SectionName = "WebClient";

    /// <summary>Browser origins of the Angular SPA, e.g. <c>http://localhost:4200</c>.</summary>
    public string[] AllowedOrigins { get; init; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AllowedOrigins.Length == 0)
        {
            yield return new ValidationResult("At least one origin is required.", [nameof(AllowedOrigins)]);
        }

        foreach (var origin in AllowedOrigins.Where(o => !IsOrigin(o)))
        {
            yield return new ValidationResult(
                $"'{origin}' is not an origin (scheme://host[:port], no path or trailing slash).", [nameof(AllowedOrigins)]);
        }
    }

    internal static bool IsOrigin(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && string.Equals(uri.GetLeftPart(UriPartial.Authority), value, StringComparison.OrdinalIgnoreCase);
}
