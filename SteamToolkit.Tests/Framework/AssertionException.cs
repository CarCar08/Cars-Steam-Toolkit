namespace SteamToolkit.Tests.Framework;

/// <summary>
/// Thrown by <see cref="Assert"/> when a check fails. The runner treats this as a test
/// failure; any other exception type is reported as an error (an unexpected crash).
/// </summary>
public sealed class AssertionException : Exception
{
    public AssertionException(string message) : base(message) { }
}
