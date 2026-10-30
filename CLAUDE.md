# Car's Steam Toolkit

A .NET 10 WPF desktop app for managing a local Steam install: process control, games library,
disk reclamation, config backups, account switching and per-game launch options.

Current version **2.7.0** (`VersionPrefix` in `Directory.Build.props` — the single source of truth;
the app, the setup binary and the About card all read it from there).

> This file is a working guide for contributors and AI coding assistants. It records the
> engineering constraints that are not obvious from the code. Start sessions from the repository
> root so it loads automatically.

## Releases

Compiled builds are **not committed**. Every version is a [GitHub Release](../../releases) with a
Setup installer, a Portable zip and SHA-256 checksums; see [RELEASES.md](RELEASES.md). `publish.ps1`
writes to a gitignored `Releases\` folder at the repo root.

**Release procedure:** bump `VersionPrefix`, update `CHANGELOG.md`, commit, then publish, tag
`vX.Y.Z`, and attach the build to a GitHub Release.

- **Always publish *after* the version-bump commit.** The binary's `ProductVersion` embeds the
  commit that was HEAD at build time, so publishing before committing stamps it with the parent —
  2.5.0 once shipped claiming a commit that predated its own crash fix.
- Build stamps on 2.0.0–2.6.0 refer to commit hashes from before this repository was published;
  the tags are authoritative. The mapping is in [RELEASES.md](RELEASES.md).

## Current state

- Version 2.7.0 (not yet released), **153 tests**. Tags `v1.1.0`, `v2.0.0`, `v2.5.0`, `v2.6.0`.
- Deliberately not done: no live update check, no scheduled cache clearing, `InteractiveCardStyle`
  is defined but unused, `SharedSizeGroup` card alignment was planned and never applied.

## Commands

```powershell
# Run the full test suite (153 tests, all must pass)
dotnet run --project SteamToolkit.Tests\SteamToolkit.Tests.csproj -c Debug

# Build + package the release deliverables
pwsh -File build\publish.ps1

# Faster iteration
pwsh -File build\publish.ps1 -SkipTests -NoIcon
```

Arguments that reach the harness are test-name filters (substring of `Fixture.Method`). Anything
starting with `-` is refused with exit 2, because a stray `-v` used to run only the tests whose
names happened to contain it and still pass. A filtered run prints how many of the total it ran;
no match exits 1. Pass a bare fixture or test name to filter deliberately.

`publish.ps1` writes to `..\Releases\` — `Car's Steam Toolkit Setup.exe`,
`Portable\Car's Steam Toolkit.exe`, `README.txt`, `checksums.txt`. See the promotion rule above
before running it on a version bump.

## Layout

| Project | Role |
|---|---|
| `SteamToolkit.Shared` | Theme dictionaries, VDF parser/writer, converters, `PathUtil`, `OpResult`, `RelayCommand`, `GridLengthAnimation`. No app logic. |
| `SteamToolkit` | The app. Also *is* the setup wizard, the uninstaller and the portable edition — one binary, four roles. |
| `SteamToolkit.Tests` | Hand-rolled harness. Console exe, STA `Main`, reflection discovery over `[TestFixture]`/`[Test]`. |

**Zero NuGet packages in every shipping project.** This is deliberate — no transitive supply chain,
no restore step, no version drift. Don't add one without asking; the test harness in
`SteamToolkit.Tests/Framework/` exists precisely so xUnit isn't needed.

Role selection at runtime is by command-line flag, by a `Portable` marker file beside the exe, or by
the executable's own filename (`...Setup.exe` → setup mode). `build\publish.ps1` publishes once and
copies the same binary twice. V1 embedded a whole second copy of the app inside the installer and
shipped the .NET runtime twice, for 143 MB.

### V1 files are excluded, not deleted

`SteamToolkit.csproj` carries a block of `<Compile Remove>` / `<Page Remove>` entries. The superseded
V1 sources are still on disk and still in git, but are not compiled. **Do not delete them** and do
not "fix" a file you find in there.

The naming rule tells you which is live:

- `ViewModels\*PageViewModel.cs` — **live** (plus `MainWindowViewModel`, `PageViewModelBase`, `ViewModelBase`)
- `ViewModels\ControlViewModel.cs`, `MainViewModel.cs`, `GamesLibraryViewModel.cs`, … — **dead**
- `Steam\*.cs` — **live** service layer
- `Services\*.cs` — mixed; the ones listed in the csproj `Remove` block are dead

Two files named `GamesLibraryService.cs` exist. `Steam\GamesLibraryService.cs` is the live one;
`Services\GamesLibraryService.cs` is V1. Check the path before editing.

## WPF rules that were learned the hard way

Each of these caused a real, shipped bug. `SteamToolkit.Tests/Suites/DesignSystemGuardTests.cs` and
`ThemeGuardTests.cs` enforce most of them structurally — if one fails, read the message before
changing the test.

| Rule | What happens when you break it |
|---|---|
| **Only `App.xaml` may merge a palette.** No file in `Themes/` may merge `Palette.*.xaml`. | Light mode silently does nothing. Merged dictionaries resolve in **reverse** (last merged wins), so a palette nested inside `Controls.xaml` outranked the one `ThemeService` swaps at index 0. This was V1's headline bug. |
| **Never animate a brush.** | Palette brushes carry `po:Freeze="True"`; frozen Freezables throw when animated. Animate `Opacity` on a dedicated overlay `Border` instead — the overlay colours (`ButtonHoverOverlayColor`, `RowHoverOverlayColor`, …) exist for this. |
| **No `Binding` inside a `Storyboard`.** | A binding makes the timeline non-freezable; WPF freezes storyboards when it seals a `ControlTemplate`, so *every instance of the control throws on construction*. This shipped once and broke the entire setup wizard. Use a literal and let the host clip. |
| **Every `Transform` inside a `ControlTemplate` needs `x:Name`.** | Otherwise it is frozen with the template and throws when targeted. See `ThumbSlide` in `Controls.Inputs.xaml`. |
| **Selection and hover/focus must be separate layers.** | Two `Trigger`s writing the same property means the later one silently wins — a selected nav item loses its highlight the moment you hover it. |
| **Clear held animations on completion.** | `BeginAnimation(prop, null)` when a `GridLengthAnimation` finishes. A held animation outranks local values forever, which leaves the activity-log `GridSplitter` dead. |
| **`Border` does not clip children to its `CornerRadius`.** | Square segments poke out of rounded storage bars. Wrap in a `Border.OpacityMask` or clip explicitly. |
| **Win11 rounded corners come from `DwmSetWindowAttribute(33, DWMWCP_ROUND)`.** | `WindowChrome.CornerRadius` does nothing under a custom title bar. |
| **`DynamicResource` for anything theme-swappable.** | `StaticResource` snapshots the dark palette and never updates. In code, the equivalent is `SetResourceReference` — `ActivityLogPresenter` needs it or an old log keeps the previous theme's colours. |
| **`TextBlock` cannot select text.** There is no property for it. | Use `SelectableTextStyle` (a read-only `TextBox`). Its one cost is no `TextTrimming`, so anywhere an ellipsis matters keep the `TextBlock` and offer copy another way. |

Motion tokens live in `Themes/Tokens.xaml` (`Duration*`). Type scale is seven sizes, whole pixels
only (`FontSizeStat/Display/Title/Body/Secondary/Caption`); button heights are
`ButtonHeight` 34 / `ButtonHeightHero` 40 / `ButtonHeightCompact` 28. `HeroButtonStyle` is only for a
button alone in its container — mixing it with `GoButtonStyle` in one row is what made "Restart Steam"
look off-centre.

## Platform and packaging rules

- **`Assembly.Location` is empty under single-file publish.** Use `Environment.ProcessPath`.
- **`PublishTrimmed` is unsupported for WPF.** It builds clean and fails at runtime on the first
  reflective type resolution. Deliberately absent from `publish.ps1`.
- **`InvariantGlobalization` must stay unset.** WPF's text stack crashes at startup without ICU.
  Culture-sensitive output (CSV, settings, registry) passes `InvariantCulture` explicitly instead.
- **Lock targets are `object`.** `System.Threading.Lock` exists since the move to .NET 10, but the
  codebase predates it; don't mix the two.
- **The output path contains an apostrophe** (`Car's Steam Toolkit`). A PowerShell single-quoted
  string cannot hold it. Every path in `build\` uses double quotes and `Join-Path`, and arguments go
  through arrays.
- **The single-instance mutex is scoped by a SHA-256 of the data directory** (`SingleInstanceGuard`),
  so a portable copy and an installed copy don't block each other.
- **Windows takes the process name from the filename** — a portable copy appears as
  `Car's Steam Toolkit`, not `CarsSteamToolkit`. Matching on one name misses it.

## Steam data quirks

- **`BytesToDownload` is non-zero on fully installed games** — it holds the last download's size, not
  remaining work. Installed means `(StateFlags & 4) != 0 && (BytesToDownload == 0 || BytesDownloaded >= BytesToDownload)`.
  Testing `BytesToDownload == 0` alone labels every installed game "Incomplete".
- **`libraryfolders.vdf` has a legacy leaf format** as well as the modern nested one. `VdfParser`
  handles both; don't assume.
- **`localconfig.vdf` is spliced by byte range**, never rewritten. `SourceSpan` on the parsed node
  gives the exact offsets. Steam must be closed first or it overwrites the file on exit.
- **Any edit that needs Steam closed goes through `BackupService.RunWithSteamClosedAsync`**: close
  Steam, back up, edit, start Steam once. `CreateAsync` starts Steam again right after the copy, so
  calling it before an edit is the 2.6.0 bug: the edit then refused ("close Steam first") after a
  pointless restart, and Restore closed Steam a second time while it was still starting.
- **Directory walks skip reparse points.** Junctions and symbolic links inside a cache point at data
  somewhere else (and can loop). `DiskReclamationService` reports them and leaves them alone; a
  cleanup target that is itself a link is still cleared.
- Settings deserialization needs `JsonStringEnumConverter` — without it `"Theme": "Light"` fails and
  the settings file is silently quarantined. `SchemaVersion` defaults to `0`, not
  `CurrentSchemaVersion`, or V1 files look already-migrated.

## Decisions that look like bugs

- **Stop, Start and Restart all force-kill.** This is what the user asked for: instant, no Steam
  "closing game" dialog. The graceful `-shutdown` ladder was *deleted*, not bypassed, so it can't
  creep back in. Kill order is children-first: `steamwebhelper`, `GameOverlayUI`,
  `steamerrorreporter[64]`, `steamservice`, `steam`. `RestartAsync` polls for real exit
  (50 ms interval, 5 s cap) before relaunching.
- **Auto-backup of Steam config defaults to on** *because* of the above.
- `DataGrid` has `CanUserSortColumns="False"` — user sorting fought the view model's own sort.
- `TemplateInstantiationTests` does **not** catch freezable violations. This was measured, not
  assumed: the storyboard-binding fault was reinstated and that fixture still passed, because loading
  a `ResourceDictionary` from a pack URI at test time doesn't seal templates the way compiled BAML
  does. `DesignSystemGuardTests.Storyboards_contain_no_bindings` is the one that catches it.

## Working constraints

- **End every reply that leaves the owner something to do with a "Suggested next steps" section** (a short list at the
  very bottom: what to check, run or decide, in order). The owner asked for this on 2026-10-30.
- **Never trigger a Steam-affecting action without asking** — stop/start/restart, cache clearing,
  config restore. Contributors run this against their real Steam install.
- To verify UI, run the portable build from `publish\app\` (it writes only to `.\Data`) rather than
  an installed copy.
- `tools\capture-ui.ps1` screenshots a running window via `PrintWindow` with `PW_RENDERFULLCONTENT`.
  Looking at a capture has caught more real bugs here than reasoning about the XAML has — use it.

  ```powershell
  pwsh -File tools\capture-ui.ps1 -ExePath publish\app\CarsSteamToolkit.exe -OutFile shot.png -Page Disk -Theme Light
  ```

  It uses `ShowWindow(hwnd, SW_SHOWNOACTIVATE)` deliberately and does not import
  `SetForegroundWindow` at all — focusing a window whose default control is an action button once
  appeared to restart a live Steam mid-capture.

- **Screenshots in `docs/images` must not show real Steam account names.** The Dashboard and Accounts pages do; replace them with placeholders before committing a capture.

## Open threads

- **2026-10-30 bug audit:** 16 findings still open in [docs/dev/audit-2026-10-30.md](docs/dev/audit-2026-10-30.md)
  (what's fixed and the recommended order are at its top).
- **Kill order needs a measurement before it changes.** The children-first rationale ("so nothing
  respawns a parent") looks inverted: `steam.exe` is what respawns `steamwebhelper` (Restart Web
  Helper relies on it), so killing helpers first, with a 3 s wait per process, gives Steam time to
  respawn them. Time a Restart parent-first against children-first on a real install.
- **`steamservice` counts as "Steam still running".** If Steam Client Service is running as SYSTEM,
  the unelevated kill fails and Restart gives up after 5 s. Check whether it is ever up at Stop time.

A custom icon PNG (1024×1024, transparent) can be fed through `tools\generate-icon.ps1` →
`SteamToolkit\Assets\app.ico`.
