#requires -Version 5.1
<#
.SYNOPSIS
    One-command install for Bishop.Flow.

.DESCRIPTION
    Takes a fresh `git clone` to a running, auto-starting install:
      1. Checks prerequisites (.NET SDK matching the project TFM) — warns
         clearly but never hard-fails on a missing one.
      2. Publishes a self-contained, single-file exe to the install folder.
      3. On an NVIDIA machine, downloads + SHA256-verifies + extracts the pinned CUDA 13
         redist DLLs beside the exe so the GPU backend works out of the box.
      4. Creates a Startup-folder shortcut so the app launches on login.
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

# Pinned CUDA 13.0.2 redist archives. Whisper.net.Runtime.Cuda.Windows 1.9.1 ships native libs
# built against CUDA 13 — ggml-cuda-whisper.dll imports cublas64_13.dll — so the redist MUST be
# 13.x, not 12.x (a 12.x cublas leaves the native lib unable to load and the app silently runs on
# CPU). Any 13.x is ABI-compatible at the cublas64_13 soname level; pinning the exact archives +
# SHA256 keeps installs reproducible. Hashes are NVIDIA's own, from redistrib_13.0.2.json.
$CudaRedistBaseUrl = 'https://developer.download.nvidia.com/compute/cuda/redist'
$CudaRedistArchives = @(
    @{
        Url    = "$CudaRedistBaseUrl/cuda_cudart/windows-x86_64/cuda_cudart-windows-x86_64-13.0.96-archive.zip"
        Sha256 = 'A2ED875F9997AA24904FB70CC9DB3ACD9308433CDE99BC8E63EC1271C9DA31B4'
    },
    @{
        Url    = "$CudaRedistBaseUrl/libcublas/windows-x86_64/libcublas-windows-x86_64-13.1.0.3-archive.zip"
        Sha256 = '4AC4847BBE4F7709B244956FCFC32197A2954EE70B155CB67EEBD9EE26F7E339'
    }
)
$CudaRedistDlls = @('cudart64_13.dll', 'cublas64_13.dll', 'cublasLt64_13.dll')

# Native files every install must have, checked after publish. A build change once dropped all of
# Whisper's DLLs from the publish without failing it, and leftovers from an older install hid that.
$RequiredNativeFiles = @(
    'sherpa-onnx-c-api.dll',                            # Parakeet
    'onnxruntime.dll',
    'runtimes\win-x64\whisper.dll',                    # Whisper, CPU
    'runtimes\cuda\win-x64\ggml-cuda-whisper.dll',     # Whisper, NVIDIA
    'runtimes\vulkan\win-x64\ggml-vulkan-whisper.dll' # Whisper, other GPUs
)

function Test-NvidiaGpu {
    # A clean nvidia-smi exit means a CUDA-capable driver is present. A missing executable or
    # non-zero exit means no usable NVIDIA GPU, so the app's CPU fallback is the expected path.
    try {
        & nvidia-smi *> $null
        return ($LASTEXITCODE -eq 0)
    }
    catch {
        return $false
    }
}

function Install-CudaRedist {
    param([string]$InstallDir)

    $work = Join-Path $env:TEMP ("bishop-flow-cuda-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    try {
        foreach ($archive in $CudaRedistArchives) {
            $name = Split-Path $archive.Url -Leaf
            $zip  = Join-Path $work $name

            Write-Step "Downloading $name"
            Invoke-WebRequest -Uri $archive.Url -OutFile $zip -UseBasicParsing

            # Verify before extracting: a corrupt/truncated download must hard-fail rather than
            # land bad DLLs beside the exe. -ne is case-insensitive, so casing never matters here.
            $actual = (Get-FileHash -Path $zip -Algorithm SHA256).Hash
            if ($actual -ne $archive.Sha256) {
                throw "SHA256 mismatch for $name (expected $($archive.Sha256), got $actual). Refusing to extract an unverified archive."
            }
            Write-Ok 'SHA256 verified'

            Expand-Archive -Path $zip -DestinationPath $work -Force
        }

        # Archives extract to <name>-archive\bin\<dll>; copy by filename so the inner archive
        # version string never has to be hardcoded.
        foreach ($dll in $CudaRedistDlls) {
            $found = Get-ChildItem -Path $work -Recurse -Filter $dll | Select-Object -First 1
            if (-not $found) {
                throw "Expected $dll was not found in the extracted CUDA redist archives."
            }
            Copy-Item -Path $found.FullName -Destination (Join-Path $InstallDir $dll) -Force
            Write-Ok "Placed $dll beside the exe"
        }
    }
    finally {
        Remove-Item -Path $work -Recurse -Force -ErrorAction SilentlyContinue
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
# A running copy (the autostart shortcut launches one on login) holds an exclusive lock on the exe,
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
# Publish overwrites files but never deletes them, so an old install's Whisper DLLs would survive a
# publish that no longer produces them (and mask that). The runtimes folder is rebuilt by every
# publish; the CUDA redist DLLs beside the exe are kept, as they're a large download.
$runtimesDir = Join-Path $InstallDir 'runtimes'
if (Test-Path $runtimesDir) {
    Remove-Item -Path $runtimesDir -Recurse -Force
}

# --- Publish -------------------------------------------------------------------------------------
Write-Step "Publishing $ExeName to $InstallDir"
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null

# Self-contained single-file win-x64. IncludeNativeLibrariesForSelfExtract=false (set in the
# csproj) keeps the Whisper native DLLs beside the exe, in the same folder the CUDA redist DLLs
# land in — CUDA can't load if those native libs self-extract to a temp dir instead.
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
        "`nThe speech engines that use them won't load. Check the build warnings above (e.g. NETSDK1236).")
    exit 1
}
Write-Ok 'Native runtimes present (Parakeet, and Whisper for CPU, CUDA and Vulkan)'

# --- CUDA redist (NVIDIA machines only) ----------------------------------------------------------
$haveAllDlls = -not ($CudaRedistDlls | Where-Object { -not (Test-Path (Join-Path $InstallDir $_)) })

if ($haveAllDlls) {
    Write-Step 'CUDA redist DLLs already present — skipping download'
}
elseif (-not (Test-NvidiaGpu)) {
    Write-Step 'No NVIDIA GPU detected (nvidia-smi absent or failed) — skipping CUDA redist; the app will run on CPU'
}
else {
    Install-CudaRedist -InstallDir $InstallDir
}

# --- Autostart shortcut --------------------------------------------------------------------------
Write-Step 'Creating Startup-folder shortcut for autostart-on-login'
$startupDir   = [Environment]::GetFolderPath('Startup')
$shortcutPath = Join-Path $startupDir 'Bishop.Flow.lnk'

$wshShell = New-Object -ComObject WScript.Shell
$shortcut = $wshShell.CreateShortcut($shortcutPath)
$shortcut.TargetPath       = $ExePath
$shortcut.WorkingDirectory = $InstallDir
$shortcut.Description      = 'Bishop.Flow push-to-talk dictation'
$shortcut.Save()
Write-Ok "Shortcut created at $shortcutPath"

# --- Start Menu shortcut -------------------------------------------------------------------------
# Per-user Programs (not all-users CommonPrograms) because install.ps1 runs unelevated, matching
# the Startup shortcut above. A flat Programs\Bishop.Flow.lnk keeps the app fully searchable from
# the Start menu. No IconLocation — the shortcut inherits the embedded exe icon, so there's a
# single source of truth. Re-running overwrites in place, leaving no stale/duplicate entry.
Write-Step 'Creating Start Menu shortcut'
$programsDir       = [Environment]::GetFolderPath('Programs')
$startMenuShortcut = Join-Path $programsDir 'Bishop.Flow.lnk'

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
