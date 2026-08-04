using System.Collections;
using System.Runtime.CompilerServices;
using System.Text;

namespace SteamToolkit.Tests.Framework;

/// <summary>
/// Minimal assertion helpers. Every failure carries the caller expression so messages stay
/// useful without the caller having to describe the check by hand.
/// </summary>
public static class Assert
{
    public static void True(bool condition, string? because = null, [CallerArgumentExpression(nameof(condition))] string? expr = null)
    {
        if (!condition)
        {
            Fail($"Expected true: {expr}", because);
        }
    }

    public static void False(bool condition, string? because = null, [CallerArgumentExpression(nameof(condition))] string? expr = null)
    {
        if (condition)
        {
            Fail($"Expected false: {expr}", because);
        }
    }

    public static void Equal<T>(T expected, T actual, string? because = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            Fail($"Expected: {Describe(expected)}{Environment.NewLine}  Actual: {Describe(actual)}", because);
        }
    }

    public static void NotEqual<T>(T notExpected, T actual, string? because = null)
    {
        if (EqualityComparer<T>.Default.Equals(notExpected, actual))
        {
            Fail($"Expected any value except: {Describe(actual)}", because);
        }
    }

    public static void Null(object? value, string? because = null, [CallerArgumentExpression(nameof(value))] string? expr = null)
    {
        if (value is not null)
        {
            Fail($"Expected null: {expr}{Environment.NewLine}  Actual: {Describe(value)}", because);
        }
    }

    public static T NotNull<T>(T? value, string? because = null, [CallerArgumentExpression(nameof(value))] string? expr = null) where T : class
    {
        if (value is null)
        {
            Fail($"Expected non-null: {expr}", because);
        }

        return value!;
    }

    public static void Contains(string haystack, string needle, string? because = null)
    {
        if (haystack is null || !haystack.Contains(needle, StringComparison.Ordinal))
        {
            Fail($"Expected string to contain: {Describe(needle)}{Environment.NewLine}  Actual: {Describe(haystack)}", because);
        }
    }

    public static void DoesNotContain(string haystack, string needle, string? because = null)
    {
        if (haystack is not null && haystack.Contains(needle, StringComparison.Ordinal))
        {
            Fail($"Expected string NOT to contain: {Describe(needle)}{Environment.NewLine}  Actual: {Describe(haystack)}", because);
        }
    }

    public static void Empty(IEnumerable sequence, string? because = null, [CallerArgumentExpression(nameof(sequence))] string? expr = null)
    {
        var items = sequence.Cast<object?>().ToList();
        if (items.Count != 0)
        {
            Fail($"Expected empty: {expr}{Environment.NewLine}  Actual {items.Count} item(s): {DescribeMany(items)}", because);
        }
    }

    public static void Count(int expected, IEnumerable sequence, string? because = null, [CallerArgumentExpression(nameof(sequence))] string? expr = null)
    {
        var items = sequence.Cast<object?>().ToList();
        if (items.Count != expected)
        {
            Fail($"Expected {expected} item(s) in {expr}, found {items.Count}: {DescribeMany(items)}", because);
        }
    }

    /// <summary>
    /// Order-insensitive set comparison. Reports what is missing and what is extra, which is
    /// what makes the theme key-parity guard test readable when it fails.
    /// </summary>
    public static void SetEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string? because = null)
    {
        var expectedSet = new HashSet<T>(expected);
        var actualSet = new HashSet<T>(actual);

        var missing = expectedSet.Except(actualSet).ToList();
        var extra = actualSet.Except(expectedSet).ToList();

        if (missing.Count == 0 && extra.Count == 0) return;

        var sb = new StringBuilder("Sets differ.");
        if (missing.Count > 0) sb.Append($"{Environment.NewLine}  Missing ({missing.Count}): {DescribeMany(missing.Cast<object?>())}");
        if (extra.Count > 0) sb.Append($"{Environment.NewLine}  Unexpected ({extra.Count}): {DescribeMany(extra.Cast<object?>())}");
        Fail(sb.ToString(), because);
    }

    public static TException Throws<TException>(Action action, string? because = null) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException ex)
        {
            return ex;
        }
        catch (Exception ex)
        {
            Fail($"Expected {typeof(TException).Name} but got {ex.GetType().Name}: {ex.Message}", because);
        }

        Fail($"Expected {typeof(TException).Name} but no exception was thrown.", because);
        throw new InvalidOperationException("unreachable");
    }

    /// <summary>Asserts the action completes without throwing, surfacing the real exception if not.</summary>
    public static void DoesNotThrow(Action action, string? because = null)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Fail($"Expected no exception but got {ex.GetType().Name}: {ex.Message}", because);
        }
    }

    public static void Fail(string message, string? because = null)
    {
        throw new AssertionException(because is null ? message : $"{message}{Environment.NewLine}  Because: {because}");
    }

    private static string Describe(object? value) => value switch
    {
        null => "<null>",
        string s => $"\"{s}\"",
        _ => value.ToString() ?? "<null>"
    };

    private static string DescribeMany(IEnumerable<object?> items)
    {
        const int max = 10;
        var list = items.ToList();
        var shown = list.Take(max).Select(Describe);
        var suffix = list.Count > max ? $", ... (+{list.Count - max} more)" : string.Empty;
        return string.Join(", ", shown) + suffix;
    }
}
