# Third-party notices

## NuGet packages

**None.** Every shipping project in this repository has zero package references. The test suite is a small in-repo harness (`SteamToolkit.Tests\Framework`) rather than a test-framework package.

## .NET runtime

Releases are **self-contained**: the .NET 10 runtime and the WPF and Windows Forms libraries are bundled into the executable. They are © Microsoft Corporation and licensed under the **MIT license**. Source and notices: <https://github.com/dotnet/runtime>, <https://github.com/dotnet/wpf>, <https://github.com/dotnet/winforms>.

Windows Forms is used only for the notification-area (tray) icon.

## Fonts and icons

The interface uses fonts that ship with Windows or Windows Terminal/Cascadia (Segoe UI, Cascadia Mono, Consolas and the Windows icon font). They are **not redistributed** with the app. The app uses whatever your system provides.

The application icon is drawn in code by `tools\generate-icon.ps1`; it uses no third-party artwork.

## Trademarks

**Steam** and the Steam logo are trademarks and/or registered trademarks of **Valve Corporation**. Car's Steam Toolkit is an independent project. It is not affiliated with, sponsored by or endorsed by Valve. It reads and edits files in a Steam installation on your own computer and uses Steam's documented `steam://` links.
