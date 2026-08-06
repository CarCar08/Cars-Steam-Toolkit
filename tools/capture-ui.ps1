<#
    Screenshots a page of the app to a PNG so the UI can be inspected without a person watching it.

    Looking at a capture has caught more real bugs in this project than reasoning about the XAML
    has - "Not measured" after measuring, installed games labelled "Incomplete", lowercase drive
    letters, the low-res CAUTION chip, and a focus ring that made an entire link invisible were all
    found this way and none of them were visible in the source.

        pwsh -File tools\capture-ui.ps1 -ExePath publish\app\CarsSteamToolkit.exe -OutFile shot.png
        pwsh -File tools\capture-ui.ps1 -ExePath ... -OutFile disk-light.png -Page Disk -Theme Light

    Point -ExePath at the portable build in publish\app - it keeps its settings in .\Data beside the
    executable, so this never touches the user's installed copy.
#>

[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ExePath,
    [Parameter(Mandatory)][string]$OutFile,

    # Which page the app restores to on launch. Omit to capture whatever it opens on.
    [ValidateSet("Dashboard", "Control", "Games", "Disk", "Maintenance", "Account", "Settings")]
    [string]$Page,

    [ValidateSet("Dark", "Light")][string]$Theme = "Dark",

    # WPF needs time to lay out, and several pages scan the disk on load.
    [int]$SettleSeconds = 15
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class CaptureNative {
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
}
"@

# SetForegroundWindow is deliberately NOT imported. Focusing a window whose default control is an
# action button once appeared to restart the user's real Steam mid-capture. PrintWindow with
# PW_RENDERFULLCONTENT does not need focus, so there is no reason to take it.

$ExePath = (Resolve-Path -LiteralPath $ExePath).Path

# Drive the starting page and theme through the app's own settings file rather than a command-line
# flag, so no debug-only entry point has to exist in the shipping binary.
$settings = Join-Path (Join-Path (Split-Path -Parent $ExePath) "Data") "settings.json"

if (Test-Path -LiteralPath $settings) {
    $json = [System.IO.File]::ReadAllText($settings)
    $json = $json -replace '"Theme":\s*"\w+"', "`"Theme`": `"$Theme`""
    if ($Page) {
        # The nav keys are lowercase (PageViewModelBase.Key) and MainWindowViewModel matches them
        # with ordinal equality, so "Games" silently falls back to the Dashboard.
        $key = $Page.ToLowerInvariant()
        $json = $json -replace '"LastPage":\s*"[^"]*"', "`"LastPage`": `"$key`""
    }
    [System.IO.File]::WriteAllText($settings, $json)
}
elseif ($Page -or $Theme -ne "Dark") {
    Write-Warning "No settings.json at $settings - run the app once first, or -Page/-Theme are ignored."
}

$proc = Start-Process -FilePath $ExePath -PassThru
try {
    Start-Sleep -Seconds $SettleSeconds
    $proc.Refresh()
    if ($proc.HasExited) { throw "The app exited with code $($proc.ExitCode) before it could be captured." }

    $hwnd = $proc.MainWindowHandle
    if ($hwnd -eq [IntPtr]::Zero) { throw "No main window handle - the app may have started minimised to tray." }

    # SW_SHOWNOACTIVATE (4): make sure the window is rendered, without giving it focus.
    [void][CaptureNative]::ShowWindow($hwnd, 4)
    Start-Sleep -Seconds 2

    $rect = New-Object CaptureNative+RECT
    [void][CaptureNative]::GetWindowRect($hwnd, [ref]$rect)
    $w = $rect.R - $rect.L
    $h = $rect.B - $rect.T
    if ($w -le 0 -or $h -le 0) { throw "Window reported a $w x $h rect." }

    $bmp = New-Object System.Drawing.Bitmap($w, $h)
    try {
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try {
            $dc = $g.GetHdc()
            # Flag 2 = PW_RENDERFULLCONTENT. Without it a composited WPF window captures as black.
            $ok = [CaptureNative]::PrintWindow($hwnd, $dc, 2)
            $g.ReleaseHdc($dc)
        }
        finally { $g.Dispose() }

        if (-not $ok) { throw "PrintWindow failed." }
        $bmp.Save($OutFile, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $bmp.Dispose() }
}
finally {
    Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
}

$label = if ($Page) { "$Page ($Theme)" } else { $Theme }
Write-Output "Captured $label at ${w}x${h} -> $OutFile"
