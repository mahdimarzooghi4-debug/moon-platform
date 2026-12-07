using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record TaxCertificateNumberingPolicy(string Prefix, long Start, string AuthorizationReference);

// The configured namespace and first serial must be assigned by the authorized
// issuing organization. No default namespace or official sequence is invented.
public static class TaxCertificateNumbering
{
    public static TaxCertificateNumberingPolicy? FromConfiguration(IConfiguration configuration, Guid organizationId)
    {
        if (!configuration.GetValue<bool>("TaxCertificates:AutomaticLetterNumberingEnabled")
            || !Guid.TryParse(configuration["TaxCertificates:AutomaticLetterNumberOrganizationId"], out var authorizedOrganization)
            || authorizedOrganization == Guid.Empty || authorizedOrganization != organizationId) return null;
        var prefix = configuration["TaxCertificates:AutomaticLetterNumberPrefix"];
        var reference = configuration["TaxCertificates:AutomaticLetterNumberAuthorizationReference"];
        if (prefix is not { Length: > 0 and <= 40 }
            || !prefix.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            || reference is not { Length: > 0 and <= 120 }
            || string.IsNullOrWhiteSpace(reference) || reference.Any(char.IsControl)
            || !long.TryParse(configuration["TaxCertificates:AutomaticLetterNumberStart"], NumberStyles.None,
                CultureInfo.InvariantCulture, out var start) || start <= 0)
            return null;
        return new(prefix.ToUpperInvariant(), start, reference);
    }

    // existingNumbers are normalized by the issuance endpoint under its transaction lock.
    // Include historical externally assigned numbers so a serial cannot be reused.
    public static string? Next(TaxCertificateNumberingPolicy policy, IEnumerable<string> existingNumbers)
    {
        var stem = policy.Prefix + "-";
        var serial = policy.Start;
        foreach (var number in existingNumbers)
        {
            if (!number.StartsWith(stem, StringComparison.Ordinal)) continue;
            if (!long.TryParse(number.AsSpan(stem.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var previous)
                || previous < serial) continue;
            if (previous == long.MaxValue) return null;
            serial = previous + 1;
        }
        return stem + serial.ToString("D8", CultureInfo.InvariantCulture);
    }
}
