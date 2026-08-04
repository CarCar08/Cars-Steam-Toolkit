# Two-stage release publish for Steam Toolkit.
#
# Stage 1 publishes the main app as a self-contained single-file win-x64 exe.
# Stage 2 copies that exe into the installer's embedded Payload/, then publishes the
# installer the same way, producing the single distributable SteamToolkitInstaller.exe.
#
# Run from anywhere; paths below are resolved relative to this script's location.

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$appProject = Join-Path $root "SteamToolkit\SteamToolkit.csproj"
$installerProject = Join-Path $root "SteamToolkitInstaller\SteamToolkitInstaller.csproj"
$appPublishDir = Join-Path $root "publish\app"
$installerPublishDir = Join-Path $root "publish\installer"
$payloadPath = Join-Path $root "SteamToolkitInstaller\Payload\SteamToolkit.exe"
$finalDeliverable = (Join-Path $root "SteamToolkitInstaller.exe")

$publishArgs = @(
    "-c", "Release",
    "-r", "win-x64",
    "--self-contained", "true",
    "-p:PublishSingleFile=true",
    "-p:IncludeNativeLibrariesForSelfExtract=true",
    "-p:EnableCompressionInSingleFile=true"
)

Write-Host "==> Stage 1: publishing SteamToolkit (main app)..." -ForegroundColor Cyan
dotnet publish $appProject @publishArgs -o $appPublishDir
if ($LASTEXITCODE -ne 0) { throw "Main app publish failed." }

Write-Host "==> Copying published app exe into installer payload..." -ForegroundColor Cyan
Copy-Item -Path (Join-Path $appPublishDir "SteamToolkit.exe") -Destination $payloadPath -Force

Write-Host "==> Stage 2: publishing SteamToolkitInstaller..." -ForegroundColor Cyan
dotnet publish $installerProject @publishArgs -o $installerPublishDir
if ($LASTEXITCODE -ne 0) { throw "Installer publish failed." }

Write-Host "==> Copying final installer to deliverable path..." -ForegroundColor Cyan
Copy-Item -Path (Join-Path $installerPublishDir "SteamToolkitInstaller.exe") -Destination $finalDeliverable -Force

$size = (Get-Item $finalDeliverable).Length
Write-Host ("==> Done. {0} ({1:N1} MB)" -f $finalDeliverable, ($size / 1MB)) -ForegroundColor Green
