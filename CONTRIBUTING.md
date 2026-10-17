# Contributing

Thanks for wanting to help. Bug reports, ideas and pull requests are all welcome.

## Reporting a bug

1. In the app press **Ctrl+Shift+D** to copy a diagnostics report.
2. [Open an issue](https://github.com/CarCar08/Cars-Steam-Toolkit/issues/new/choose) and paste it.

**Skim the report first.** It contains folder paths, which can include your Windows user name. **Never attach a Steam configuration backup**: backups include your saved account names.

## Building and testing

See [docs/building.md](docs/building.md). The short version:

```powershell
dotnet run --project SteamToolkit.Tests\SteamToolkit.Tests.csproj -c Debug   # all green before you open a PR
```

## Ground rules

- **No NuGet packages.** The shipping projects have none, on purpose: no supply chain to audit and nothing to restore. The test harness lives in the repo for the same reason. If you believe something genuinely needs a package, open an issue to discuss it first.
- **Read [`CLAUDE.md`](CLAUDE.md) before touching the theme layer or process control.** It lists the WPF traps that have already caused real bugs. Most are enforced by guard tests (`DesignSystemGuardTests`, `ThemeGuardTests`); if one fails, read its message before changing the test.
- **Honest results.** Every fallible operation returns an `OpResult`, and the caller logs what actually happened. Never log success for something that might have failed.
- **Steam's files are edited surgically**, with Steam closed, after a backup, and verified afterwards. See [docs/security.md](docs/security.md#editing-steams-files-safely). Don't regenerate a Steam file you could splice.
- **Don't delete anything the user didn't ask to delete**, and prefer the Recycle Bin.
- **Match the surrounding code**: naming, comment density and idiom. Comments explain *why*, especially when something looks wrong but isn't.

## Pull requests

- Keep each PR to one change, and say **why**, not just what.
- **Add or update tests.** Bug fixes should come with a test that fails without the fix.
- For UI changes, include **screenshots in both the dark and light themes**, and check the page at the default window size. Looking at a real capture has found more bugs in this project than reading XAML.
- **Remove personal information from screenshots**, in particular Steam account names on the Dashboard and Accounts pages.
- Update `CHANGELOG.md` for anything user-visible.

By contributing you agree your work is released under the [MIT license](LICENSE).

## Security issues

Please report these privately. See [SECURITY.md](SECURITY.md).
