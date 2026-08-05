using SteamToolkit.Shared.Diagnostics;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.ViewModels;

/// <summary>
/// Steam process control, quick links and folder shortcuts.
///
/// <para>Every command here logs the operation's real <see cref="OpResult"/>. In V1 these
/// methods logged a green success line unconditionally - so "Opened Steam Store." appeared even
/// when the <c>steam://</c> handler was missing and nothing had happened at all.</para>
/// </summary>
public sealed class ControlPageViewModel : PageViewModelBase
{
    public ControlPageViewModel(AppServices services) : base(services)
    {
        QuickRestartCommand = new AsyncRelayCommand(() => RunAsync("Restarting Steam",
            () => Services.Session.RestartAsync(LaunchArguments)));

        StartCommand = new AsyncRelayCommand(() => RunAsync("Starting Steam",
            () => Services.Session.StartAsync(LaunchArguments)));

        StopCommand = new AsyncRelayCommand(() => RunAsync("Stopping Steam",
            () => Services.Session.StopAsync()));

        RestartBigPictureCommand = new AsyncRelayCommand(() => RunAsync("Restarting in Big Picture",
            () => Services.Session.RestartAsync(Combine("-bigpicture"))));

        RestartOfflineCommand = new AsyncRelayCommand(() => RunAsync("Restarting in Offline Mode",
            () => Services.Session.RestartAsync(Combine("-offline"))));

        RestartAsAdminCommand = new AsyncRelayCommand(() => RunAsync("Restarting as administrator",
            () => Services.Session.RestartAsAdminAsync(LaunchArguments)));

        RestartWebHelperCommand = new AsyncRelayCommand(() => RunAsync("Restarting the web helper",
            () => Services.Session.RestartWebHelperAsync()));

        OpenStoreCommand = new RelayCommand(_ => Log.Result(Services.Uri.OpenStore()));
        OpenLibraryCommand = new RelayCommand(_ => Log.Result(Services.Uri.OpenLibrary()));
        OpenFriendsCommand = new RelayCommand(_ => Log.Result(Services.Uri.OpenFriends()));
        OpenDownloadsCommand = new RelayCommand(_ => Log.Result(Services.Uri.OpenDownloads()));

        OpenSteamFolderCommand = new RelayCommand(_ =>
            Log.Result(Services.Uri.OpenFolder(Services.SteamPaths.Current.InstallDir, "the Steam folder")));

        OpenCommonFolderCommand = new RelayCommand(_ =>
            Log.Result(Services.Uri.OpenFolder(Services.SteamPaths.Current.CommonDir, "the games folder")));

        OpenUserDataCommand = new RelayCommand(_ =>
            Log.Result(Services.Uri.OpenFolder(Services.SteamPaths.Current.UserDataDir, "the userdata folder")));

        OpenLogsFolderCommand = new RelayCommand(_ =>
            Log.Result(Services.Uri.OpenFolder(Services.SteamPaths.Current.LogsDir, "the Steam logs folder")));
    }

    public override string Key => "control";
    public override string Title => "Steam Control";
    public override string Subtitle => "Start, stop and restart Steam, and jump straight to the places you use most.";

    /// <summary>
    /// The user's custom launch arguments. In V1 this setting was bound, saved and reloaded -
    /// and then read by nothing at all, so it never affected how Steam was started.
    /// </summary>
    private string LaunchArguments => Services.CurrentSettings.CustomLaunchArguments;

    public bool HasCustomArguments => !string.IsNullOrWhiteSpace(LaunchArguments);

    public string CustomArgumentsDisplay => HasCustomArguments
        ? $"Custom launch options are active: {LaunchArguments}"
        : string.Empty;

    private string Combine(string modeFlag) =>
        string.IsNullOrWhiteSpace(LaunchArguments) ? modeFlag : $"{modeFlag} {LaunchArguments.Trim()}";

    public AsyncRelayCommand QuickRestartCommand { get; }
    public AsyncRelayCommand StartCommand { get; }
    public AsyncRelayCommand StopCommand { get; }
    public AsyncRelayCommand RestartBigPictureCommand { get; }
    public AsyncRelayCommand RestartOfflineCommand { get; }
    public AsyncRelayCommand RestartAsAdminCommand { get; }
    public AsyncRelayCommand RestartWebHelperCommand { get; }

    public RelayCommand OpenStoreCommand { get; }
    public RelayCommand OpenLibraryCommand { get; }
    public RelayCommand OpenFriendsCommand { get; }
    public RelayCommand OpenDownloadsCommand { get; }

    public RelayCommand OpenSteamFolderCommand { get; }
    public RelayCommand OpenCommonFolderCommand { get; }
    public RelayCommand OpenUserDataCommand { get; }
    public RelayCommand OpenLogsFolderCommand { get; }

    /// <summary>Refreshes the custom-arguments banner when settings change.</summary>
    public void NotifyLaunchArgumentsChanged()
    {
        OnPropertyChanged(nameof(HasCustomArguments));
        OnPropertyChanged(nameof(CustomArgumentsDisplay));
    }
}
