using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record ProposedStageTerms(int Number, string Title, string ProposedStart, string ProposedEnd,
    string Deliverable, string Indicator, string TargetAndUnit, string MeasurementMethod,
    string BudgetRial, string ProposedPaymentRial, string ProposedPaymentTerms, string? RequiredEvidence = null);

// v1 fingerprint covers the exact version and all persisted proposal properties.
// Property names are sorted ordinally, arrays retain order. This is an evidence
// identity, not an approval, signature or verification of financial terms.
public static class ProjectPlanFingerprint
{
    public static string Compute(ProjectVersion version)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("format", "moon.project-plan.v1");
            writer.WriteString("projectId", version.ProjectId);
            writer.WriteString("versionId", version.Id);
            writer.WriteNumber("versionNumber", version.VersionNumber);
            writer.WriteString("title", version.Title);
            writer.WriteString("description", version.Description);
            if (version.FundingTargetMinor is long amount) writer.WriteNumber("fundingTargetMinor", amount);
            else writer.WriteNull("fundingTargetMinor");
            writer.WriteString("fundingTargetCurrency", version.FundingTargetCurrency);
            // Preserve the historical v1 fingerprint for versions without a cover.
            if (version.CoverImageDigest is not null) writer.WriteString("coverImageDigest", version.CoverImageDigest);
            writer.WritePropertyName("proposal");
            if (version.ProposalDataJson is null) writer.WriteNullValue();
            else
            {
                using var json = JsonDocument.Parse(version.ProposalDataJson);
                WriteCanonical(writer, json.RootElement);
            }
            writer.WriteEndObject();
        }
        return Convert.ToHexString(SHA256.HashData(buffer.WrittenSpan)).ToLowerInvariant();
    }

    private static void WriteCanonical(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(property.Name);
                    WriteCanonical(writer, property.Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray()) WriteCanonical(writer, item);
                writer.WriteEndArray();
                break;
            default:
                value.WriteTo(writer);
                break;
        }
    }
}
