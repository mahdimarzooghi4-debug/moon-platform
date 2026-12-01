using System.Globalization;
using System.Text.Json;

namespace Moon.Platform.Api.Modules.Projects;

// Structural completeness only. It does not assess the quality of the plan,
// set a payment policy, approve it, or prove coordination with Aineh.
public sealed record ReviewPlanField(string Label, string? Value);
public sealed record ReviewPlanRow(int Number, IReadOnlyList<ReviewPlanField> Fields);
public sealed record ReviewPlanSection(string Title, IReadOnlyList<ReviewPlanField> Fields, IReadOnlyList<ReviewPlanRow> Rows);
public sealed record SubmittedPlanReview(Guid VersionId, int VersionNumber, bool StructurallyComplete,
    string? ValidationMessage, IReadOnlyList<ReviewPlanSection> Sections, string? PlanDigest = null,
    IReadOnlyList<ProposedStageTerms>? Stages = null, bool StageEvidenceRequirementsComplete = false);

public static class CompleteProjectPlan
{
    public const string StageEvidenceField = "شواهد و مستندات موردنیاز فاز";
    private static readonly string[] PhaseFields =
    [
        "عنوان فاز", "تاریخ شروع", "تاریخ پایان", "خروجی قابل تحویل فاز",
        "شاخص فاز", "هدف و واحد شاخص فاز", "روش سنجش فاز",
        "بودجه فاز (تومان)", "پرداخت فاز (تومان)", "زمان و شرایط پرداخت فاز"
    ];

    public static string? Validate(ProjectVersion version)
    {
        if (string.IsNullOrWhiteSpace(version.ProposalDataJson))
            return "طرح اجرایی و مالی ثبت نشده است.";
        try
        {
            using var doc = JsonDocument.Parse(version.ProposalDataJson);
            var root = doc.RootElement;
            if (!Property(root, "planSchemaVersion", out var schema) || schema.ValueKind != JsonValueKind.Number
                || !schema.TryGetInt32(out var number) || number is not (1 or 2)
                || !Property(root, "steps", out var steps))
                return "نسخه ساختار طرح کامل نیست؛ پیش‌نویس را در فرم جدید تکمیل کنید.";
            // Version 2 is strict about ambiguous duplicate JSON keys.
            if (number == 2 && HasDuplicateProperties(root))
                return "ساختار طرح دارای کلیدهای تکراری است.";
            if (!Property(steps, "1", out var basic) || !Property(steps, "2", out var execution)
                || !Property(steps, "3", out var finance))
                return "اطلاعات پایه، برنامه اجرا و بودجه را تکمیل کنید.";
            foreach (var field in new[] { "عنوان پروژه", "مسئله مشخص", "جامعه هدف" })
                if (!Single(basic, field, out _)) return $"اطلاعات پایه: {field} را تکمیل کنید.";
            if (!Single(execution, "راهکار اجرایی", out _))
                return "راهکار اجرایی را تکمیل کنید.";
            var phaseCount = -1;
            foreach (var field in PhaseFields)
            {
                if (!Strings(execution, field, out var values) || values.Length == 0
                    || (phaseCount >= 0 && values.Length != phaseCount))
                    return $"اطلاعات همه فازها را کامل کنید: {field}.";
                phaseCount = values.Length;
                if (field is "بودجه فاز (تومان)" or "پرداخت فاز (تومان)")
                    if (values.Any(x => !TryRial(x, out _))) return $"مبلغ نامعتبر: {field}.";
            }
            if (number == 2 && (!Strings(execution, StageEvidenceField, out var requirements)
                || requirements.Length != phaseCount))
                return "شواهد و مستندات موردنیاز هر فاز را جداگانه مشخص کنید.";
            if (!Single(finance, "بودجه کل پروژه (تومان)", out var total) || !TryRial(total, out var rial)
                || rial <= 0 || version.FundingTargetMinor != rial || version.FundingTargetCurrency != "IRR")
                return "بودجه کل پروژه و هدف مالی ثبت‌شده باید یکسان و معتبر باشند.";
            if (!Single(finance, "شرایط پیش‌پرداخت پروژه", out _))
                return "شرایط پیش‌پرداخت یا نبود آن را صریحاً ثبت کنید.";
            return null;
        }
        catch (JsonException)
        {
            return "ساختار طرح ثبت‌شده معتبر نیست.";
        }
    }

    // Current write admission is stricter than historical replay. Never
    // reinterpret a v1 plan as containing approved stage evidence.
    public static string? ValidateForSubmission(ProjectVersion version)
    {
        var error = Validate(version);
        if (error is not null) return error;
        using var doc = JsonDocument.Parse(version.ProposalDataJson!);
        return doc.RootElement.GetProperty("planSchemaVersion").GetInt32() == 2
            ? null : "طرح را در ساختار جدید تکمیل و شواهد و مستندات موردنیاز هر فاز را مشخص کنید.";
    }

    // Allowlisted presentation of the submitted version only. Never expose the
    // arbitrary proposal JSON, private attachments or unknown properties.
    public static SubmittedPlanReview BuildReview(ProjectVersion version)
    {
        var error = Validate(version);
        if (error is not null)
            return new(version.Id, version.VersionNumber, false, error, []);
        using var doc = JsonDocument.Parse(version.ProposalDataJson!);
        var steps = doc.RootElement.GetProperty("steps");
        var basic = steps.GetProperty("1");
        var execution = steps.GetProperty("2");
        var finance = steps.GetProperty("3");
        Property(steps, "4", out var reporting);

        var schemaVersion = doc.RootElement.GetProperty("planSchemaVersion").GetInt32();
        // Version 1 never establishes stage-specific evidence, even if an
        // unrecognized extra property happens to use this label.
        var stageRows = Rows(execution, PhaseFields).Select(row => new ReviewPlanRow(row.Number,
            row.Fields.Append(new ReviewPlanField(StageEvidenceField,
                schemaVersion == 2 && Strings(execution, StageEvidenceField, out var requirements)
                    ? requirements[row.Number - 1] : null)).ToArray())).ToArray();
        var stages = stageRows.Select(row =>
        {
            // Validate() already requires all phase cells and exact valid amounts.
            string Value(int index) => row.Fields[index].Value!;
            if (!TryRial(Value(7), out var budget) || !TryRial(Value(8), out var payment))
                throw new InvalidOperationException("Validated phase amount could not be reproduced.");
            return new ProposedStageTerms(row.Number, Value(0), Value(1), Value(2), Value(3),
                Value(4), Value(5), Value(6), budget.ToString(CultureInfo.InvariantCulture),
                payment.ToString(CultureInfo.InvariantCulture), Value(9), row.Fields[10].Value);
        }).ToArray();
        return new(version.Id, version.VersionNumber, true, null,
        [
            new("اطلاعات پایه", Fields(basic, ["عنوان پروژه", "حوزه اثر اجتماعی", "موقعیت / منطقه اجرا", "جامعه هدف", "مسئله مشخص"]), []),
            new("راهکار و مراحل اجرا", Fields(execution, ["راهکار اجرایی"]), stageRows),
            new("بودجه و شرایط پرداخت پیشنهادی", Fields(finance, ["بودجه کل پروژه (تومان)", "توضیح بودجه", "شرایط پیش‌پرداخت پروژه"]), []),
            new("شاخص‌های تکمیلی پروژه", [], Rows(finance, ["عنوان شاخص", "مقدار هدف", "واحد سنجش", "روش سنجش"])),
            new("ردیف‌های هزینه ثبت‌شده", [], Rows(finance, ["شرح هزینه", "مرحله مرتبط", "مبلغ (تومان)"])),
            new("ریسک و برنامه گزارش‌دهی", Fields(reporting, ["ریسک‌های اصلی و راهکار کاهش", "زمان ارسال گزارش", "نوع مستندات"]), [])
        ], ProjectPlanFingerprint.Compute(version), stages, schemaVersion == 2);
    }

    private static bool HasDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
                if (!names.Add(property.Name) || HasDuplicateProperties(property.Value)) return true;
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray())
                if (HasDuplicateProperties(item)) return true;
        return false;
    }

    private static ReviewPlanField[] Fields(JsonElement source, string[] labels) =>
        labels.Select(label => new ReviewPlanField(label, Single(source, label, out var value) ? value : null)).ToArray();

    // Keep original positional alignment, including missing optional cells;
    // never shift entries or fill unknown values with a fabricated amount.
    private static ReviewPlanRow[] Rows(JsonElement source, string[] labels)
    {
        var columns = labels.Select(label =>
        {
            if (!Property(source, label, out var items) || items.ValueKind != JsonValueKind.Array)
                return Array.Empty<string?>();
            return items.EnumerateArray().Select(item =>
                item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString())
                    ? item.GetString()!.Trim() : null).ToArray();
        }).ToArray();
        var count = columns.Max(x => x.Length);
        return Enumerable.Range(0, count)
            .Select(index => new ReviewPlanRow(index + 1, labels.Select((label, column) =>
                new ReviewPlanField(label, index < columns[column].Length ? columns[column][index] : null)).ToArray()))
            .Where(row => row.Fields.Any(field => field.Value is not null)).ToArray();
    }

    private static bool Property(JsonElement value, string name, out JsonElement result)
    {
        result = default;
        return value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out result);
    }

    private static bool Strings(JsonElement value, string name, out string[] result)
    {
        result = [];
        if (!Property(value, name, out var items) || items.ValueKind != JsonValueKind.Array) return false;
        var list = new List<string>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(item.GetString())) return false;
            list.Add(item.GetString()!.Trim());
        }
        result = list.ToArray();
        return true;
    }

    private static bool Single(JsonElement value, string name, out string result)
    {
        result = "";
        if (!Strings(value, name, out var values) || values.Length != 1) return false;
        result = values[0];
        return true;
    }

    private static bool TryRial(string toman, out long rial)
    {
        rial = 0;
        var digits = new System.Text.StringBuilder();
        foreach (var c in toman)
        {
            if (c is ',' or '٬' || char.IsWhiteSpace(c)) continue;
            if (c is >= '۰' and <= '۹') digits.Append((char)('0' + c - '۰'));
            else if (c is >= '٠' and <= '٩') digits.Append((char)('0' + c - '٠'));
            else if (c is >= '0' and <= '9') digits.Append(c);
            else return false;
        }
        if (!long.TryParse(digits.ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var amount)
            || amount > 900719925474099L) return false; // existing JS exact integer boundary for IRR
        rial = amount * 10;
        return true;
    }
}
