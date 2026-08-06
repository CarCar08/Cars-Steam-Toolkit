<#
    Builds and packages Car's Steam Toolkit.

    One publish produces one binary that serves four roles - the app, the setup wizard, the
    uninstaller and the portable edition - selected at runtime by command-line flag, by a marker
    file beside the exe, or by the executable's own filename. V1 instead embedded a complete copy
    of the published app inside a second self-contained app, shipping the .NET runtime twice for
    a 143 MB installer; this approach roughly halves that.

    NOTE ON QUOTING: the output path contains an apostrophe, spaces and parentheses. Every path
    here uses double-quoted strings and Join-Path, and arguments are passed as arrays, because a
    PowerShell single-quoted string cannot contain a bare apostrophe.

    ARCHIVE POLICY: -OutputDir ("..\Releases") holds ONLY the current version. Before shipping a new
    version, move the outgoing release to "..\Older Versions\v<old>\" and export its source with
    `git archive --format=zip -o source-v<old>.zip v<old>`. This script does not do that for you.

        pwsh -File build\publish.ps1
        pwsh -File build\publish.ps1 -SkipTests
#>

[CmdletBinding()]
param(
    [string]$OutputDir = (Join-Path (Split-Path -Parent $PSScriptRoot) "Releases"),
    [switch]$SkipTests,
    [switch]$NoIcon
)

$ErrorActionPreference = 'Stop'

$repoRoot    = Split-Path -Parent $PSScriptRoot
$appProject  = Join-Path $repoRoot "SteamToolkit\SteamToolkit.csproj"
$testProject = Join-Path $repoRoot "SteamToolkit.Tests\SteamToolkit.Tests.csproj"
$publishDir  = Join-Path $repoRoot "publish\app"

function Write-Step([string]$message) {
    Write-Host ""
    Write-Host "=== $message ===" -ForegroundColor Cyan
}

function Assert-LastExitCode([string]$what) {
    if ($LASTEXITCODE -ne 0) { throw "$what failed with exit code $LASTEXITCODE." }
}

# ---------------------------------------------------------------- icon
if (-not $NoIcon) {
    Write-Step "Regenerating application icon"
    & pwsh -NoProfile -File (Join-Path $repoRoot "tools\generate-icon.ps1")
    Assert-LastExitCode "Icon generation"
}

# ---------------------------------------------------------------- tests
if (-not $SkipTests) {
    Write-Step "Running test suite"
    # No extra switches after the project: anything unrecognised is forwarded to the test
    # runner and treated as a name filter, which silently selects zero tests.
    & dotnet run --project $testProject -c Debug
    Assert-LastExitCode "Test suite"
}

# ---------------------------------------------------------------- clean
Write-Step "Cleaning previous output"
if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}

# ---------------------------------------------------------------- publish
Write-Step "Publishing self-contained single file"

$publishArgs = @(
    "publish", $appProject,
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", "true",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true",
    "-p:DebugType=none",
    "-o", $publishDir,
    "--nologo"
)

# PublishTrimmed is deliberately NOT used: trimming is unsupported for WPF and produces an app
# that builds cleanly and then fails at runtime when a type is resolved reflectively.

& dotnet @publishArgs
Assert-LastExitCode "Publish"

$builtExe = Join-Path $publishDir "CarsSteamToolkit.exe"
if (-not (Test-Path -LiteralPath $builtExe)) {
    throw "Expected published executable not found at $builtExe"
}

# ---------------------------------------------------------------- package
Write-Step "Packaging deliverables"

$portableDir = Join-Path $OutputDir "Portable"

foreach ($dir in @($OutputDir, $portableDir)) {
    if (-not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
}

# The setup deliverable is the same binary named "...Setup.exe" - the filename is what puts it
# into setup mode when no flag is given.
$setupExe    = Join-Path $OutputDir "Car's Steam Toolkit Setup.exe"
$portableExe = Join-Path $portableDir "Car's Steam Toolkit.exe"

# A previously launched copy holds a lock on its own image. Note that Windows takes the process
# name from the filename, so a portable copy shows up as "Car's Steam Toolkit", not
# "CarsSteamToolkit" - matching on one name alone misses it.
Get-Process -ErrorAction SilentlyContinue |
    Where-Object {
        try { $_.Path -and $_.Path.StartsWith($OutputDir, [StringComparison]::OrdinalIgnoreCase) } catch { $false }
    } |
    ForEach-Object {
        Write-Host "  Closing running copy: $($_.ProcessName) (PID $($_.Id))"
        Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
    }

function Copy-WithRetry([string]$source, [string]$destination) {
    for ($attempt = 1; $attempt -le 10; $attempt++) {
        try {
            Copy-Item -LiteralPath $source -Destination $destination -Force -ErrorAction Stop
            return
        }
        catch {
            if ($attempt -eq 10) { throw }
            Start-Sleep -Milliseconds 800
        }
    }
}

Copy-WithRetry $builtExe $setupExe
Copy-WithRetry $builtExe $portableExe

# A marker file beside the portable copy makes it store its data in .\Data instead of
# %LOCALAPPDATA%. It lives in a subfolder so it cannot affect the setup binary next to it.
Set-Content -LiteralPath (Join-Path $portableDir "Portable") -Value "" -NoNewline

# Remove artefacts left behind by diagnostic runs so they never ship.
foreach ($stray in @("startup-trace.log")) {
    foreach ($dir in @($OutputDir, $portableDir)) {
        $path = Join-Path $dir $stray
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue }
    }
}

$version = (Get-Item -LiteralPath $builtExe).VersionInfo.ProductVersion
if ($version -and $version.Contains("+")) { $version = $version.Split("+")[0] }
if (-not $version) { $version = "2.0.0" }

# ---------------------------------------------------------------- readme
$readme = @"
Car's Steam Toolkit $version
================================================================

WHAT IS IN THIS FOLDER

  Car's Steam Toolkit Setup.exe
      Installs the app for your user account only. No administrator rights
      are required and nothing outside your user profile is changed. It adds
      a Start Menu entry and appears in Windows Settings > Apps > Installed
      apps, with a working Uninstall button.

      If Steam Toolkit v1 is already installed, setup carries your settings
      and Steam configuration backups across, then removes the old version
      so you are left with a single entry.

  Portable\Car's Steam Toolkit.exe
      Runs without installing anything. All settings, logs and backups are
      kept in the "Data" folder beside it, so the whole folder can be moved
      or copied to a USB stick. Nothing is written to the registry.

      The empty file named "Portable" in that folder is what selects
      portable mode. Keep it there.

FIRST RUN

  The app finds Steam automatically. If it does not, open Settings and use
  "Re-detect" to see exactly where it looked.

WHERE YOUR DATA LIVES

  Installed:  %LOCALAPPDATA%\Car's Steam Toolkit
  Portable:   the Data folder beside the executable

  Settings and Steam configuration backups are stored separately from the
  program itself, so uninstalling never destroys them. Uninstall offers to
  keep or remove them.

UNINSTALLING

  Windows Settings > Apps > Installed apps > Car's Steam Toolkit, or the
  "Uninstall Car's Steam Toolkit" entry in the Start Menu. For the portable
  copy, just delete the folder.

SAFETY NOTES

  - Your games are never deleted by this app. Uninstalling a game hands off
    to Steam's own confirmation prompt.
  - Leftover folders removed by Disk Cleanup go to the Recycle Bin, so
    anything removed by mistake can be restored.
  - Account switching changes only which saved account Steam signs in as.
    Passwords and Steam Guard files are never read or modified.

Built $(Get-Date -Format 'd MMMM yyyy')
"@

Set-Content -LiteralPath (Join-Path $OutputDir "README.txt") -Value $readme -Encoding UTF8

# ---------------------------------------------------------------- checksums
$checksumLines = @("SHA-256 checksums - Car's Steam Toolkit $version", "")

foreach ($file in @($setupExe, $portableExe)) {
    $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    $name = $file.Substring($OutputDir.Length).TrimStart('\')
    $checksumLines += "$hash  $name"
}

Set-Content -LiteralPath (Join-Path $OutputDir "checksums.txt") -Value ($checksumLines -join "`r`n") -Encoding UTF8

# ---------------------------------------------------------------- summary
Write-Step "Done"
Write-Host "Version:  $version"
Write-Host "Output:   $OutputDir"
Write-Host ""

Get-ChildItem -LiteralPath $OutputDir -Recurse -File |
    Sort-Object FullName |
    ForEach-Object {
        $relative = $_.FullName.Substring($OutputDir.Length).TrimStart('\')
        "{0,-44} {1,8:N1} MB" -f $relative, ($_.Length / 1MB)
    }
