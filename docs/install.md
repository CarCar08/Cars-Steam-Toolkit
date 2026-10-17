# Install guide

Everything you need to install, update, move or remove Car's Steam Toolkit, and what to do if something doesn't go to plan.

**Contents:** [Requirements](#requirements) · [Choose an edition](#choose-an-edition) · [Install](#install-setup-edition) · [Portable](#run-portable) · [Check the download](#check-your-download) · [Updating](#updating) · [Uninstalling](#uninstalling) · [First run](#first-run) · [Troubleshooting](#troubleshooting) · [FAQ](#faq)

---

## Requirements

- **Windows 10 or 11, 64-bit.**
- **Steam** installed. The app can run without it, but there is nothing to manage.
- Nothing else. The .NET runtime is **bundled inside** the program, so there is no separate download.
- **No administrator rights.** Setup installs for your own account only.

## Choose an edition

Each [release](https://github.com/CarCar08/Cars-Steam-Toolkit/releases/latest) has two downloads. They contain **the same program**; they differ only in where it keeps its files.

| | **Setup** | **Portable** |
|---|---|---|
| File | `Cars-Steam-Toolkit-vX.Y.Z-Setup.exe` | `Cars-Steam-Toolkit-vX.Y.Z-Portable.zip` |
| Installs | Into your user profile, with Start Menu and optional Desktop shortcuts, and an entry in **Settings › Apps** | Nothing; unzip and run |
| Settings and backups | `%LOCALAPPDATA%\Car's Steam Toolkit` | A `Data` folder beside the exe |
| Registry | A per-user uninstall entry only. (*Start with Windows*, if you enable it, uses a shortcut in your Startup folder.) | Untouched |
| Best for | Everyday use | A USB stick, a work PC, or trying it out |

## Install (Setup edition)

1. Download `Cars-Steam-Toolkit-vX.Y.Z-Setup.exe` from the Releases page.
2. Double-click it **normally**. Do not choose *Run as administrator*; it isn't needed.
3. **SmartScreen.** The app is not code-signed yet, so Windows will show **"Windows protected your PC."** Click **More info**, then **Run anyway**. (Signing needs a paid certificate; it is planned. Until then, [check the download](#check-your-download) if you want certainty.)
4. Choose whether to add a **Start Menu** shortcut, a **Desktop** shortcut, and whether to **launch the app when Setup finishes**, then click **Install**.
5. Open **Car's Steam Toolkit** from the Start menu.

It installs to `%LOCALAPPDATA%\Programs\Car's Steam Toolkit`. You can change the location in Setup.

> **Setup mode is chosen by the filename.** The program decides whether to act as the installer, the app or the uninstaller by looking at its own name: a file with **"Setup"** in its name opens the installer. If you rename the downloaded file, keep the word *Setup* in it.

## Run Portable

1. Download `Cars-Steam-Toolkit-vX.Y.Z-Portable.zip` and unzip it somewhere you control (not *Program Files*).
2. Keep the exe and the empty file named **`Portable`** together. That file is what selects portable mode.
3. Run `Car's Steam Toolkit.exe`.

All settings, logs and backups go to a **`Data`** folder next to it, so you can move or copy the whole folder, or carry it on a USB stick. Nothing is written to the registry. To remove it, delete the folder.

## Check your download

Each release includes `SHA256SUMS.txt`. To verify a file, open PowerShell in your Downloads folder and run:

```powershell
(Get-FileHash .\Cars-Steam-Toolkit-v2.6.0-Setup.exe -Algorithm SHA256).Hash
```

The result must match the line for that file in `SHA256SUMS.txt` (case does not matter). If it doesn't, delete the file and download it again.

## Updating

Run the **new Setup** over the old one. It detects the installed version, says *"Version X is already installed. Setup will update it in place,"* and keeps your settings and backups. For **Portable**, unzip the new version over the old folder, keeping your `Data` folder.

If **Steam Toolkit 1.x** is installed, Setup carries your settings and Steam configuration backups across and then removes the old version, so you end up with a single entry. There is no automatic update check; watch the [Releases page](https://github.com/CarCar08/Cars-Steam-Toolkit/releases) (use *Watch › Custom › Releases* on GitHub to be notified).

## Uninstalling

- **Setup edition:** **Settings › Apps › Installed apps › Car's Steam Toolkit › Uninstall**, or the **Uninstall Car's Steam Toolkit** shortcut in the Start Menu (if you chose a Start Menu shortcut). You are asked whether to **keep or remove** your settings and backups, so a reinstall never has to start from scratch.
- **Portable edition:** delete its folder.

Uninstalling the app **never touches Steam or your games.**

## First run

The app finds Steam automatically and reads every library Steam knows about. If it can't, open **Settings › About › Detected Steam locations** and press **Re-detect**: it shows exactly where the app looked.

A sensible first five minutes:

1. **Dashboard**: check the game and library counts look right.
2. **Maintenance › Configuration backups › Back up now**: a known-good copy of your Steam config.
3. **Settings**: pick a theme, decide whether to keep the app in the tray, and optionally enable the **Quick Restart** shortcut.

---

## Troubleshooting

### "Windows protected your PC" / SmartScreen blocks it
Expected for an unsigned app. Click **More info › Run anyway**. You can [verify the file](#check-your-download) first.

### My antivirus flagged it
The app is a **single self-contained executable** that can start and end other programs (that is what restarting Steam *is*) and edit files under your Steam folder. Heuristic scanners sometimes flag that combination. Compare the SHA-256 with `SHA256SUMS.txt` and the [source](https://github.com/CarCar08/Cars-Steam-Toolkit); everything the app does is documented in [Security & privacy](security.md). If your antivirus offers it, submit the file as a false positive.

### The app says Steam wasn't found
Open **Settings › About › Detected Steam locations › Re-detect** to see where it searched. A non-standard install location usually works if Steam was ever run, since it is read from the registry. Please [open an issue](https://github.com/CarCar08/Cars-Steam-Toolkit/issues/new/choose) with the **Ctrl+Shift+D** report if it still can't find it.

### "Library 'X:\SteamLibrary' is listed but not currently available"
Steam keeps an entry for a library whose drive has been re-lettered or removed, and offers no way to delete it. Go to **Maintenance › Steam Libraries**. See the [user guide](user-guide.md#steam-libraries). If the drive is just unplugged, plug it in instead; the app will not offer to remove a folder that exists.

### "Steam must be closed"
Switching accounts, saving a game's launch options and removing a library entry all edit files Steam rewrites when it exits, so Steam has to be closed first, otherwise Steam would overwrite the change. Use **Close Steam** on the page, or **Steam Control › Stop**.

### The app doesn't open a second time
Only one copy runs at a time **per data folder**. If it's already running it may be hidden in the **notification area**: double-click its tray icon. (A portable copy and an installed copy don't block each other.)

### The window disappeared when I closed it
By default, closing hides the app to the tray so the **Quick Restart** shortcut keeps working. Change it in **Settings › When you close the window › Exit completely**.

### "1 item(s) could not be read" on the Games page
One game's manifest couldn't be parsed. The activity log names it, so you can **Verify files** in Steam. Nothing is hidden: every other game still shows.

### Where are the logs?
In the app: the **activity log** at the bottom (you can **export** it). On disk: the `Logs` folder in the data folder (see [the edition table](#choose-an-edition)).

### Reporting a bug
Press **Ctrl+Shift+D** to copy a diagnostics report, then [open an issue](https://github.com/CarCar08/Cars-Steam-Toolkit/issues/new/choose) and paste it. It includes the app version, OS, .NET version, Steam install path and process state, every library with its status, your drives, and the last 40 log lines. It does **not** include Steam account names, Steam IDs or a list of your games. It **does** include folder paths, which may contain your Windows user name, so skim it before posting and edit anything you would rather not share.

---

## FAQ

**Is it safe?** The app never deletes games, asks before clearing caches (showing sizes first), backs up Steam's configuration before risky actions, and verifies edits it makes to Steam's files. It needs no administrator rights and has no telemetry. Read [Security & privacy](security.md) for the full list of what it touches.

**Will it get me banned?** It does not touch game processes, game memory, anti-cheat or any game's network traffic; it restarts Steam, reads Steam's own files and clears Steam's caches, which you can do by hand. It is an independent tool, not endorsed by Valve, and is provided without warranty.

**Why does restarting Steam feel so abrupt?** By design: it ends Steam's processes directly instead of asking Steam to shut down, so there is no wait and no "closing game" dialog. A configuration backup is taken first. See [Steam Control](user-guide.md#steam-control).

**Does it work with games on other drives?** Yes. It reads every library Steam lists, on any drive, and the Games page can filter by drive.

**Does it need to be running for anything?** No. Everything is on-demand, except the optional tray icon and global shortcut.

**Does it phone home or check for updates?** No. The only network access is a check that Steam's Store and Community sites are reachable.

**Can I move the portable folder?** Yes: the whole folder, `Data` included.

**Does it support macOS, Linux or the Steam Deck?** No. It is a Windows desktop app for the Windows Steam client.

**Can I run it from a network drive?** It's untested. Use a local drive.

**Where do I request a feature?** [Open a feature request](https://github.com/CarCar08/Cars-Steam-Toolkit/issues/new/choose).
