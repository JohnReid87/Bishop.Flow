#requires -Version 5.1
<#
.SYNOPSIS
    One-command install for Wafl.

.DESCRIPTION
    Takes a fresh `git clone` to a running, auto-starting install:
      1. Checks prerequisites (.NET SDK matching the project TFM) — warns
         clearly but never hard-fails on a missing one.
      2. Publishes a self-contained, single-file exe to the install folder.
      3. Removes an install from when the app was called Bishop.Flow: its folder, shortcuts and
         start-up entry. (The app moves that install's data across itself on first start.)
      4. Creates a Start Menu shortcut. (The app registers itself to start at sign-in, per its
         Start with Windows setting.)
      5. Launches the app to the system tray. (On an NVIDIA machine, the app offers the GPU
         download in Settings.)

    Re-running republishes cleanly over an existing install with no manual cleanup.

.PARAMETER InstallDir
    Target folder for the published exe. Defaults to %LOCALAPPDATA%\Programs\Wafl
    — a per-user location that other standard users cannot write, so the native DLLs beside
    the exe are not a DLL-search-order hijack surface. Overridable for a custom location.
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Wafl')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$RepoRoot = $PSScriptRoot
$Project  = Join-Path $RepoRoot 'src\Wafl\Wafl.csproj'
$ExeName  = 'Wafl.exe'
$ExePath  = Join-Path $InstallDir $ExeName

function Write-Step($message) { Write-Host "==> $message" -ForegroundColor Cyan }
function Write-Ok($message)   { Write-Host "    $message" -ForegroundColor Green }

# Native files every install must have, checked after publish. A build change once dropped native
# DLLs from the publish without failing it, and leftovers from an older install hid that.
$RequiredNativeFiles = @('sherpa-onnx-c-api.dll', 'onnxruntime.dll')

# The GPU runtime lives under local app data, where the app downloads it (Settings > GPU) and an
# update can't remove it. Keep in step with GpuRuntime.Build and GpuRuntime.RequiredFiles.
$GpuRuntimeBuild = 'sherpa-onnx-2.0.4-cuda13'
$GpuRuntimeFiles = @(
    'sherpa-onnx-c-api.dll', 'onnxruntime.dll', 'onnxruntime_providers_cuda.dll',
    'onnxruntime_providers_shared.dll', 'cudnn64_9.dll', 'cudart64_13.dll', 'cublas64_13.dll',
    'cublasLt64_13.dll'
)

# The app was called Bishop.Flow. Its old install, shortcuts and start-up entry are removed below;
# its data (%APPDATA%\Bishop\Flow, %LOCALAPPDATA%\Bishop\Flow) is moved to the Wafl folders by
# the app itself on first start (LegacyDataMigration).
$LegacyName       = 'Bishop.Flow'
$LegacyInstallDir = Join-Path $env:LOCALAPPDATA 'Programs\Bishop.Flow'

function Test-GpuRuntime([string]$Directory) {
    return -not ($GpuRuntimeFiles | Where-Object { -not (Test-Path (Join-Path $Directory $_)) })
}

# --- Prerequisites (warn, never hard-fail) -------------------------------------------------------
Write-Step 'Checking prerequisites'

# Required SDK major is whatever the app targets, parsed from the csproj so this never drifts
# when the TFM is bumped.
$requiredMajor = 8
if (Test-Path $Project) {
    $tfmMatch = [regex]::Match((Get-Content $Project -Raw), '<TargetFramework>net(\d+)\.')
    if ($tfmMatch.Success) {
        $requiredMajor = [int]$tfmMatch.Groups[1].Value
    }
}

$sdkOk = $false
try {
    foreach ($line in (& dotnet --list-sdks)) {
        if ($line -match '^(\d+)\.' -and [int]$Matches[1] -ge $requiredMajor) {
            $sdkOk = $true
        }
    }
}
catch {
    # dotnet not on PATH at all — handled by the warning below.
}

if ($sdkOk) {
    Write-Ok ".NET $requiredMajor SDK found"
}
else {
    Write-Warning "No .NET $requiredMajor SDK found on PATH. Install it from https://dotnet.microsoft.com/download — the publish step below will fail without it."
}

# --- Stop running instance -----------------------------------------------------------------------
# A running copy (it starts itself at sign-in) holds an exclusive lock on the exe,
# so single-file publish fails with "Access to the path ... is denied". Stop it first so re-runs
# republish cleanly, as advertised.
# A copy from before the rename is stopped too, so the new one can move its data.
$processName = [IO.Path]::GetFileNameWithoutExtension($ExeName)
$running = Get-Process -Name $processName, $LegacyName -ErrorAction SilentlyContinue
if ($running) {
    Write-Step 'Stopping the running app so its exe can be replaced'
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
    Write-Ok 'Stopped'
}

# --- Clean previous build output ------------------------------------------------------------------
# MSBuild's incremental publish has been observed to decide the exe and its native-dependency DLLs
# (PresentationNative_cor3.dll, wpfgfx_cor3.dll, etc.) are already up to date against a stale bin/obj
# and skip regenerating them — leaving a broken, incomplete install with no error. Wiping bin/obj
# forces a genuinely clean publish every time.
$ProjectDir = Split-Path $Project -Parent
foreach ($dir in 'bin', 'obj') {
    $path = Join-Path $ProjectDir $dir
    if (Test-Path $path) {
        Remove-Item -Path $path -Recurse -Force
    }
}

# --- Clear stale native runtimes ----------------------------------------------------------------
# Publish overwrites files but never deletes them, so an old install's native DLLs (such as the
# retired Whisper engine's) would survive a publish that no longer produces them, and mask that. The
# runtimes folder is rebuilt by every publish; the GPU runtime beside the exe is kept, as it's a
# large download.
$runtimesDir = Join-Path $InstallDir 'runtimes'
if (Test-Path $runtimesDir) {
    Remove-Item -Path $runtimesDir -Recurse -Force
}

# --- Publish -------------------------------------------------------------------------------------
Write-Step "Publishing $ExeName to $InstallDir"
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null

# Stamp the version from git (the tray menu shows it): "0.1.1" on a release tag, or
# "0.1.1-2-g3ad0900" two commits past it. Without git or a tag, the csproj's version stands.
$versionArgs = @()
$described = $null
if (Get-Command git -ErrorAction SilentlyContinue) {
    $described = git -C $PSScriptRoot describe --tags --match 'v*.*.*' 2>$null
    if ($LASTEXITCODE -ne 0) { $described = $null }
}
if ($described) {
    $versionArgs = @("-p:InformationalVersion=$($described.TrimStart('v'))")
    Write-Ok "Version $($described.TrimStart('v'))"
}

# Self-contained single-file win-x64. IncludeNativeLibrariesForSelfExtract=false (set in the
# csproj) keeps the sherpa-onnx and ONNX Runtime DLLs beside the exe as plain files. These are the
# CPU-only build; the GPU runtime's own copies are loaded from local app data instead.
& dotnet publish $Project `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    @versionArgs `
    -o $InstallDir

if ($LASTEXITCODE -ne 0) {
    Write-Error "dotnet publish failed (exit $LASTEXITCODE). Fix the errors above and re-run install.ps1."
    exit 1
}
Write-Ok "Published to $ExePath"

$missing = @($RequiredNativeFiles | Where-Object { -not (Test-Path (Join-Path $InstallDir $_)) })
if ($missing.Count -gt 0) {
    Write-Error ("The publish is missing native files the app needs:`n  " + ($missing -join "`n  ") +
        "`nThe speech engine won't load. Check the build warnings above (e.g. NETSDK1236).")
    exit 1
}
Write-Ok 'Native runtimes present'

# --- Remove the Bishop.Flow install ---------------------------------------------------------------
# Its data is left alone: the app moves it to the Wafl folders on first start. Its old Start menu
# and Startup shortcuts and Run key entry would start or show the old copy, so they go too.
if (Test-Path $LegacyInstallDir) {
    Write-Step "Removing the old $LegacyName install at $LegacyInstallDir"
    # Just after the old copy exits, its DLLs can stay locked for a moment: retry briefly.
    for ($attempt = 1; Test-Path $LegacyInstallDir; $attempt++) {
        try { Remove-Item -Path $LegacyInstallDir -Recurse -Force -ErrorAction Stop }
        catch {
            if ($attempt -ge 5) { Write-Warning "Couldn't remove $LegacyInstallDir ($_). Delete it by hand."; break }
            Start-Sleep -Milliseconds 500
        }
    }
    if (-not (Test-Path $LegacyInstallDir)) { Write-Ok 'Removed' }
}
foreach ($folder in 'Programs', 'Startup') {
    $shortcut = Join-Path ([Environment]::GetFolderPath($folder)) "$LegacyName.lnk"
    if (Test-Path $shortcut) {
        Remove-Item -Path $shortcut -Force
        Write-Ok "Removed the old shortcut $shortcut"
    }
}
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name $LegacyName -ErrorAction SilentlyContinue

# --- GPU runtime ---------------------------------------------------------------------------------
# Before the app's first start, a runtime downloaded under the old name is still in the old folder.
$GpuRuntimeDir = @(
    (Join-Path $env:LOCALAPPDATA "Wafl\gpu-runtime\$GpuRuntimeBuild"),
    (Join-Path $env:LOCALAPPDATA "Bishop\Flow\gpu-runtime\$GpuRuntimeBuild")
) | Where-Object { Test-GpuRuntime $_ } | Select-Object -First 1
if ($GpuRuntimeDir) {
    Write-Ok 'GPU runtime present: the Parakeet GPU model is offered and is the default'
}
else {
    Write-Step 'No GPU runtime: on an NVIDIA machine, download GPU support from Settings'
}

# --- Start Menu shortcut -------------------------------------------------------------------------
# Per-user Programs (not all-users CommonPrograms) because install.ps1 runs unelevated. A flat Programs\Wafl.lnk keeps the app fully searchable from
# the Start menu. No IconLocation — the shortcut inherits the embedded exe icon, so there's a
# single source of truth. Re-running overwrites in place, leaving no stale/duplicate entry.
Write-Step 'Creating Start Menu shortcut'
$programsDir       = [Environment]::GetFolderPath('Programs')
$startMenuShortcut = Join-Path $programsDir 'Wafl.lnk'

$wshShell = New-Object -ComObject WScript.Shell
$menuShortcut = $wshShell.CreateShortcut($startMenuShortcut)
$menuShortcut.TargetPath       = $ExePath
$menuShortcut.WorkingDirectory = $InstallDir
$menuShortcut.Description      = 'Wafl push-to-talk dictation'
$menuShortcut.Save()
Write-Ok "Shortcut created at $startMenuShortcut"

# --- Launch --------------------------------------------------------------------------------------
Write-Step 'Launching Wafl'
Start-Process -FilePath $ExePath
Write-Ok 'Wafl is starting to the system tray.'
