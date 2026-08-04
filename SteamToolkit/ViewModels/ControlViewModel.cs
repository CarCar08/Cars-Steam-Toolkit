using System.IO;
using SteamToolkit.Models;
using SteamToolkit.Services;
using SteamToolkit.Shared.Helpers;

namespace SteamToolkit.ViewModels;

public sealed class ControlViewModel : ViewModelBase
{
    private readonly SteamPathService _pathService;
    private readonly SteamProcessService _processService;
    private readonly SteamUriService _uriService;
    private readonly Action<string, LogLevel> _log;

    public AsyncRelayCommand QuickRestartCommand { get; }
    public AsyncRelayCommand StartCommand { get; }
    public AsyncRelayCommand StopCommand { get; }
    public AsyncRelayCommand RestartBigPictureCommand { get; }
    public AsyncRelayCommand RestartOfflineCommand { get; }
    public RelayCommand RestartAsAdminCommand { get; }
    public AsyncRelayCommand KillWebHelperCommand { get; }

    public RelayCommand OpenStoreCommand { get; }
    public RelayCommand OpenLibraryCommand { get; }
    public RelayCommand OpenFriendsCommand { get; }

    public RelayCommand OpenSteamRootCommand { get; }
    public RelayCommand OpenCommonFolderCommand { get; }
    public RelayCommand OpenUserdataCommand { get; }
    public RelayCommand OpenScreenshotsCommand { get; }

    public ControlViewModel(SteamPathService pathService, SteamProcessService processService, SteamUriService uriService, Action<string, LogLevel> log)
    {
        _pathService = pathService;
        _processService = processService;
        _uriService = uriService;
        _log = log;

        QuickRestartCommand = new AsyncRelayCommand(async () =>
        {
            _log("Restarting Steam...", LogLevel.Info);
            await _processService.RestartAsync();
            _log("Steam restart complete.", LogLevel.Success);
        });

        StartCommand = new AsyncRelayCommand(async () =>
        {
            _log("Starting Steam (no-op if already running)...", LogLevel.Info);
            await _processService.StartIfNotRunningAsync();
            _log("Steam start requested.", LogLevel.Success);
        });

        StopCommand = new AsyncRelayCommand(async () =>
        {
            _log("Stopping Steam...", LogLevel.Info);
            await _processService.StopAsync();
            _log("Steam stopped.", LogLevel.Success);
        });

        RestartBigPictureCommand = new AsyncRelayCommand(async () =>
        {
            _log("Restarting Steam in Big Picture mode...", LogLevel.Info);
            await _processService.RestartWithFlagsAsync("-bigpicture");
            _log("Steam restarted in Big Picture mode.", LogLevel.Success);
        });

        RestartOfflineCommand = new AsyncRelayCommand(async () =>
        {
            _log("Restarting Steam in Offline mode...", LogLevel.Info);
            await _processService.RestartWithFlagsAsync("-offline");
            _log("Steam restarted in Offline mode.", LogLevel.Success);
        });

        RestartAsAdminCommand = new RelayCommand(() =>
        {
            _log("Restarting Steam as Administrator (UAC prompt may appear)...", LogLevel.Info);
            _processService.RestartAsAdmin(string.Empty);
        });

        KillWebHelperCommand = new AsyncRelayCommand(async () =>
        {
            _log("Killing steamwebhelper processes only...", LogLevel.Info);
            await _processService.KillWebHelperOnlyAsync();
            _log("steamwebhelper processes killed (Steam will respawn them).", LogLevel.Success);
        });

        OpenStoreCommand = new RelayCommand(() => { _uriService.OpenStore(); _log("Opened Steam Store.", LogLevel.Info); });
        OpenLibraryCommand = new RelayCommand(() => { _uriService.OpenLibrary(); _log("Opened Steam Library.", LogLevel.Info); });
        OpenFriendsCommand = new RelayCommand(() => { _uriService.OpenFriends(); _log("Opened Friends list.", LogLevel.Info); });

        OpenSteamRootCommand = new RelayCommand(() => OpenFolder(_pathService.GetSteamInstallDir(), "Steam root"));
        OpenCommonFolderCommand = new RelayCommand(() =>
        {
            var dir = _pathService.GetSteamInstallDir();
            OpenFolder(dir is null ? null : Path.Combine(dir, "steamapps", "common"), "steamapps\\common");
        });
        OpenUserdataCommand = new RelayCommand(() =>
        {
            var dir = _pathService.GetSteamInstallDir();
            OpenFolder(dir is null ? null : Path.Combine(dir, "userdata"), "userdata");
        });
        OpenScreenshotsCommand = new RelayCommand(() => { _uriService.OpenScreenshots(); _log("Opened Screenshots.", LogLevel.Info); });
    }

    private void OpenFolder(string? path, string label)
    {
        if (path is null)
        {
            _log($"Cannot open {label}: Steam installation not found.", LogLevel.Warning);
            return;
        }

        _uriService.OpenFolder(path);
        _log($"Opened {label} folder.", LogLevel.Info);
    }
}
