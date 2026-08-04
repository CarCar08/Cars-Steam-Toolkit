namespace SteamToolkit.Tests.Framework;

/// <summary>
/// Marks a parameterless method as a test case. Discovered by reflection at runtime -
/// see <see cref="TestRunner"/>. Deliberately hand-rolled instead of xUnit so the whole
/// solution stays free of NuGet packages and never depends on a restore succeeding.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class TestAttribute : Attribute
{
    /// <summary>Optional human-readable name. Defaults to the method name.</summary>
    public string? Name { get; init; }

    /// <summary>
    /// Set to a non-null reason to report the test as skipped instead of running it.
    /// </summary>
    public string? Skip { get; init; }
}

/// <summary>
/// Groups the tests in a class under a heading in the runner output. Optional - any class
/// containing <see cref="TestAttribute"/> methods is scanned whether or not it carries this.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class TestFixtureAttribute : Attribute
{
    public string? Name { get; init; }
}
