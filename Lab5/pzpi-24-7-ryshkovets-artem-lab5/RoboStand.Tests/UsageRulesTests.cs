using RoboStand.Core;

namespace RoboStand.Tests;

public sealed class UsageRulesTests
{
    private static readonly DateTime Day = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Quota_counts_both_days_and_ignores_cancelled()
    {
        Reservation[] existing =
        [
            new Reservation { StartUtc = Day.AddHours(8), EndUtc = Day.AddHours(9) },
            new Reservation { StartUtc = Day.AddHours(10), EndUtc = Day.AddHours(11) },
            new Reservation { StartUtc = Day.AddDays(1), EndUtc = Day.AddDays(1).AddHours(1),
                Status = ReservationStatuses.Cancelled }
        ];
        Assert.False(UsageRules.FitsDailyQuota(existing, Day.AddHours(23.5), Day.AddDays(1).AddMinutes(30), 120));
        Assert.True(UsageRules.FitsDailyQuota(existing, Day.AddDays(1), Day.AddDays(1).AddHours(1), 120));
        Assert.True(UsageRules.FitsDailyQuota(existing[..1], Day.AddHours(23.5), Day.AddDays(1).AddMinutes(30), 120));
    }

    [Fact]
    public void Exact_boundary_and_fractional_minutes_are_checked()
    {
        Reservation[] existing = [new Reservation { StartUtc = Day, EndUtc = Day.AddMinutes(59).AddSeconds(30) }];
        Assert.True(UsageRules.FitsDailyQuota(existing, Day.AddHours(2), Day.AddHours(2).AddMinutes(60), 120));
        Assert.False(UsageRules.FitsDailyQuota(existing, Day.AddHours(2), Day.AddHours(2).AddMinutes(1), 60));
        Assert.Equal(30m, UsageRules.MinutesWithin(Day.AddMinutes(-30), Day.AddMinutes(30), Day, Day.AddDays(1)));
        Assert.Equal(50m, UsageRules.Percentage(1, 2));
        Assert.Null(UsageRules.Percentage(0, 0));
    }
}
