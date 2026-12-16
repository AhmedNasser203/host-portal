using LeaveRequests.Api.Domain;

namespace HostPortal.UnitTests;

public sealed class LeaveCalendarTests
{
    private static readonly DayOfWeek[] FridaySaturday = [DayOfWeek.Friday, DayOfWeek.Saturday];

    [Theory]
    [InlineData("2026-12-20", "2026-12-24", 5)] // Sunday to Thursday
    [InlineData("2026-12-20", "2026-12-26", 5)] // the weekend in the middle is not counted
    [InlineData("2026-12-25", "2026-12-26", 0)] // Friday and Saturday only
    [InlineData("2026-12-27", "2026-12-27", 1)] // one working day
    public void Counts_working_days_with_both_ends_included(string from, string to, int expected) =>
        Assert.Equal(expected, LeaveCalendar.WorkingDays(DateOnly.Parse(from), DateOnly.Parse(to), FridaySaturday));

    [Fact]
    public void The_weekend_comes_from_settings()
    {
        var saturdaySunday = new[] { DayOfWeek.Saturday, DayOfWeek.Sunday };
        Assert.Equal(5, LeaveCalendar.WorkingDays(new DateOnly(2026, 12, 21), new DateOnly(2026, 12, 27), saturdaySunday));
    }
}
