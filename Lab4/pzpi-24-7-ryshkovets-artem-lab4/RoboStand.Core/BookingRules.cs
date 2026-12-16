namespace RoboStand.Core;

public static class BookingRules
{
    public const int MaxDurationMinutes = 60;

    public static bool IsValidInterval(DateTime startUtc, DateTime endUtc)
    {
        return startUtc.Kind == DateTimeKind.Utc
            && endUtc.Kind == DateTimeKind.Utc
            && endUtc > startUtc
            && endUtc - startUtc >= TimeSpan.FromMinutes(1)
            && endUtc - startUtc <= TimeSpan.FromMinutes(MaxDurationMinutes);
    }

    public static bool Overlaps(DateTime firstStart, DateTime firstEnd,
        DateTime secondStart, DateTime secondEnd)
    {
        return firstStart < secondEnd && secondStart < firstEnd;
    }
}
