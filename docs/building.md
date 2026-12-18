# Building from source

## Requirements

- **Windows 10 or 11, 64-bit.** The app is WPF and uses a few Win32 APIs; it does not build or run elsewhere.
- The **[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)**.
- **PowerShell 7** (`pwsh`) for the build script. Windows PowerShell 5 may work but isn't what it's tested with.
- Git. No Visual Studio is required; any editor works.

There is **nothing to restore from NuGet**: every shipping project has zero package references.

## Get it and test it

```powershell
git clone https://github.com/CarCar08/Cars-Steam-Toolkit.git
cd Cars-Steam-Toolkit

dotnet run --project SteamToolkit.Tests\SteamToolkit.Tests.csproj -c Debug
```

You should see `ALL GREEN - 136 passed`. The suite runs in about a second.

> **Don't add switches after `--project`.** The test harness treats any unrecognised argument as a *test name filter*, so `-v n` or `--no-build` quietly selects **zero tests and still exits 0**. To run a subset on purpose, pass a fixture or test name as the only argument.

Run the app straight from source:

```powershell
dotnet run --project SteamToolkit\SteamToolkit.csproj -c Debug
```

## Project layout

```
SteamToolkit\            the app: WPF shell, view models, Steam services, setup/uninstall
  Steam\                   services that talk to Steam (paths, sessions, libraries, backups, accounts...)
  Services\                app services (settings, activity log, tray, hotkey, single-instance...)
  ViewModels\ Views\       one page view model + view each (*PageViewModel)
  Models\ Converters\ Controls\ Setup\
SteamToolkit.Shared\     no app logic: themes, the Valve KeyValues (VDF) parser/writer, converters, helpers
  Themes\                  Palette.Dark/Light.xaml (colours only), Tokens, Typography, Controls.*.xaml
SteamToolkit.Tests\      the dependency-free test harness and every suite
build\publish.ps1        builds and packages the release
tools\                   icon generator, UI screenshot capture
SteamToolkitInstaller\   superseded 1.x installer, kept for reference, not built
```

**Some files under `SteamToolkit\Services\`, `Models\` and `ViewModels\` are 1.x code that is no longer compiled.** `SteamToolkit.csproj` lists them in `<Compile Remove>` / `<Page Remove>` entries. They stay in the tree so 1.x behaviour is still readable. The naming tells you which is live: `ViewModels\*PageViewModel.cs` and everything in `Steam\` are current. There are two files called `GamesLibraryService.cs`; **`Steam\` is the live one**.

One binary plays four roles (app, installer, uninstaller, portable edition), chosen by a command-line flag, by a `Portable` marker file beside the exe, or by the executable's own filename containing "Setup".

## Build the release

```powershell
pwsh -File build\publish.ps1
```

This regenerates the icon, runs the tests, publishes a **single-file, self-contained win-x64** build, and writes to `Releases\` at the repo root (gitignored):

```
Releases\
  Car's Steam Toolkit Setup.exe        the installer (same binary, named so it starts in setup mode)
  Portable\Car's Steam Toolkit.exe     the portable edition
  Portable\Portable                    marker file that selects portable mode
  README.txt  checksums.txt
```

| Option | |
|---|---|
| `-SkipTests` | Skip the test run. |
| `-NoIcon` | Don't regenerate `app.ico`. |
| `-OutputDir <path>` | Write somewhere other than `Releases\`. |

Things the script does deliberately:

- **No trimming.** `PublishTrimmed` is unsupported for WPF; it builds clean and then fails at runtime when something is resolved by reflection.
- **Closes any running copy** from the output folder, since a running exe locks its own file.
- Quotes every path carefully. The product name contains an apostrophe, which PowerShell single-quoted strings cannot hold.

### Cutting a release

1. Bump `VersionPrefix` in `Directory.Build.props` (the single source of truth; the app, setup and About page all read it) and add a section to `CHANGELOG.md`.
2. **Commit.** Then publish. The binary's `ProductVersion` embeds the commit that was `HEAD` at build time, so building *before* committing stamps it with the parent commit.
3. `git tag -a vX.Y.Z -m "..."`, push the tag.
4. Create the GitHub Release: attach the Setup exe and a zip of the Portable folder (exe plus the `Portable` marker, **never a `Data` folder**), with `SHA256SUMS.txt`. Name the Setup file so it still contains the word *Setup*. Add the checksums to [RELEASES.md](../RELEASES.md).

## Screenshots

`tools\capture-ui.ps1` captures a page of a running build to a PNG using `PrintWindow` (so it never needs focus):

```powershell
pwsh -File tools\capture-ui.ps1 -ExePath <path\to\exe> -OutFile shot.png -Page games -Theme Light
```

Pages: `dashboard, control, games, disk, maintenance, account, settings`. Run a **portable** copy so it uses its own `Data` folder.

> **Never publish a screenshot of your own Steam account.** The Dashboard and Accounts pages show real account names. Replace them with placeholders before committing an image.

## Design rules and gotchas

[`CLAUDE.md`](../CLAUDE.md) records the engineering constraints that are not obvious from the code, each learned from a real bug: WPF merged-dictionary resolution order, why palette brushes can't be animated, why a `Binding` inside a `Storyboard` crashes every control using it, Steam data quirks, and more. **Read it before touching `SteamToolkit.Shared\Themes\`.** Most of those rules are enforced by guard tests, so a violation fails the build rather than a user's machine.
