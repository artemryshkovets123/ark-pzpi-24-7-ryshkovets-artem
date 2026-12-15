namespace RoboStand.Pract2;

public sealed record BookingRequest(
    string? StandName,
    int Minutes,
    bool IsAvailable,
    bool HasAccess);

public static class IntroduceParameterObject
{
    private const int MaxSessionMinutes = 60;

    public static string Before(string? standName, int minutes, bool isAvailable, bool hasAccess)
    {
        if (string.IsNullOrWhiteSpace(standName))
        {
            return "Некоректна назва стенда.";
        }

        if (minutes <= 0 || minutes > MaxSessionMinutes)
        {
            return "Некоректна тривалість.";
        }

        if (!isAvailable)
        {
            return "Стенд зайнятий.";
        }

        if (!hasAccess)
        {
            return "Немає доступу до стенда.";
        }

        return $"Стенд {standName} заброньовано на {minutes} хв.";
    }

    public static string After(BookingRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.StandName))
        {
            return "Некоректна назва стенда.";
        }

        if (request.Minutes <= 0 || request.Minutes > MaxSessionMinutes)
        {
            return "Некоректна тривалість.";
        }

        if (!request.IsAvailable)
        {
            return "Стенд зайнятий.";
        }

        if (!request.HasAccess)
        {
            return "Немає доступу до стенда.";
        }

        return $"Стенд {request.StandName} заброньовано на {request.Minutes} хв.";
    }
}
