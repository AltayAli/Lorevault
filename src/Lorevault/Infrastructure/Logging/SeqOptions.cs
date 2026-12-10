using System.ComponentModel.DataAnnotations;

namespace Lorevault.Infrastructure.Logging;

internal sealed class SeqOptions : IValidatableObject
{
    public const string SectionName = "Seq";

    /// <summary>Optional: no Seq sink when empty (tests, CI).</summary>
    public Uri? ServerUrl { get; init; }

    public string? ApiKey { get; init; }

    /// <summary>
    /// A scheme-less value such as <c>seq:80</c> parses as a URI with scheme "seq";
    /// the sink would then drop every event silently, so reject it at startup.
    /// </summary>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (ServerUrl is not null
            && !(ServerUrl.IsAbsoluteUri && (ServerUrl.Scheme == Uri.UriSchemeHttp || ServerUrl.Scheme == Uri.UriSchemeHttps)))
        {
            yield return new ValidationResult("ServerUrl must be an absolute http(s) URL, e.g. http://seq:80.", [nameof(ServerUrl)]);
        }
    }
}
