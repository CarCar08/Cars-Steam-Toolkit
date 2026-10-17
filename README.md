# Car's Steam Toolkit

A Windows desktop app for managing a local Steam installation — process control, games library,
disk reclamation, config backups, account switching and per-game launch options.

.NET 8 · WPF · **zero NuGet dependencies in every shipping project**

---

## Build and run

Requires the .NET 8 SDK. Nothing else — there is no `restore` step that pulls packages, because
there are no packages.

```powershell
# Run the test suite (123 tests)
dotnet run --project SteamToolkit.Tests\SteamToolkit.Tests.csproj -c Debug

# Build the release deliverables (installer + portable, self-contained single file)
pwsh -File build\publish.ps1

# Faster iteration: skip tests and icon regeneration
pwsh -File build\publish.ps1 -SkipTests -NoIcon
```

> **Do not append switches after `--project`** on the test command. The test harness treats any
> unrecognised argument as a test-name filter, so `-v n` or `--no-build` silently selects zero tests
> and still exits 0.

## Project layout

| Project | What it is |
|---|---|
| **`SteamToolkit`** | The application. Also *is* the setup wizard, the uninstaller and the portable edition — one binary serving four roles, selected at runtime by command-line flag, by a `Portable` marker file beside the exe, or by the executable's own filename. |
| **`SteamToolkit.Shared`** | Theme dictionaries, the VDF/KeyValues parser and writer, value converters, `PathUtil`, `OpResult`, `RelayCommand`, `GridLengthAnimation`. No application logic — this is the layer with no opinion about Steam. |
| **`SteamToolkit.Tests`** | The test suite: 123 tests, run as a console app. **This is not scaffolding — it is what makes the theme layer safe to change.** See below. |
| `SteamToolkitInstaller` | **Dead.** The V1 installer, kept for reference. Not in the solution, not built. |

### What `SteamToolkit.Tests` is for

It is a hand-rolled harness — a console `Main` running STA, discovering `[TestFixture]` / `[Test]`
by reflection, with its own `Assert`. That exists so the zero-NuGet rule holds all the way through.

It earns its place because most of this app's real defects were **structural, not logical** — the
kind a normal unit test never sees:

- `DesignSystemGuardTests.Storyboards_contain_no_bindings` catches a fault class that once broke
  every `ProgressBar` in the app at construction time, taking the setup wizard with it. A `Binding`
  inside a `Storyboard` makes the timeline non-freezable, and WPF freezes storyboards when it seals
  a `ControlTemplate`.
- `ThemeGuardTests` enforces that only `App.xaml` merges a colour palette. When that rule was broken,
  light mode silently did nothing at all — merged dictionaries resolve in *reverse*, so a palette
  nested one level down outranked the one being swapped at runtime.
- `VdfParserTests` / `VdfWriterTests` cover surgical byte-range splicing of Steam's config files,
  where a careless rewrite would corrupt a live `localconfig.vdf`.

Run it before and after any change to `SteamToolkit.Shared/Themes/`.

### Reading the source: some files are deliberately dead

`SteamToolkit.csproj` contains a block of `<Compile Remove>` / `<Page Remove>` entries. Superseded V1
sources are still on disk and still in git history, but are **not compiled**. They were kept rather
than deleted so the V1 behaviour stays readable.

The naming convention tells you which is which:

- `ViewModels\*PageViewModel.cs` — **live** (plus `MainWindowViewModel`, `PageViewModelBase`, `ViewModelBase`)
- `ViewModels\MainViewModel.cs`, `ControlViewModel.cs`, `GamesLibraryViewModel.cs`, … — **dead V1**
- `Steam\*.cs` — **live** service layer
- `Services\*.cs` — mixed; anything in the csproj `Remove` block is dead

⚠️ Two different files are named `GamesLibraryService.cs`. `Steam\GamesLibraryService.cs` is live;
`Services\GamesLibraryService.cs` is V1. Check the folder before editing.

## Versions

| Version | Tag | What it was |
|---|---|---|
| 1.1.0 | `v1.1.0` | Original release |
| 2.0.0 | `v2.0.0` | Full UI revamp, light mode fixed, service layer rewritten |
| 2.5.0 | `v2.5.0` | Design-system sweep, library filters, force-kill process control |
| 2.6.0 | `v2.6.0` | Selectable text everywhere, stale Steam library removal, keyboard shortcuts and context menus |

Every version is retrievable as complete source:

```powershell
git checkout v1.1.0        # or v2.0.0, v2.5.0, v2.6.0
```

Compiled installers and portable builds for every version are attached to the
[GitHub Releases](../../releases), with checksums in [RELEASES.md](RELEASES.md). See
[CHANGELOG.md](CHANGELOG.md) for what changed.

## Contributing notes

`CLAUDE.md` in this directory holds the engineering constraints that are not obvious from the code —
WPF rules that each came from a shipped bug, Steam data format quirks, and decisions that look like
bugs but are intentional. Read it before changing the theme layer or the process-control service.

## Safety

The app never deletes games; uninstalling hands off to Steam's own confirmation prompt. Folders
removed by Disk Cleanup go to the Recycle Bin. Account switching changes only which saved account
Steam signs in as — passwords and Steam Guard files are never read or modified.
