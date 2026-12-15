namespace RoboStand.Pract2;

public static class IntroduceExplainingVariable
{
    private const int MaxSessionMinutes = 60;

    public static bool Before(int minutes, bool isAvailable, bool isUnderMaintenance)
    {
        return minutes > 0
            && minutes <= MaxSessionMinutes
            && isAvailable
            && !isUnderMaintenance;
    }

    public static bool After(int minutes, bool isAvailable, bool isUnderMaintenance)
    {
        bool hasValidDuration = minutes > 0 && minutes <= MaxSessionMinutes;
        bool canUseStand = isAvailable && !isUnderMaintenance;

        return hasValidDuration && canUseStand;
    }
}
