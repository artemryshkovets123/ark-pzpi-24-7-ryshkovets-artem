using System;
using System.Collections.Generic;

namespace RoboStand.Pract2;

public static class Program
{
    public static int Main()
    {
        int failures = RunExtractMethodTests()
            + RunExplainingVariableTests()
            + RunParameterObjectTests();

        Console.WriteLine($"Підсумок: {(failures == 0 ? "усі перевірки пройдено" : $"помилок: {failures}")}.");
        return failures == 0 ? 0 : 1;
    }

    private static int RunExtractMethodTests()
    {
        int failures = 0;

        failures += CheckExtract("звичайне 30", "30", true, "Бронювання на 30 хв підтверджено.");
        failures += CheckExtract("нижня межа 1", "1", true, "Бронювання на 1 хв підтверджено.");
        failures += CheckExtract("верхня межа 60", "60", true, "Бронювання на 60 хв підтверджено.");
        failures += CheckExtract("нуль", "0", true, "Некоректна тривалість.");
        failures += CheckExtract("понад межу 61", "61", true, "Некоректна тривалість.");
        failures += CheckExtract("від’ємне -5", "-5", true, "Некоректна тривалість.");
        failures += CheckExtract("нечислове abc", "abc", true, "Некоректна тривалість.");
        failures += CheckExtract("відсутній ввід", null, true, "Некоректна тривалість.");
        failures += CheckExtract("зайнятий стенд", "30", false, "Стенд зайнятий.");

        return failures;
    }

    private static int RunExplainingVariableTests()
    {
        int failures = 0;

        failures += CheckExplaining("звичайне 30", 30, true, false, true);
        failures += CheckExplaining("нижня межа 1", 1, true, false, true);
        failures += CheckExplaining("верхня межа 60", 60, true, false, true);
        failures += CheckExplaining("нуль", 0, true, false, false);
        failures += CheckExplaining("понад межу 61", 61, true, false, false);
        failures += CheckExplaining("від’ємне -5", -5, true, false, false);
        failures += CheckExplaining("зайнятий стенд", 30, false, false, false);
        failures += CheckExplaining("техобслуговування", 30, true, true, false);
        failures += CheckExplaining("зайнятий і на техобслуговуванні", 30, false, true, false);

        return failures;
    }

    private static int RunParameterObjectTests()
    {
        int failures = 0;

        failures += CheckParameter("звичайне 30", "RoboStand A", 30, true, true,
            "Стенд RoboStand A заброньовано на 30 хв.");
        failures += CheckParameter("нижня межа 1", "RoboStand A", 1, true, true,
            "Стенд RoboStand A заброньовано на 1 хв.");
        failures += CheckParameter("верхня межа 60", "RoboStand A", 60, true, true,
            "Стенд RoboStand A заброньовано на 60 хв.");
        failures += CheckParameter("нуль", "RoboStand A", 0, true, true,
            "Некоректна тривалість.");
        failures += CheckParameter("понад межу 61", "RoboStand A", 61, true, true,
            "Некоректна тривалість.");
        failures += CheckParameter("від’ємне -5", "RoboStand A", -5, true, true,
            "Некоректна тривалість.");
        failures += CheckParameter("зайнятий стенд", "RoboStand A", 30, false, true,
            "Стенд зайнятий.");
        failures += CheckParameter("немає доступу", "RoboStand A", 30, true, false,
            "Немає доступу до стенда.");
        failures += CheckParameter("порожня назва", "", 30, true, true,
            "Некоректна назва стенда.");
        failures += CheckParameter("відсутня назва", null, 30, true, true,
            "Некоректна назва стенда.");

        return failures;
    }

    private static int CheckExtract(string scenario, string? input, bool isAvailable, string expected)
    {
        return Check("Extract Method", scenario,
            ExtractMethod.Before(input, isAvailable),
            ExtractMethod.After(input, isAvailable), expected);
    }

    private static int CheckExplaining(string scenario, int minutes, bool isAvailable,
        bool isUnderMaintenance, bool expected)
    {
        return Check("Introduce Explaining Variable", scenario,
            IntroduceExplainingVariable.Before(minutes, isAvailable, isUnderMaintenance),
            IntroduceExplainingVariable.After(minutes, isAvailable, isUnderMaintenance), expected);
    }

    private static int CheckParameter(string scenario, string? standName, int minutes,
        bool isAvailable, bool hasAccess, string expected)
    {
        var request = new BookingRequest(standName, minutes, isAvailable, hasAccess);

        return Check("Introduce Parameter Object", scenario,
            IntroduceParameterObject.Before(standName, minutes, isAvailable, hasAccess),
            IntroduceParameterObject.After(request), expected);
    }

    private static int Check<T>(string technique, string scenario, T before, T after, T expected)
    {
        bool passed = EqualityComparer<T>.Default.Equals(before, after)
            && EqualityComparer<T>.Default.Equals(after, expected);

        Console.WriteLine($"{technique} | {scenario} | до: {before} | після: {after} | "
            + $"очікується: {expected} | {(passed ? "PASS" : "FAIL")}");

        return passed ? 0 : 1;
    }
}
