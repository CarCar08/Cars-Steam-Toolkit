using System.IO;
using System.IO.Pipes;
using System.Text;

namespace SteamToolkit.Services;

/// <summary>
/// Ensures only one copy of the app runs, and lets a second launch bring the first to the front.
///
/// <para>V1 had no guard at all. Because the run-at-startup shortcut launches with
/// <c>--tray</c>, clicking the desktop icon afterwards produced a <em>second</em> instance -
/// two status timers, two tray icons, and two processes writing <c>settings.json</c> over each
/// other.</para>
///
/// <para>A named pipe is used rather than a broadcast window message specifically because the
/// first instance may be hidden in the tray with no window at all. A broadcast would have
/// nothing to deliver to; the pipe server exists regardless of whether a window does.</para>
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\CarsSteamToolkit.SingleInstance";
    private const string PipeName = "CarsSteamToolkit.Activation";
    private const string ActivateMessage = "ACTIVATE";

    private readonly Mutex _mutex;
    private CancellationTokenSource? _listenerCancellation;
    private bool _disposed;

    private SingleInstanceGuard(Mutex mutex, bool isFirstInstance)
    {
        _mutex = mutex;
        IsFirstInstance = isFirstInstance;
    }

    public bool IsFirstInstance { get; }

    /// <summary>Raised on a background thread when another launch asks us to show ourselves.</summary>
    public event Action? ActivationRequested;

    public static SingleInstanceGuard Acquire()
    {
        // A local (per-session) mutex is correct here: two different users signed into the same
        // machine should each get their own instance.
        var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);

        if (!createdNew)
        {
            return new SingleInstanceGuard(mutex, isFirstInstance: false);
        }

        return new SingleInstanceGuard(mutex, isFirstInstance: true);
    }

    /// <summary>Starts listening for activation requests. Call only on the first instance.</summary>
    public void StartListening()
    {
        if (!IsFirstInstance || _disposed) return;

        _listenerCancellation = new CancellationTokenSource();
        _ = Task.Run(() => ListenAsync(_listenerCancellation.Token));
    }

    /// <summary>Asks the running instance to show itself. Returns false if nothing answered.</summary>
    public static bool SignalExistingInstance(TimeSpan timeout)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect((int)timeout.TotalMilliseconds);

            var payload = Encoding.UTF8.GetBytes(ActivateMessage);
            client.Write(payload, 0, payload.Length);
            client.Flush();

            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return false;
        }
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    PipeName, PipeDirection.In, maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                var buffer = new byte[64];
                var read = await server.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);

                if (read > 0 && Encoding.UTF8.GetString(buffer, 0, read).StartsWith(ActivateMessage, StringComparison.Ordinal))
                {
                    ActivationRequested?.Invoke();
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // A malformed or aborted connection must not kill the listener; wait briefly
                // and start a fresh server instance.
                try
                {
                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            _listenerCancellation?.Cancel();
            _listenerCancellation?.Dispose();
        }
        catch (ObjectDisposedException)
        {
            // Already gone.
        }

        try
        {
            if (IsFirstInstance) _mutex.ReleaseMutex();
        }
        catch (Exception ex) when (ex is ApplicationException or ObjectDisposedException)
        {
            // Not owned, or already released.
        }

        _mutex.Dispose();
    }
}
