using System;

namespace RoboStand.Pract2;

public static class ExtractMethod
{
    private const int MaxSessionMinutes = 60;

    public static string Before(string? input, bool isAvailable)
    {
        if (!int.TryParse(input, out int minutes) || minutes <= 0 || minutes > MaxSessionMinutes)
        {
            return "Некоректна тривалість.";
        }

        if (!isAvailable)
        {
            return "Стенд зайнятий.";
        }

        return $"Бронювання на {minutes} хв підтверджено.";
    }

    public static string After(string? input, bool isAvailable)
    {
        if (!TryGetValidDuration(input, out int minutes))
        {
            return "Некоректна тривалість.";
        }

        if (!isAvailable)
        {
            return "Стенд зайнятий.";
        }

        return $"Бронювання на {minutes} хв підтверджено.";
    }

    private static bool TryGetValidDuration(string? input, out int minutes)
    {
        return int.TryParse(input, out minutes)
            && minutes > 0
            && minutes <= MaxSessionMinutes;
    }
}
