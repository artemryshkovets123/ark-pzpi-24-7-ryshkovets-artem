using RoboStand.Core;

namespace RoboStand.Tests;

public sealed class BookingRulesTests
{
    [Theory]
    [InlineData(1, true)]
    [InlineData(30, true)]
    [InlineData(60, true)]
    [InlineData(0, false)]
    [InlineData(61, false)]
    [InlineData(-5, false)]
    public void Interval_duration_is_checked(int minutes, bool expected)
    {
        DateTime start = new(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        Assert.Equal(expected, BookingRules.IsValidInterval(start, start.AddMinutes(minutes)));
    }

    [Fact]
    public void Adjacent_intervals_do_not_overlap()
    {
        DateTime start = new(2030, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        Assert.False(BookingRules.Overlaps(start, start.AddMinutes(30),
            start.AddMinutes(30), start.AddMinutes(60)));
        Assert.True(BookingRules.Overlaps(start, start.AddMinutes(30),
            start.AddMinutes(29), start.AddMinutes(60)));
    }

    [Fact]
    public void Valid_duration_can_start_between_minute_marks()
    {
        DateTime start = new(2030, 1, 1, 12, 0, 30, DateTimeKind.Utc);

        Assert.True(BookingRules.IsValidInterval(start, start.AddMinutes(30)));
    }
}
