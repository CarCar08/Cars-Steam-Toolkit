using System.Diagnostics;
using System.Reflection;

namespace SteamToolkit.Tests.Framework;

public sealed record TestResult(string Fixture, string Name, TestOutcome Outcome, TimeSpan Duration, string? Message);

public enum TestOutcome
{
    Passed,
    Failed,
    Errored,
    Skipped
}

/// <summary>
/// Reflection-driven test discovery and execution. A fresh fixture instance is constructed
/// for every test method so tests can never leak state into one another; fixtures that
/// implement <see cref="IDisposable"/> are disposed afterwards (used for temp-directory cleanup).
/// </summary>
public static class TestRunner
{
    public static int Run(Assembly assembly, string[] filters)
    {
        // A switch meant for dotnet (-v n, --no-build) that reaches the harness would otherwise be
        // read as a name filter and quietly run only the tests whose names happen to contain it.
        var switches = filters.Where(LooksLikeSwitch).ToList();
        if (switches.Count > 0)
        {
            WriteLine(
                $"Refusing to run: {string.Join(" ", switches)} looks like a command-line switch, but arguments that reach " +
                "the test runner are test-name filters. Pass a bare fixture or test name to filter.",
                ConsoleColor.Red);
            return 2;
        }

        var fixtures = DiscoverFixtures(assembly, filters);
        var results = new List<TestResult>();

        var total = fixtures.Sum(f => f.Tests.Count);
        if (total == 0)
        {
            WriteLine("No tests matched the given filter.", ConsoleColor.Yellow);
            return 1;
        }

        if (filters.Length > 0)
        {
            var available = DiscoverFixtures(assembly, []).Sum(f => f.Tests.Count);
            WriteLine($"Filtered by {string.Join(", ", filters)}: running {total} of {available} test(s).", ConsoleColor.Yellow);
        }

        WriteLine($"Running {total} test(s) in {fixtures.Count} fixture(s)...{Environment.NewLine}", ConsoleColor.Cyan);

        var overall = Stopwatch.StartNew();

        foreach (var fixture in fixtures)
        {
            WriteLine($"  {fixture.Name}", ConsoleColor.White);

            foreach (var test in fixture.Tests)
            {
                var result = RunSingle(fixture.Type, test);
                results.Add(result);
                ReportInline(result);
            }

            Console.WriteLine();
        }

        overall.Stop();
        return Summarize(results, overall.Elapsed);
    }

    private static TestResult RunSingle(Type fixtureType, MethodInfo method)
    {
        var attr = method.GetCustomAttribute<TestAttribute>()!;
        var name = attr.Name ?? Humanize(method.Name);
        var fixtureName = FixtureName(fixtureType);

        if (attr.Skip is not null)
        {
            return new TestResult(fixtureName, name, TestOutcome.Skipped, TimeSpan.Zero, attr.Skip);
        }

        var sw = Stopwatch.StartNew();
        object? instance = null;

        try
        {
            if (!method.IsStatic)
            {
                instance = Activator.CreateInstance(fixtureType);
            }

            method.Invoke(instance, null);
            sw.Stop();
            return new TestResult(fixtureName, name, TestOutcome.Passed, sw.Elapsed, null);
        }
        catch (TargetInvocationException tie) when (tie.InnerException is AssertionException ae)
        {
            sw.Stop();
            return new TestResult(fixtureName, name, TestOutcome.Failed, sw.Elapsed, ae.Message);
        }
        catch (Exception ex)
        {
            sw.Stop();
            var real = ex is TargetInvocationException tie2 && tie2.InnerException is not null ? tie2.InnerException : ex;
            var detail = $"{real.GetType().Name}: {real.Message}{Environment.NewLine}{Indent(real.StackTrace)}";
            return new TestResult(fixtureName, name, TestOutcome.Errored, sw.Elapsed, detail);
        }
        finally
        {
            if (instance is IDisposable disposable)
            {
                try { disposable.Dispose(); } catch { /* cleanup failures must not mask the result */ }
            }
        }
    }

    private static void ReportInline(TestResult result)
    {
        var (glyph, color) = result.Outcome switch
        {
            TestOutcome.Passed => ("PASS", ConsoleColor.Green),
            TestOutcome.Failed => ("FAIL", ConsoleColor.Red),
            TestOutcome.Errored => ("ERR ", ConsoleColor.Magenta),
            _ => ("SKIP", ConsoleColor.DarkGray)
        };

        Write($"    [{glyph}] ", color);
        Console.Write(result.Name);

        if (result.Duration.TotalMilliseconds >= 50)
        {
            Write($"  ({result.Duration.TotalMilliseconds:F0} ms)", ConsoleColor.DarkGray);
        }

        Console.WriteLine();

        if (result.Message is not null && result.Outcome is TestOutcome.Failed or TestOutcome.Errored)
        {
            WriteLine(Indent(result.Message, "         "), ConsoleColor.DarkYellow);
        }
    }

    private static int Summarize(List<TestResult> results, TimeSpan elapsed)
    {
        var passed = results.Count(r => r.Outcome == TestOutcome.Passed);
        var failed = results.Count(r => r.Outcome == TestOutcome.Failed);
        var errored = results.Count(r => r.Outcome == TestOutcome.Errored);
        var skipped = results.Count(r => r.Outcome == TestOutcome.Skipped);

        WriteLine(new string('-', 66), ConsoleColor.DarkGray);

        if (failed + errored == 0)
        {
            WriteLine($"  ALL GREEN - {passed} passed" + (skipped > 0 ? $", {skipped} skipped" : string.Empty) +
                      $"  ({elapsed.TotalSeconds:F2}s)", ConsoleColor.Green);
            return 0;
        }

        WriteLine($"  {failed} failed, {errored} errored, {passed} passed" +
                  (skipped > 0 ? $", {skipped} skipped" : string.Empty) +
                  $"  ({elapsed.TotalSeconds:F2}s)", ConsoleColor.Red);

        Console.WriteLine();
        WriteLine("  Failing tests:", ConsoleColor.Red);
        foreach (var r in results.Where(r => r.Outcome is TestOutcome.Failed or TestOutcome.Errored))
        {
            WriteLine($"    - {r.Fixture} / {r.Name}", ConsoleColor.Red);
        }

        return 1;
    }

    private static List<(Type Type, string Name, List<MethodInfo> Tests)> DiscoverFixtures(Assembly assembly, string[] filters)
    {
        var result = new List<(Type, string, List<MethodInfo>)>();

        foreach (var type in assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false }).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            var tests = type
                .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m => m.GetCustomAttribute<TestAttribute>() is not null && m.GetParameters().Length == 0)
                .Where(m => Matches(type, m, filters))
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .ToList();

            if (tests.Count > 0)
            {
                result.Add((type, FixtureName(type), tests));
            }
        }

        return result;
    }

    /// <summary>True for anything starting with a dash: no fixture or test name does.</summary>
    public static bool LooksLikeSwitch(string argument) => argument.StartsWith('-');

    private static bool Matches(Type type, MethodInfo method, string[] filters)
    {
        if (filters.Length == 0) return true;

        var haystack = $"{type.Name}.{method.Name}";
        return filters.Any(f => haystack.Contains(f, StringComparison.OrdinalIgnoreCase));
    }

    private static string FixtureName(Type type) =>
        type.GetCustomAttribute<TestFixtureAttribute>()?.Name ?? Humanize(type.Name.Replace("Tests", string.Empty, StringComparison.Ordinal));

    /// <summary>Turns <c>Parses_LegacyLibraryFolders</c> into <c>Parses legacy library folders</c>.</summary>
    private static string Humanize(string identifier)
    {
        var spaced = identifier.Replace('_', ' ').Trim();
        return spaced.Length == 0 ? identifier : char.ToUpperInvariant(spaced[0]) + spaced[1..];
    }

    private static string Indent(string? text, string prefix = "      ")
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        return string.Join(Environment.NewLine, text.Split('\n').Select(l => prefix + l.TrimEnd('\r')));
    }

    private static void Write(string text, ConsoleColor color)
    {
        var previous = Console.ForegroundColor;
        Console.ForegroundColor = color;
        Console.Write(text);
        Console.ForegroundColor = previous;
    }

    private static void WriteLine(string text, ConsoleColor color)
    {
        Write(text, color);
        Console.WriteLine();
    }
}
