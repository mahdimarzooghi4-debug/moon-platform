namespace Moon.Platform.Api.Modules.StartupRegistration;

public sealed record StartupRejectionReason(string Code, string Label, string SmsLabel);

public static class StartupRejectionReasons
{
    // Product-owner approved options. SMS labels are fixed, not truncated free text.
    public const string SmsTemplateId = "913751";
    public const string SmsParameter = "reason";
    public static IReadOnlyList<StartupRejectionReason> All { get; } = Array.AsReadOnly(new StartupRejectionReason[]
    {
        new("OUTSIDE_MISSION", "فعالیت خارج از حوزه مأموریت آینه", "خارج از مأموریت آینه"),
        new("NO_PROTOTYPE", "نداشتن محصول یا نمونه اولیه", "نبود محصول یا نمونه اولیه"),
        new("NO_TEAM", "نداشتن تیم اجرایی مناسب", "نداشتن تیم اجرایی مناسب"),
        new("UNCLEAR_BUSINESS_MODEL", "مشخص نبودن مدل کسب‌وکار", "نامشخص بودن مدل کسب‌وکار"),
        new("NO_INNOVATION", "نداشتن جنبه نوآورانه", "نداشتن جنبه نوآورانه"),
        new("INSUFFICIENT_DOCUMENTS", "ناکافی بودن مستندات", "ناکافی بودن مستندات"),
        new("DUPLICATE_APPLICATION", "تکراری بودن درخواست", "تکراری بودن درخواست"),
    });

    public static StartupRejectionReason? FromCode(string? code) =>
        All.SingleOrDefault(x => string.Equals(x.Code, code, StringComparison.Ordinal));

    public static StartupRejectionReason? FromLabel(string? label) =>
        All.SingleOrDefault(x => string.Equals(x.Label, label, StringComparison.Ordinal));
}
