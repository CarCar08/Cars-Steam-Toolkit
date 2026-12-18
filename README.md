# Car's Steam Toolkit

**Restart, repair, clean and organise Steam from one fast, native app.** Instant Steam restarts, a games library with real filters, cache cleanup that shows you the size before it deletes anything, configuration backups, one-click account switching and a tidy Steam-style interface in dark and light.

[![Version](https://img.shields.io/badge/version-2.6.0-66c0f4)](https://github.com/CarCar08/Cars-Steam-Toolkit/releases/latest)
[![CI](https://github.com/CarCar08/Cars-Steam-Toolkit/actions/workflows/ci.yml/badge.svg)](https://github.com/CarCar08/Cars-Steam-Toolkit/actions/workflows/ci.yml)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20(x64)-0078d4)
![.NET](https://img.shields.io/badge/.NET-10-512bd4)
![Dependencies](https://img.shields.io/badge/NuGet%20packages-0-3fb950)
![Tests](https://img.shields.io/badge/tests-136%20passing-3fb950)
[![License: MIT](https://img.shields.io/badge/license-MIT-lightgrey)](LICENSE)

<p align="center"><img src="docs/images/dashboard.png" alt="Car's Steam Toolkit, the Dashboard page in the dark theme" width="860"></p>

> Windows 10 and 11, 64-bit. Nothing else to install: the .NET runtime is bundled. Free and open source (MIT). Not code-signed yet (see [Install](#install)). Independent project, **not affiliated with or endorsed by Valve**; Steam is a trademark of Valve Corporation.

## Install

1. Download **`Cars-Steam-Toolkit-v<version>-Setup.exe`** (or the **Portable** zip) and `SHA256SUMS.txt` from the **[Releases page](https://github.com/CarCar08/Cars-Steam-Toolkit/releases/latest)**.
2. Double-click the Setup file **as yourself**. No administrator rights are needed, because it installs for your account only. Windows SmartScreen will say **"Windows protected your PC"** because the app isn't code-signed yet: click **More info › Run anyway**. To check the download first: `(Get-FileHash .\Cars-Steam-Toolkit-v2.6.0-Setup.exe).Hash` must match the line in `SHA256SUMS.txt`.
3. Choose your shortcuts and click **Install**. Open **Car's Steam Toolkit** from the Start menu.

**Prefer no install?** Unzip the Portable zip anywhere and run the exe. Everything it saves stays in a `Data` folder beside it, so you can keep it on a USB stick and nothing is written to the registry.

Upgrading from an older version is the same: run the new Setup and it updates in place, carrying your settings across. The full [install guide](docs/install.md) covers every option, uninstalling, antivirus warnings and troubleshooting.

## What it does

| Page | |
|---|---|
| **Dashboard** | Games installed, total size, libraries, who Steam signs in as, and how much space is **reclaimable**, all at a glance. **Restart / Start / Stop Steam** and **Open Library** one click away, plus a per-drive bar showing how much of each drive Steam is using. |
| **Steam Control** | **Quick Restart**, Start, Stop, **Restart Web Helper** (fixes a blank store or library without closing Steam), **Big Picture**, **Offline mode** and **Run as Administrator**. Shortcuts straight to Steam's Store, Library, Friends and Downloads, and to the Steam, games, user-data and logs folders. |
| **Games Library** | Every installed game across **all** your Steam libraries, with sizes, last-played dates and install status. **Filter** by library, drive, status, activity and size band, **search**, **sort**, **export to CSV**, launch, open the folder, verify files, open the store page, or edit a game's **launch options**. Click a drive tile to see only that drive. |
| **Disk Cleanup** | See exactly how big each Steam cache is **before** anything is touched: browser cache, HTTP cache, logs, crash dumps, depot cache, and shader caches and partial downloads per drive. Tick what you want, press **Clear selected**. Also finds **leftover game folders** that no installed game owns and sends them to the Recycle Bin. |
| **Maintenance** | **Full Repair** (stop, back up, clear caches, start Steam with verification), **Verify Steam's files**, and a **Steam servers** check. The **Steam Libraries** panel lists every library Steam knows about and can **remove dead entries** left behind by a re-lettered or removed drive. **Configuration backups** with checksum verification, one-click restore and automatic safety backups. |
| **Accounts** | Pick which saved Steam account signs in next and switch with one click. Your password and Steam Guard files are never read or changed. |
| **Settings** | Dark, light or follow-Windows theme, custom launch options, start with Windows, keep running in the tray, a global **Quick Restart** shortcut, notifications, safety options and a Steam-location detector. |

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/images/control.png" alt="Steam Control"><br><sub><b>Steam Control</b>: instant restart and every way to start Steam</sub></td>
    <td width="50%"><img src="docs/images/games.png" alt="Games Library"><br><sub><b>Games Library</b>: filters, search, sort and per-drive totals</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/disk.png" alt="Disk Cleanup"><br><sub><b>Disk Cleanup</b>: measured first, deleted only when you say so</sub></td>
    <td width="50%"><img src="docs/images/maintenance.png" alt="Maintenance"><br><sub><b>Maintenance</b>: repair, server check, library list and backups</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/accounts.png" alt="Accounts"><br><sub><b>Accounts</b>: switch the saved account Steam signs in as</sub></td>
    <td width="50%"><img src="docs/images/settings-light.png" alt="Settings in the light theme"><br><sub><b>Settings</b>, shown in the <b>light theme</b></sub></td>
  </tr>
</table>

Every page in both themes, with a walkthrough of each, is in the **[user guide](docs/user-guide.md)**.

## Fast by design

- **Restart, Stop and Start end Steam's processes immediately.** There is no waiting for Steam's own shutdown and no "closing game" dialog. That is the point of the app. Because it is abrupt, **a configuration backup is taken automatically first** (switch it off in Settings if you prefer).
- Pages load their data **when you open them**, not at start-up, so the app opens straight to the window even with huge libraries.
- Everything runs in the background with a progress indicator; the window never freezes.
- A single self-contained executable, with **zero NuGet dependencies**.

## Safe by default

- **Nothing is deleted until you press the button.** Disk Cleanup shows real sizes first and nothing is ticked that carries a risk: *Partial downloads* is marked **CAUTION** and starts unticked.
- **Your games are never deleted.** Leftover folders go to the **Recycle Bin**, so a mistake can be undone.
- **Backups before risky actions** (clearing caches, repairing, switching account, saving launch options, editing the library list). Backups carry a checksum for every file so they can be **verified**, not just trusted, and safety backups are never pruned by the retention limit.
- **Edits to Steam's files are surgical.** The app changes only the bytes it needs to rather than regenerating a file, refuses to write while Steam is running (Steam would overwrite the change on exit), and **re-reads the result to verify it** before reporting success.
- **Honest results.** Every action reports what actually happened. A failure is never logged as a success.
- **No telemetry, no accounts, no admin rights.** The only network traffic is a reachability check against `store.steampowered.com` and `steamcommunity.com` for the Steam servers card. Details: **[docs/security.md](docs/security.md)**.

## Keyboard shortcuts

| | |
|---|---|
| **Ctrl+1** … **Ctrl+7** | Jump to Dashboard, Steam Control, Games Library, Disk Cleanup, Maintenance, Accounts, Settings |
| **F5** | Refresh the current page |
| **Ctrl+F** · **Esc** | Focus the games search box · clear it |
| **Enter** · **double-click** | Launch the selected game · open its install folder |
| **Ctrl+C** | Copy the selected rows or text |
| **Ctrl+L** | Show, collapse or hide the activity log |
| **Ctrl+Shift+D** | Copy a diagnostics report (version, Steam paths, libraries, drives, recent log) |
| **Ctrl+Alt+R** (off by default, changeable) | **Quick Restart** from any program |

Text is **selectable and copyable everywhere it is useful**: drag-select in the activity log, right-click for a menu, and right-click a game for *Copy name / install path / size / App ID*.

## Your data

| | |
|---|---|
| `%LOCALAPPDATA%\Car's Steam Toolkit\settings.json` | Your choices, plain JSON (safe to back up or edit). |
| `%LOCALAPPDATA%\Car's Steam Toolkit\Backups` | Steam configuration backups (zip files with a checksum manifest). |
| `%LOCALAPPDATA%\Car's Steam Toolkit\Logs` | Activity logs. |
| `%LOCALAPPDATA%\Programs\Car's Steam Toolkit` | The installed program (Setup edition). |
| `.\Data` beside the exe | All of the above for the **Portable** edition. |

Uninstalling offers to **keep or remove** your settings and backups, so a reinstall never has to start from scratch.

## Documentation

| | |
|---|---|
| **[Install guide](docs/install.md)** | Setup vs Portable, SmartScreen and antivirus, upgrading, uninstalling, FAQ and troubleshooting. |
| **[User guide](docs/user-guide.md)** | One section per page, with screenshots in both themes and tips. |
| **[Security & privacy](docs/security.md)** | Exactly what the app reads, changes and connects to, and the safety rules it enforces. |
| **[Building](docs/building.md)** | Build from source, project layout, tests, packaging. |
| **[Releases](RELEASES.md)** | Every version with checksums. [Changelog](CHANGELOG.md). |
| **[Contributing](CONTRIBUTING.md)** · [Security policy](SECURITY.md) · [Third-party notices](THIRD-PARTY-NOTICES.md) | |

**Found a problem?** Press **Ctrl+Shift+D** in the app, then [open an issue](https://github.com/CarCar08/Cars-Steam-Toolkit/issues/new/choose) and paste the report. It contains versions, Steam paths, library status and recent log lines; no Steam account names, no Steam IDs and no game list (it does contain folder paths, so skim it before posting).

## Development

```powershell
# 136 tests, no packages to restore
dotnet run --project SteamToolkit.Tests\SteamToolkit.Tests.csproj -c Debug

# build the installer and portable edition
pwsh -File build\publish.ps1
```

Needs the **.NET 10 SDK** on Windows. **Layout:** `SteamToolkit` (the app, which is also its own installer, uninstaller and portable edition), `SteamToolkit.Shared` (themes, the Valve KeyValues parser and writer, helpers), `SteamToolkit.Tests` (a dependency-free test harness), `build` and `tools`. `SteamToolkitInstaller` and some `Services\*.cs` files are superseded 1.x code kept for reference and excluded from the build. See [docs/building.md](docs/building.md) and [CLAUDE.md](CLAUDE.md) for the engineering constraints that aren't obvious from the code.

## Trademarks

Steam and the Steam logo are trademarks of Valve Corporation. This project is independent and not affiliated with, sponsored by or endorsed by Valve.

## License

[MIT](LICENSE)
