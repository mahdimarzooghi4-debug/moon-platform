using System.Globalization;
using Moon.Platform.Api.Modules.Funding;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class FundingCalendarTests
{
    [Theory]
    [InlineData(1405, 6, 31, 1405, 7, 30)]
    [InlineData(1405, 1, 31, 1405, 2, 31)]
    [InlineData(1404, 12, 29, 1405, 1, 29)]
    public void PreservesTehranWallTimeAndClampsToTheLastAvailableDay(
        int year, int month, int day, int expectedYear, int expectedMonth, int expectedDay)
    {
        var calendar = new PersianCalendar();
        var offset = TimeSpan.FromMinutes(210);
        var published = new DateTimeOffset(calendar.ToDateTime(year, month, day, 0, 15, 0, 0), offset);
        var expected = new DateTimeOffset(calendar.ToDateTime(expectedYear, expectedMonth, expectedDay, 0, 15, 0, 0), offset);

        var deadline = FundingCalendar.ClosesAtUtc(published.ToUniversalTime());

        Assert.Equal(expected.ToUniversalTime(), deadline);
        Assert.Equal(TimeSpan.Zero, deadline.Offset);
    }
}
