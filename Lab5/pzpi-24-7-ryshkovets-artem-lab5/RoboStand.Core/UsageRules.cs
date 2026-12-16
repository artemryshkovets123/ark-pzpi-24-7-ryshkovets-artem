namespace RoboStand.Core;

public static class UsageRules
{
    public static decimal MinutesWithin(DateTime start, DateTime end, DateTime from, DateTime to)
    {
        return (decimal)TicksWithin(start, end, from, to) / TimeSpan.TicksPerMinute;
    }

    private static long TicksWithin(DateTime start, DateTime end, DateTime from, DateTime to)
    {
        DateTime left = start > from ? start : from;
        DateTime right = end < to ? end : to;
        return right > left ? (right - left).Ticks : 0L;
    }

    public static bool FitsDailyQuota(IEnumerable<Reservation> reservations, DateTime start,
        DateTime end, int quota)
    {
        if (!BookingRules.IsValidInterval(start, end) || quota <= 0)
        {
            return false;
        }

        for (DateTime day = start.Date; day < end; day = day.AddDays(1))
        {
            DateTime next = day.AddDays(1);
            long used = reservations.Where(item => item.Status == ReservationStatuses.Active)
                .Sum(item => TicksWithin(item.StartUtc, item.EndUtc, day, next));
            if (used + TicksWithin(start, end, day, next) > (long)quota * TimeSpan.TicksPerMinute)
            {
                return false;
            }
        }

        return true;
    }

    public static decimal? Percentage(decimal numerator, decimal denominator)
    {
        return denominator > 0 ? 100m * numerator / denominator : null;
    }
}
