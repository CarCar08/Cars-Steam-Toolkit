using SteamToolkit.Shared.Collections;
using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Helpers;
using SteamToolkit.Steam;

namespace SteamToolkit.ViewModels;

/// <summary>
/// Switches which saved Steam account signs in.
/// <para>
/// Deliberately narrow in scope: this changes a preference, never a credential. Passwords and
/// Steam Guard token files are never read or touched, and the UI says plainly that Steam may
/// still prompt for sign-in.
/// </para>
/// </summary>
public sealed class AccountPageViewModel : PageViewModelBase
{
    private SteamAccount? _selectedAccount;
    private string _currentAccountName = "Unknown";
    private bool _isConfirmingSwitch;
    private bool _isSteamRunning;

    public AccountPageViewModel(AppServices services) : base(services)
    {
        RefreshCommand = new AsyncRelayCommand(() => LoadAsync());
        RequestSwitchCommand = new RelayCommand(_ => IsConfirmingSwitch = SelectedAccount is not null);
        CancelSwitchCommand = new RelayCommand(_ => IsConfirmingSwitch = false);
        ConfirmSwitchCommand = new AsyncRelayCommand(SwitchAsync);
        StopSteamCommand = new AsyncRelayCommand(() => RunAsync("Closing Steam", () => Services.Session.StopAsync()));
    }

    public override string Key => "account";
    public override string Title => "Accounts";
    public override string Subtitle => "Choose which saved Steam account signs in next.";

    public BulkObservableCollection<SteamAccount> Accounts { get; } = new();

    public SteamAccount? SelectedAccount
    {
        get => _selectedAccount;
        set
        {
            if (SetProperty(ref _selectedAccount, value))
            {
                IsConfirmingSwitch = false;
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(SwitchConfirmMessage));
            }
        }
    }

    public bool HasSelection => SelectedAccount is not null;

    public string CurrentAccountName
    {
        get => _currentAccountName;
        private set => SetProperty(ref _currentAccountName, value);
    }

    public bool IsConfirmingSwitch
    {
        get => _isConfirmingSwitch;
        private set => SetProperty(ref _isConfirmingSwitch, value);
    }

    /// <summary>
    /// Steam must be closed first, because it rewrites these settings as it exits.
    /// <para>
    /// Cached rather than probed in the getter: WPF evaluates a bound property many times, and
    /// each probe enumerates system processes. The shell pushes updates here from its existing
    /// status poll instead.
    /// </para>
    /// </summary>
    public bool IsSteamRunning
    {
        get => _isSteamRunning;
        private set
        {
            if (SetProperty(ref _isSteamRunning, value)) OnPropertyChanged(nameof(SwitchConfirmMessage));
        }
    }

    public string SwitchConfirmMessage => SelectedAccount is null
        ? string.Empty
        : $"Set Steam to sign in as {SelectedAccount.DisplayName}?{(IsSteamRunning ? " Steam will close and start again." : string.Empty)} Steam will ask for a password or Steam Guard code if its saved sign-in for that account has expired.";

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand RequestSwitchCommand { get; }
    public RelayCommand CancelSwitchCommand { get; }
    public AsyncRelayCommand ConfirmSwitchCommand { get; }
    public AsyncRelayCommand StopSteamCommand { get; }

    protected override Task OnActivatedAsync() => LoadAsync();

    private async Task LoadAsync()
    {
        IsBusy = true;
        BusyMessage = "Reading saved accounts...";

        try
        {
            Accounts.ReplaceAll(await Services.Accounts.ListAsync().ConfigureAwait(true));

            var current = Services.Accounts.CurrentAutoLoginUser;
            var match = Accounts.FirstOrDefault(a =>
                string.Equals(a.AccountName, current, StringComparison.OrdinalIgnoreCase));

            CurrentAccountName = match?.DisplayName ?? current ?? "Unknown";

            if (Accounts.Count == 0)
            {
                Log.Info("No saved Steam accounts were found on this computer.");
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Could not read saved accounts: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private async Task SwitchAsync()
    {
        var account = SelectedAccount;
        if (account is null) return;

        IsConfirmingSwitch = false;

        await RunAsync($"Switching to {account.DisplayName}", () =>
        {
            var progress = new Progress<string>(m =>
            {
                BusyMessage = m;
                Log.Detail(m);
            });

            // Always take a safety backup: this writes to loginusers.vdf and the registry. Steam
            // stays closed until the switch is written, then starts again signed in as the new account.
            return Services.Backups.RunWithSteamClosedAsync(
                BackupKind.PreAccountSwitch,
                BackupScope.ConfigOnly,
                Services.AppInfo.Version,
                _ => Services.Accounts.SwitchToAsync(account),
                Services.CurrentSettings.CustomLaunchArguments,
                progress);
        }).ConfigureAwait(true);

        await LoadAsync().ConfigureAwait(true);
    }

    /// <summary>Pushed from the shell's status poll, so this page never probes on its own.</summary>
    public void NotifySteamStatusChanged(bool isRunning) => IsSteamRunning = isRunning;
}
