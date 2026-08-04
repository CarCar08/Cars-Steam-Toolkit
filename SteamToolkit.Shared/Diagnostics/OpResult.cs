namespace SteamToolkit.Shared.Diagnostics;

/// <summary>
/// The outcome of a fallible operation.
/// <para>
/// This type exists to kill a whole bug class from V1: services returned <c>void</c> and
/// swallowed their exceptions, so callers logged unconditional green "success" messages for
/// operations that had silently done nothing. Every fallible service method now returns an
/// <see cref="OpResult"/> and the caller logs what actually happened.
/// </para>
/// </summary>
public readonly record struct OpResult(bool Ok, string Message, Exception? Error = null)
{
    public static OpResult Success(string message) => new(true, message);

    public static OpResult Failure(string message, Exception? error = null) => new(false, message, error);

    /// <summary>Wraps an exception with the caller's context, e.g. "Could not open the Steam Store".</summary>
    public static OpResult FromException(Exception error, string context) =>
        new(false, $"{context}: {error.Message}", error);

    /// <summary>
    /// A non-failure "nothing needed doing" outcome - e.g. Start Steam when Steam is already
    /// running. Distinguished from success so callers can log it at Info rather than Success.
    /// </summary>
    public static OpResult NoOp(string message) => new(true, message) { IsNoOp = true };

    public bool IsNoOp { get; private init; }

    public override string ToString() => Ok ? $"OK: {Message}" : $"FAILED: {Message}";
}

/// <summary>An <see cref="OpResult"/> that also carries a value on success.</summary>
public readonly record struct OpResult<T>(bool Ok, string Message, T? Value, Exception? Error = null)
{
    public static OpResult<T> Success(T value, string message) => new(true, message, value);

    public static OpResult<T> Failure(string message, Exception? error = null) => new(false, message, default, error);

    public static OpResult<T> FromException(Exception error, string context) =>
        new(false, $"{context}: {error.Message}", default, error);

    /// <summary>Discards the value, for callers that only care whether it worked.</summary>
    public OpResult AsUntyped() => new(Ok, Message, Error);

    public override string ToString() => Ok ? $"OK: {Message}" : $"FAILED: {Message}";
}
