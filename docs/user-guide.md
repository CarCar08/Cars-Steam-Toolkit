# User guide

A walkthrough of every page in Car's Steam Toolkit. New here? Read [the install guide](install.md) first.

**Contents:** [Getting around](#getting-around) · [Dashboard](#dashboard) · [Steam Control](#steam-control) · [Games Library](#games-library) · [Disk Cleanup](#disk-cleanup) · [Maintenance](#maintenance) · [Accounts](#accounts) · [Settings](#settings) · [Activity log](#the-activity-log) · [Tray icon](#the-tray-icon) · [Tips](#tips)

---

## Getting around

The **navigation rail** on the left switches pages; the status lights at its bottom show whether **Steam is running** (with its process ID) and whether **Steam's services are reachable**. The **activity log** along the bottom records everything the app does.

| | |
|---|---|
| **Ctrl+1 … Ctrl+7** | Dashboard, Steam Control, Games Library, Disk Cleanup, Maintenance, Accounts, Settings |
| **F5** | Refresh the page you are on |
| **Ctrl+L** | Show, collapse or hide the activity log |
| **Ctrl+Shift+D** | Copy a diagnostics report to the clipboard |

The app **remembers the page you were on** and opens there next time. Pages load their data the first time you open them, so start-up is instant.

---

## Dashboard

<p align="center"><img src="images/dashboard.png" alt="Dashboard, dark theme" width="760"></p>

Everything at a glance.

- **Games installed / Total size / Libraries**: counted across every Steam library on every drive.
- **Signed in as**: the Steam account Steam will sign in to next.
- **Reclaimable space**: how much the Disk Cleanup caches could free. It says *Not measured* until you press **Measure now**, because measuring means walking folders and the Dashboard never does that without being asked.
- **Quick actions**: **Restart Steam** (the green one), **Start Steam**, **Stop Steam** and **Open Library**.
- **Drives**: for each drive that holds a library, how much of it Steam is using. The coloured segment is Steam's share; the grey is everything else on the drive.

---

## Steam Control

<p align="center"><img src="images/control.png" alt="Steam Control, dark theme" width="760"></p>

**Quick Restart** is the headline: it ends every Steam process and starts Steam again, which fixes most store, library and friends-list problems.

> **Instant, not graceful.** Stop, Start and Restart end Steam's processes directly (children first: web helper, overlay, error reporters, the Steam service, then Steam itself) and then wait for them to be really gone before restarting. That is why there is no waiting and no "closing game" dialog. Because ending a process abruptly can interrupt Steam mid-write, the app takes a configuration backup first unless you turned that off.

| Card | What it does |
|---|---|
| **Start Steam** | Launches Steam if it is not already running. |
| **Stop Steam** | Ends Steam. |
| **Restart Web Helper** | Restarts **only** Steam's browser component. Use this for a blank store or library page; it does not close Steam or your games. |
| **Restart in Big Picture** | Restarts Steam in its controller-friendly interface. |
| **Restart Offline** | Restarts Steam without connecting to its servers. |
| **Restart as Admin** | Restarts Steam with elevated rights. Windows asks for your permission. |

Below those, **Open in Steam** jumps to the **Store, Library, Friends and Downloads**, and **Open folder** opens the **Steam folder, Games folder, User data** and **Steam logs** in Explorer.

Any **custom launch options** you set in Settings are added every time this app starts or restarts Steam.

---

## Games Library

<p align="center"><img src="images/games.png" alt="Games Library, dark theme" width="760"></p>

Every installed game across **all** your Steam libraries, read directly from Steam's own manifests.

### The summary tiles
**Games** and **Size shown** reflect your current filters ("*of 855 GB total*" tells you what the filters are hiding). Beside them is one tile **per drive**: **click a tile to show only the games on that drive.** Right-click a tile for the same option.

### Search, filter and sort
- **Search** by name. Press **Ctrl+F** to jump to it and **Esc** to clear it.
- **Filters**, five dropdowns you can combine freely:
  **library** (any single Steam library), **drive**, **status** (*Installed, Downloading, Incomplete*), **activity** (*Never played, Played this week / this month / this year, Not played in over a year*) and **size** (*Over 50 GB, 10 - 50 GB, Under 10 GB*). The tiles and counts update as you go, and a **Clear filters** button appears.
- **Sort** by **Size**, **Name** or **Last played**.
- **Export CSV** saves exactly the rows you are looking at, filtered and sorted.

### Actions on a game
Each row has buttons for **Launch**, **Open folder**, **Verify files** and **Store page**. The same actions, plus copy commands, are on the **right-click menu**:

| | |
|---|---|
| **Launch** | Starts the game through Steam. **Enter** does the same for the selected row. |
| **Open install folder** | Also **double-click** the row. |
| **Verify files** | Asks Steam to check and repair the game's files. |
| **Store page** | Opens the game's page in Steam. |
| **Copy name / install path / size / App ID** | Right-click menu. **Ctrl+C** copies the selected rows with their headers. |

**Launch options.** Select a game and a bar appears above the list with **Edit launch options**. Steam rewrites its settings on exit, so if it is running, saving **closes it first and starts it again** afterwards; a backup is taken automatically first, and only that one value in Steam's file is changed.

The app **never deletes a game**. To uninstall one, use Steam itself.

### "1 item could not be read"
If a game's manifest is damaged or unreadable it is **reported, never silently dropped**. The banner is selectable, so you can copy the message, and the activity log names the file.

---

## Disk Cleanup

<p align="center"><img src="images/disk.png" alt="Disk Cleanup, dark theme" width="760"></p>

> Disk Cleanup **measures first and deletes only when you press Clear selected.**

### Steam caches
Each row shows what it is, whether Steam rebuilds it, and its **real size on disk**:

| Cache | Notes |
|---|---|
| **Browser cache** | Pages and images for Steam's built-in browser. Rebuilds itself. |
| **HTTP cache** | Store artwork and metadata. Rebuilds itself. |
| **Steam logs** | Diagnostic logs written by the Steam client. |
| **Crash dumps** | Reports kept after Steam or a game crashed. |
| **Depot cache** | Leftover download manifests. Re-fetched when needed. |
| **Shader cache (per drive)** | Compiled shaders. Rebuilt on the next launch; the first load may be a little slower. |
| **Partial downloads (per drive)** · **CAUTION** | Incomplete download data. **Removing it discards any download in progress** on that drive, so it starts unticked. |

Press **Select safe items** to tick everything except the cautionary rows, or **Select none**. The running total shows beside **Clear selected**.

Steam is **closed before clearing and started again afterwards**, because deleting files Steam is using can corrupt them. If *Back up before risky actions* is on (the default), a backup is taken first.

### Leftover game folders
Press **Scan for leftovers** to find folders in your libraries that **no installed game claims**: usually remains of an uninstall. Tick the ones you want and press **Move selected to Recycle Bin**. They go to the **Recycle Bin**, not oblivion, so a mistake can be restored.

---

## Maintenance

<p align="center"><img src="images/maintenance.png" alt="Maintenance, dark theme" width="760"></p>

> **Low disk space warning.** When the drive Steam is installed on has less than a set amount free (2 GB by default; `LowDiskThresholdGb` in `settings.json`), a banner at the top of this page says so, because repairs may need to re-download files.
### Repair
- **Full Repair**: closes Steam, backs up your configuration, clears its caches, then starts Steam with its file verification. Each step reports its own result, so you can see which one failed if something does.
- **Verify Steam's Files**: checks the **Steam client itself** for damage and repairs it. This is separate from verifying a single game, which is done from the Games page.
- **Steam Servers**: shows whether the Steam **Store** and **Community** answer from *this computer*. It is a reachability check, not Valve's own status page, so it tells you whether *you* can reach Steam.

### Steam Libraries
Lists **every library in Steam's own list**, with live status: how many games it holds, or *Not found on disk*. **Copy path** and **Open** are on each row.

**Why this exists:** when a drive's letter changes (or a drive is removed) Steam keeps the old entry forever and warns about it on every start, and Steam offers no way to drop it. If you see *"Library 'E:\SteamLibrary' is listed but not currently available"* in the log, this is where you fix it:

1. Press **Remove entry** on the row marked *Not found on disk* and confirm.

If Steam is running, the app closes it first and starts it again when the edit is done. It backs up Steam's configuration (and stops if that fails), removes the entry from **both** copies of `libraryfolders.vdf` (Steam keeps two and re-syncs them, so editing one is not enough), renumbers what remains, and **re-reads the files to verify the result**. It **refuses** if the folder actually exists on disk, so a drive that is merely unplugged is never treated as stale.

### Configuration backups
Backups hold Steam's **configuration and account list** (so they contain your saved account names: keep them private), never your games. Each records a **SHA-256 checksum for every file**.

| | |
|---|---|
| **Back up now** | Saves a manual backup. |
| **Verify** | Re-checks every file against its checksum. |
| **Restore** | Restores the selected backup after a confirmation; a safety backup of the *current* state is taken first (covering the same files the backup holds), so a restore can itself be undone. Only files the backup's manifest lists, with matching checksums, are written. Steam is closed once and started again once. |
| **Delete** | Removes the selected backup. |
| **Open folder** | Opens the backups folder. |

Manual backups are pruned beyond the retention count in your settings (10 by default). **Safety backups** (taken automatically before risky actions) are **never pruned**.

---

## Accounts

<p align="center"><img src="images/accounts.png" alt="Accounts, dark theme" width="760"></p>

Shows the accounts Steam has saved on this PC, most recent first, with the one it will sign in to next. Select one and press **Switch to selected account**. Steam signs in as that account the next time it starts, **without asking for a password**, provided that account chose *Remember my password* in Steam.

- Steam rewrites its sign-in settings when it exits, so if it is running the app **closes it first**, makes the switch, and **starts it again** signed in as the new account. The confirmation says so before anything happens.
- A configuration backup is taken first.
- Only the **choice of which account signs in** is changed. **Passwords and Steam Guard files are never read or modified.**

---

## Settings

<p align="center"><img src="images/settings-light.png" alt="Settings, light theme" width="760"></p>

| Section | Option |
|---|---|
| **Appearance** | **Theme**: Dark, Light or *Follow Windows*. Applies immediately. |
| **Steam** | **Custom launch options** added whenever this app starts or restarts Steam (for example `-silent -noreactlogin`). **Start Steam with Windows** (minimised). **Launch Steam when this app starts.** |
| **This app** | **Start this app with Windows** (hidden, in the notification area). **When you close the window:** keep running in the notification area, or exit completely. **Show notifications** when a background action finishes while the window is hidden. **Global shortcut for Quick Restart**, off by default because shortcuts can clash with other software (default `Ctrl+Alt+R` once enabled). |
| **Safety** | **Back up before risky actions** (on by default). **Detailed logging** records every file touched during a cleanup. |
| **About** | Version, build date, whether this is the *Installed* or *Portable* edition, where it is located, where its settings file is, **Open settings folder**, and **Detected Steam locations** with a **Re-detect** button that shows exactly where the app looked. |

---

## The activity log

Every action reports what **actually** happened: green for success, amber for a warning, red for an error, grey for information. The log keeps the most recent 2,000 lines.

- **Select text** by dragging, then **Ctrl+C** copies **just the selection**. Right-click for *Copy selection*, *Select all*, *Copy whole log*, *Export to file* and *Clear log*.
- Buttons at the top right **copy**, **save** or **clear** the log.
- **Drag the divider** to resize it; **Ctrl+L** or the arrow beside *Activity log* collapses it, and it can be hidden entirely. A warning or error **re-opens a hidden log** so a failure is never missed.

---

## The tray icon

With *keep running in the notification area* chosen, closing the window hides the app instead of quitting, and the first time you do it the app tells you where it went. The tray icon's menu shows Steam's status and offers **Quick Restart Steam**, **Start Steam**, **Stop Steam**, **Restart Web Helper**, **Open Car's Steam Toolkit** and **Exit**. Double-clicking the icon brings the window back.

---

## Tips

- **Blank store, library or friends list?** Try **Restart Web Helper** first. It's the gentlest fix.
- **Steam acting up generally?** **Quick Restart**, then **Full Repair** if it persists.
- **Short of space?** **Dashboard › Measure now**, then **Disk Cleanup**. Check **Leftover game folders** too.
- **Warning about a drive that no longer exists?** **Maintenance › Steam Libraries.**
- **Something not working as expected?** **Ctrl+Shift+D** copies a diagnostics report for an [issue](https://github.com/CarCar08/Cars-Steam-Toolkit/issues/new/choose).
- **Want to see it in the other theme?** Settings › Theme, or `Follow Windows`.

### The light theme

<p align="center"><img src="images/games-light.png" alt="Games Library, light theme" width="760"></p>
