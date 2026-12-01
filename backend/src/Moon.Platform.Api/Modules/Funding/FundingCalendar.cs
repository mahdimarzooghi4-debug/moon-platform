using System.Globalization;

namespace Moon.Platform.Api.Modules.Funding;

public static class FundingCalendar
{
    private static readonly TimeZoneInfo Tehran = TimeZoneInfo.FindSystemTimeZoneById("Asia/Tehran");

    public static DateTimeOffset ClosesAtUtc(DateTimeOffset publishedAt)
    {
        var localPublication = TimeZoneInfo.ConvertTime(publishedAt, Tehran).DateTime;
        // PersianCalendar.AddMonths clamps to the last day when the target month is shorter.
        var localDeadline = new PersianCalendar().AddMonths(localPublication, 1);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(localDeadline, Tehran));
    }
}
