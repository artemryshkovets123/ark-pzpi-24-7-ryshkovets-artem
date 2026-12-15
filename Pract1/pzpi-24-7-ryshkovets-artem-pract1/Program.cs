using System;
using System.Collections.Generic;
using System.Linq;

namespace RoboStand.Pract1;

public interface IStandRepository
{
    IReadOnlyList<RobotStand> GetAll();
}

public sealed class RobotStand
{
    public string Name { get; }

    public bool IsAvailable { get; private set; }

    public RobotStand(string name, bool isAvailable)
    {
        Name = name;
        IsAvailable = isAvailable;
    }

    public void Reserve()
    {
        if (!IsAvailable)
        {
            throw new InvalidOperationException($"Стенд {Name} уже зайнятий.");
        }

        IsAvailable = false;
    }
}

public sealed class MemoryStandRepository : IStandRepository
{
    private readonly List<RobotStand> _stands =
    [
        new RobotStand("RoboStand A", true),
        new RobotStand("RoboStand B", false)
    ];

    public IReadOnlyList<RobotStand> GetAll() => _stands;
}

public static class SessionRules
{
    public const int MaxSessionMinutes = 60;

    public static bool IsValidDuration(int minutes)
    {
        return minutes > 0 && minutes <= MaxSessionMinutes;
    }

    public static bool TryReadDuration(string input, out int minutes)
    {
        return int.TryParse(input, out minutes)
            && IsValidDuration(minutes);
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        IStandRepository repository = new MemoryStandRepository();

        var availableStands = repository.GetAll()
            .Where(stand => stand.IsAvailable)
            .ToList();

        if (availableStands.Count == 0)
        {
            Console.WriteLine("Доступних стендів немає.");
            return 1;
        }

        RobotStand stand = availableStands[0];

        if (args.Length == 1 && args[0] == "--repeat-booking")
        {
            return RunRepeatBookingCheck(stand);
        }

        return RunBooking(stand);
    }

    private static int RunBooking(RobotStand stand)
    {
        Console.Write($"Тривалість сеансу (1–{SessionRules.MaxSessionMinutes} хв): ");
        string input = Console.ReadLine() ?? string.Empty;

        if (!SessionRules.TryReadDuration(input, out int minutes))
        {
            Console.WriteLine("Введіть допустиму кількість хвилин.");
            return 0;
        }

        try
        {
            stand.Reserve();
            Console.WriteLine($"Стенд {stand.Name} заброньовано на {minutes} хв.");
        }
        catch (InvalidOperationException exception)
        {
            Console.WriteLine(exception.Message);
            return 1;
        }

        return 0;
    }

    private static int RunRepeatBookingCheck(RobotStand stand)
    {
        stand.Reserve();

        try
        {
            stand.Reserve();
            Console.WriteLine("Помилка: повторне бронювання не викликало виняток.");
            return 1;
        }
        catch (InvalidOperationException exception)
        {
            Console.WriteLine($"Очікуваний виняток: {exception.Message}");
            return 0;
        }
    }
}
