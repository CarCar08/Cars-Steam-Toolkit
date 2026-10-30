# Security & privacy

Car's Steam Toolkit manages a Steam installation, so it deliberately does things that look alarming in isolation: it **ends processes**, **deletes cache folders** and **edits Steam's configuration files**. This page lists every one of them, and the rules that keep each safe, so you can decide for yourself.

**In short:** it runs as **you** (never elevated, except when you press *Restart as Admin*), has **no telemetry and no accounts**, makes **no network connections except two reachability checks**, and **never reads your Steam password or Steam Guard files**.

Report a vulnerability privately: see [SECURITY.md](../SECURITY.md).

---

## 1. Privileges

- The app, the installer and the uninstaller all run as the **current user** and need **no administrator rights**. Setup writes only to `%LOCALAPPDATA%` and `HKCU`.
- The one exception is **Restart as Admin** on the Steam Control page, which restarts *Steam* with elevated rights. Windows shows its normal UAC prompt and you must approve it.
- There is **no service, no scheduled task and no driver**. The only thing that can start the app automatically is a Startup-folder shortcut, and only if you switch on *Start this app with Windows*.

## 2. What it reads

| What | Why |
|---|---|
| `HKCU\Software\Valve\Steam` (install path, current auto-login user) | Find Steam and show who signs in next. |
| `libraryfolders.vdf` | List Steam's libraries. |
| `appmanifest_*.acf` in each library | Build the games list: name, size, install state, last played. **Read-only.** |
| `loginusers.vdf` | List saved accounts: login name, display name, last-used time. |
| Steam's cache folders | Measure sizes for Disk Cleanup. |
| Running processes named `steam*` | Show whether Steam is running, and to end it on request. |

It does **not** read: your Steam password, Steam Guard / `ssfn` files, your game saves, your friends list, your chat, or anything in your browser.

## 3. What it changes

Every row below is something you must **ask for** by pressing a button. Nothing changes on its own, in the background, or at start-up.

| Action | What changes | Safeguards |
|---|---|---|
| **Stop / Start / Restart Steam** | Ends processes named `steamwebhelper`, `GameOverlayUI`, `steamerrorreporter` (and `64`), `steamservice` and `steam` (children first), then waits for them to exit before starting Steam. | Only those exact names. A configuration backup is taken first (default on). Restart waits for the processes to be gone, up to 5 seconds. |
| **Restart Web Helper** | Ends only `steamwebhelper` (Steam restarts it). | Does not close Steam or any game. |
| **Disk Cleanup › Clear selected** | Deletes the contents of the ticked cache folders under your Steam directories: browser cache, HTTP cache, logs, crash dumps, depot cache, shader caches, partial downloads. | Sizes are measured and shown first; partial downloads (which discard in-progress downloads) are marked **CAUTION** and unticked by default; Steam is closed first and restarted after; backup first; folders inside a cache that link somewhere else (junctions, symbolic links) are left alone and reported. |
| **Disk Cleanup › leftover folders** | Moves folders in your libraries that no installed game claims to the **Recycle Bin**. | Recoverable. Nothing is permanently deleted. |
| **Switch account** | Sets the `MostRecent` flag in `loginusers.vdf`, then `AutoLoginUser` in the registry (the file is put back if the registry write fails). | Closes Steam first if it runs and starts it again after. Backup first. Passwords and Steam Guard files are never touched. |
| **Edit launch options** | Replaces **one value** in the game's entry in `localconfig.vdf`. | Closes Steam first if it runs and starts it again after. Backup first. Done by byte-range splice: nothing outside that value can change. |
| **Remove a library entry** | Removes one block from **both** copies of `libraryfolders.vdf` and renumbers the rest. | See below. |
| **Restore a backup** | Overwrites Steam's configuration files with the backup's. Only files listed in the backup's manifest, with matching checksums, are written. | Confirmation first; a safety backup of the current state (same files) is taken first; Steam is closed once and started again once. |
| **Full Repair** | Stop, back up, clear caches, start Steam with verification. | Each step reports its own result. |
| **Start with Windows** (Steam) / (this app) | Adds or removes a shortcut in your Startup folder. | Reversible from the same switch. |

### Editing Steam's files, safely

`localconfig.vdf` can be several megabytes of per-game settings and controller bindings that the app does not model. Parsing and rewriting that file would risk damaging any construct the parser handles imperfectly, so the app **splices**: it records the exact byte range of the one value it wants to change and replaces only that range. A byte outside the range *physically cannot* be altered.

For every edit to a Steam file:

1. **Steam must be closed.** Steam rewrites these files on exit and would silently undo the change. If it is running when you ask for a change, the app closes it, and starts it again only after the edit is written.
2. **A backup is taken first**, and the edit **aborts if the backup fails.**
3. The new content is **re-parsed and checked** against what was intended (entry count, key numbering, every surviving value) **before it is reported as a success.**
4. When Steam keeps duplicate copies (`libraryfolders.vdf` exists in both `config\` and `steamapps\`), **every copy is rewritten in memory first**, so a failure partway cannot leave the two out of step.

Removing a library entry also **refuses when the folder exists on disk**, so an unplugged-but-real drive can never be treated as stale, and **refuses to remove the last remaining library**.

### Backups

Configuration backups are zip files of Steam's config (and, for manual backups, each user's `localconfig.vdf` and `sharedconfig.vdf`). They never contain games. Each stores a **SHA-256 for every file**, checked by **Verify**. Safety backups (taken automatically before risky actions) are never removed by the retention limit; manual backups beyond the limit (10 by default) are pruned.

## 4. What it connects to

| Destination | When | What is sent |
|---|---|---|
| `https://store.steampowered.com/` | Roughly every 2 minutes, and when you press **Check again** | An ordinary HTTPS request, to check the site answers. |
| `https://steamcommunity.com/` | Same | Same. |
| `steam://` links | When you launch a game, verify files, or open the Store, Library, Friends or Downloads | Handed to the Steam client on your PC. Nothing is sent over the network by this app. |

That is all. **There is no telemetry, no crash reporting, no update check, no advertising and no account system.** The reachability checks carry no identifiers beyond what any browser request carries.

## 5. What it stores

All in the [data folder](install.md#choose-an-edition) (`%LOCALAPPDATA%\Car's Steam Toolkit`, or `Data` beside a portable exe):

- `settings.json`: your preferences, plain JSON.
- `Backups\`: configuration backups.
- `Logs\`: activity logs.

> **Backups are private.** They contain copies of Steam's `config.vdf` and `loginusers.vdf`, **including your saved account names**. Treat them like Steam's own `config` folder: do not share them, and do not attach them to issues or upload them anywhere public. (The app's own releases never include any.)

A corrupt `settings.json` is **moved aside** rather than silently reset, so a hand-edit mistake never loses your settings. Nothing is encrypted by the app. Uninstalling lets you keep or remove all of it.

## 6. The diagnostics report

**Ctrl+Shift+D** copies a report to your clipboard (and only your clipboard; nothing is sent). It contains the app version and mode, the OS and .NET versions, the Steam install path and process state, each library with its status, your drives with sizes and free space, and the last 40 log lines. It deliberately **excludes** Steam account names, Steam IDs and the list of games.

It **does** include folder paths, which can contain your Windows user name. Skim it before pasting it anywhere public.

## 7. Supply chain

- **Zero NuGet packages** in every shipping project, so there is no third-party code to audit besides the .NET runtime itself, which is bundled. The test suite is a small in-repo harness for the same reason.
- Releases are built by `build\publish.ps1` from a tagged commit, and each release carries **SHA-256 checksums**.
- The app is **not code-signed yet**, so Windows SmartScreen warns on first run. Verify the checksum, or build it yourself ([Building](building.md)).

## 8. Honest limits

- The app ends Steam's processes **abruptly**, by design. An in-progress Steam write could be interrupted; that is why backups are taken first by default.
- It trusts the files Steam writes. A maliciously crafted `libraryfolders.vdf` or manifest could make it show odd values or report an error, but it parses defensively and reports unreadable files instead of acting on them.
- Anyone who can already run code as you can do everything this app can do without it. It does not try to defend against that.
- It is a hobby project provided **without warranty** (see [LICENSE](../LICENSE)). Keep your own backups of anything you can't lose.
