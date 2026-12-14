#requires -Version 5.1
<#
.SYNOPSIS
    One-command install for Bishop.Flow.

.DESCRIPTION
    Takes a fresh `git clone` to a running, auto-starting install:
      1. Checks prerequisites (.NET SDK matching the project TFM) — warns
         clearly but never hard-fails on a missing one.
      2. Publishes a self-contained, single-file exe to the install folder.
      3. Moves a GPU runtime left beside the exe by an older install into local app data, where
         the app now keeps it. (On an NVIDIA machine without one, the app offers the download in
         Settings.)
      4. Creates a Start Menu shortcut. (The app registers itself to start at sign-in, per its
         Start with Windows setting.)
      5. Launches the app to the system tray.

    Re-running republishes cleanly over an existing install with no manual cleanup.

.PARAMETER InstallDir
    Target folder for the published exe. Defaults to %LOCALAPPDATA%\Programs\Bishop.Flow
    — a per-user location that other standard users cannot write, so the native DLLs beside
    the exe are not a DLL-search-order hijack surface. Overridable for a custom location.
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Bishop.Flow')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$RepoRoot = $PSScriptRoot
$Project  = Join-Path $RepoRoot 'src\Bishop.Flow\Bishop.Flow.csproj'
$ExeName  = 'Bishop.Flow.exe'
$ExePath  = Join-Path $InstallDir $ExeName

function Write-Step($message) { Write-Host "==> $message" -ForegroundColor Cyan }
function Write-Ok($message)   { Write-Host "    $message" -ForegroundColor Green }

# Native files every install must have, checked after publish. A build change once dropped native
# DLLs from the publish without failing it, and leftovers from an older install hid that.
$RequiredNativeFiles = @('sherpa-onnx-c-api.dll', 'onnxruntime.dll')

# The GPU runtime lives under local app data, where the app downloads it (Settings > GPU) and an
# update can't remove it. Installs from before that kept it beside the exe; Move-LegacyGpuRuntime
# moves those files across once, so nothing is downloaded again. Keep in step with GpuRuntime.Build
# and GpuRuntime.RequiredFiles.
$GpuRuntimeDir = Join-Path $env:LOCALAPPDATA 'Bishop\Flow\gpu-runtime\sherpa-onnx-2.0.4-cuda13'
$GpuRuntimeFiles = @(
    'sherpa-onnx-c-api.dll', 'onnxruntime.dll', 'onnxruntime_providers_cuda.dll',
    'onnxruntime_providers_shared.dll', 'cudnn64_9.dll', 'cudart64_13.dll', 'cublas64_13.dll',
    'cublasLt64_13.dll'
)
$LegacySherpaCache = Join-Path $InstallDir 'gpu-runtime'
$LegacyCudaPatterns = @('cudart64_13.dll', 'cublas64_13.dll', 'cublasLt64_13.dll', 'cudnn*64_9.dll')

function Test-GpuRuntime([string]$Directory) {
    return -not ($GpuRuntimeFiles | Where-Object { -not (Test-Path (Join-Path $Directory $_)) })
}

function Move-LegacyGpuRuntime {
    $sherpaCache = Get-ChildItem -Path $LegacySherpaCache -Directory -Filter 'sherpa-onnx-2.0.4-cuda' -ErrorAction SilentlyContinue |
        Select-Object -First 1
    $legacyCuda = @($LegacyCudaPatterns | ForEach-Object { Get-ChildItem -Path $InstallDir -Filter $_ -File -ErrorAction SilentlyContinue })

    if (-not (Test-GpuRuntime $GpuRuntimeDir) -and $sherpaCache -and $legacyCuda.Count -gt 0) {
        $staging = "$GpuRuntimeDir.partial"
        Remove-Item -Path $staging -Recurse -Force -ErrorAction SilentlyContinue
        New-Item -ItemType Directory -Force -Path $staging | Out-Null
        Copy-Item -Path (Join-Path $sherpaCache.FullName '*.dll') -Destination $staging -Force
        $legacyCuda | Copy-Item -Destination $staging -Force
        if (Test-GpuRuntime $staging) {
            Move-Item -Path $staging -Destination $GpuRuntimeDir
            Write-Ok "Moved the GPU runtime to $GpuRuntimeDir"
        }
        else {
            Remove-Item -Path $staging -Recurse -Force
            Write-Warning 'The old GPU runtime beside the exe was incomplete; download GPU support from Settings instead.'
        }
    }

    # Once the runtime is in its new home, the copies beside the exe are no longer used. Kept if the
    # move didn't happen, so nothing is lost that would need downloading again.
    if (Test-GpuRuntime $GpuRuntimeDir) {
        $legacyCuda | Remove-Item -Force
        Remove-Item -Path $LegacySherpaCache -Recurse -Force -ErrorAction SilentlyContinue
    }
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
$processName = [IO.Path]::GetFileNameWithoutExtension($ExeName)
$running = Get-Process -Name $processName -ErrorAction SilentlyContinue
if ($running) {
    Write-Step 'Stopping the running Bishop.Flow instance so its exe can be replaced'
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

# Self-contained single-file win-x64. IncludeNativeLibrariesForSelfExtract=false (set in the
# csproj) keeps the sherpa-onnx and ONNX Runtime DLLs beside the exe as plain files. These are the
# CPU-only build; the GPU runtime's own copies are loaded from local app data instead.
& dotnet publish $Project `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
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

# --- GPU runtime ---------------------------------------------------------------------------------
Move-LegacyGpuRuntime
if (Test-GpuRuntime $GpuRuntimeDir) {
    Write-Ok 'GPU runtime present: the Parakeet GPU model is offered and is the default'
}
else {
    Write-Step 'No GPU runtime: on an NVIDIA machine, download GPU support from Settings'
}

# --- Autostart -----------------------------------------------------------------------------------
# The app registers itself to start at sign-in (the Start with Windows setting, through the per-user
# Run key), so the Startup-folder shortcut older installs made would start it twice: remove it.
$oldStartupShortcut = Join-Path ([Environment]::GetFolderPath('Startup')) 'Bishop.Flow.lnk'
if (Test-Path $oldStartupShortcut) {
    Remove-Item -Path $oldStartupShortcut -Force
    Write-Ok 'Removed the old Startup-folder shortcut; the app now starts itself at sign-in (Settings)'
}

# --- Start Menu shortcut -------------------------------------------------------------------------
# Per-user Programs (not all-users CommonPrograms) because install.ps1 runs unelevated. A flat Programs\Bishop.Flow.lnk keeps the app fully searchable from
# the Start menu. No IconLocation — the shortcut inherits the embedded exe icon, so there's a
# single source of truth. Re-running overwrites in place, leaving no stale/duplicate entry.
Write-Step 'Creating Start Menu shortcut'
$programsDir       = [Environment]::GetFolderPath('Programs')
$startMenuShortcut = Join-Path $programsDir 'Bishop.Flow.lnk'

$wshShell = New-Object -ComObject WScript.Shell
$menuShortcut = $wshShell.CreateShortcut($startMenuShortcut)
$menuShortcut.TargetPath       = $ExePath
$menuShortcut.WorkingDirectory = $InstallDir
$menuShortcut.Description      = 'Bishop.Flow push-to-talk dictation'
$menuShortcut.Save()
Write-Ok "Shortcut created at $startMenuShortcut"

# --- Launch --------------------------------------------------------------------------------------
Write-Step 'Launching Bishop.Flow'
Start-Process -FilePath $ExePath
Write-Ok 'Bishop.Flow is starting to the system tray.'
