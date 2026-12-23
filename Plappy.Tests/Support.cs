using System.Runtime.CompilerServices;
using System.Text.Json;
using Plappy.Library;

namespace Plappy.Tests;

/// <summary>A failed check is printed and counted, and the scenario goes on; an exception ends its own scenario only.</summary>
internal static class Support
{
    private static readonly List<string> Failures = [];
    private static int passed, scenarios;

    public static void Check(bool condition, string name)
    {
        if (condition)
            passed++;
        else
            Fail(name);
    }

    public static void Same<T>(T expected, T actual, string name) => Check(EqualityComparer<T>.Default.Equals(expected, actual), $"{name}: expected {expected}, got {actual}");

    public static void Near(float expected, float actual, float by, string name) => Check(Math.Abs(expected - actual) <= by, $"{name}: expected {expected}, got {actual}");

    public static void Run(Action scenario, [CallerArgumentExpression(nameof(scenario))] string name = "")
    {
        scenarios++;
        try { scenario(); }
        catch (Exception e)
        {
            Fail($"{name} stopped: {e.GetType().Name}: {e.Message}");
            Console.WriteLine(e);
        }
    }

    public static int Finish()
    {
        Console.WriteLine($"Plappy: {Failures.Count} failed, {passed} passed in {scenarios} scenarios.");
        return Failures.Count == 0 ? 0 : 1;
    }

    public static ModData Mod(string json) => ModData.Read("Test Mod", JsonDocument.Parse(json).RootElement)!;

    /// <summary>A file entry of a mod: the c0101 copy of a body PAP.</summary>
    public static string Pap(string key, string local, string race = "c0101") => $"\"{AnimPaths.Pap(race, key)}\": \"{local}\"";

    private static void Fail(string message)
    {
        Failures.Add(message);
        Console.WriteLine("[FAIL] " + message);
    }
}
