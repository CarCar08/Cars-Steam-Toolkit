using SteamToolkit.Services;
using SteamToolkit.Shared.Diagnostics;

namespace SteamToolkit.ViewModels;

/// <summary>
/// Base for every navigable page.
///
/// <para><see cref="ActivateAsync"/> is the fix for V1 loading everything at startup: the games
/// library was scanned from <c>GamesLibraryViewModel</c>'s constructor, which ran inside
/// <c>MainViewModel</c>'s constructor, which ran inside the window's constructor - so a full
/// disk scan of every library happened during <c>OnStartup</c>, even when launching straight to
/// the tray where the user might never open that page.</para>
/// </summary>
public abstract class PageViewModelBase : ViewModelBase
{
    private bool _hasActivated;
    private bool _isBusy;
    private string _busyMessage = string.Empty;

    protected PageViewModelBase(AppServices services)
    {
        Services = services;
    }

    protected AppServices Services { get; }

    protected ActivityLogService Log => Services.Log;

    /// <summary>Stable key used for nav selection and for remembering the last page.</summary>
    public abstract string Key { get; }

    public abstract string Title { get; }

    /// <summary>One-line description shown under the page title.</summary>
    public virtual string Subtitle => string.Empty;

    public bool IsBusy
    {
        get => _isBusy;
        protected set => SetProperty(ref _isBusy, value);
    }

    public string BusyMessage
    {
        get => _busyMessage;
        protected set => SetProperty(ref _busyMessage, value);
    }

    /// <summary>
    /// Whether Ctrl+F means anything on this page. Pages without a search box ignore it rather
    /// than silently swallowing the shortcut.
    /// </summary>
    public virtual bool HasSearch => false;

    /// <summary>
    /// Raised when Ctrl+F is pressed while this page is showing. The view handles it - focus is a
    /// view concern and a view model has no business holding a reference to a TextBox.
    /// </summary>
    public event Action? SearchFocusRequested;

    public void RequestSearchFocus() => SearchFocusRequested?.Invoke();

    /// <summary>Called the first time the page is shown, and on an explicit refresh.</summary>
    public async Task ActivateAsync(bool force = false)
    {
        if (_hasActivated && !force) return;
        _hasActivated = true;

        try
        {
            await OnActivatedAsync().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Navigating away mid-load is normal.
        }
        catch (Exception ex)
        {
            Log.Error($"{Title} could not finish loading: {ex.Message}");
        }
    }

    protected virtual Task OnActivatedAsync() => Task.CompletedTask;

    /// <summary>Runs work with the busy indicator shown, logging whatever actually happened.</summary>
    protected async Task RunAsync(string busyMessage, Func<Task<OpResult>> work)
    {
        if (IsBusy) return;

        IsBusy = true;
        BusyMessage = busyMessage;

        try
        {
            var result = await work().ConfigureAwait(true);
            Log.Result(result);
        }
        catch (Exception ex)
        {
            Log.Error($"{busyMessage} failed: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }
}
