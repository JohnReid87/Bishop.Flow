#requires -Version 5.1
<#
.SYNOPSIS
    One-command install for Bishop.Flow.

.DESCRIPTION
    Takes a fresh `git clone` to a running, auto-starting install:
      1. Checks prerequisites (.NET SDK matching the project TFM) — warns
         clearly but never hard-fails on a missing one.
      2. Publishes a self-contained, single-file exe to the install folder.
      3. On an NVIDIA machine, downloads + SHA256-verifies + extracts the pinned GPU runtime
         beside the exe — the CUDA 13 runtime and cuBLAS, cuDNN 9, and sherpa-onnx's CUDA build of
         ONNX Runtime — so the Parakeet GPU model is offered and runs out of the box.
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

# Pinned CUDA 13.0.2 redist archives. sherpa-onnx's CUDA build (below) is built against CUDA 13,
# so the redist MUST be 13.x, not 12.x. Any 13.x is ABI-compatible at the cublas64_13 soname level;
# pinning the exact archives + SHA256 keeps installs reproducible. Hashes are NVIDIA's own, from
# redistrib_13.0.2.json.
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

# Pinned cuDNN 9.29 for CUDA 13, which ONNX Runtime's CUDA provider needs. Hash is NVIDIA's own,
# from https://developer.download.nvidia.com/compute/cudnn/redist/redistrib_9.29.0.json.
$CudnnArchive = @{
    Url    = 'https://developer.download.nvidia.com/compute/cudnn/redist/cudnn/windows-x86_64/cudnn-windows-x86_64-9.29.0.40_cuda13-archive.zip'
    Sha256 = '45EF0EF560BE027D3D3FEBACF6C1025A055766FF029F585BDD80481EC6078E3A'
}
$CudnnDllPattern = 'cudnn*64_9.dll'

# sherpa-onnx's CUDA build. The NuGet package's ONNX Runtime is CPU-only, so on an NVIDIA machine
# its native DLLs are replaced by this build's, which run the CPU model too. The version MUST match
# the org.k2fsa.sherpa.onnx package in Bishop.Flow.csproj: the C# bindings call into these DLLs.
# Hash is GitHub's own, from the release asset's digest.
$SherpaCudaVersion = '2.0.4'
$SherpaCudaArchive = @{
    Url    = "https://github.com/k2-fsa/sherpa-onnx/releases/download/v$SherpaCudaVersion/sherpa-onnx-v$SherpaCudaVersion-cuda-13.x-cudnn-9.x-onnxruntime1.28.2-win-x64-cuda.tar.bz2"
    Sha256 = '7D8FB59CCF774A79C3718F93E7FA96FF0444D1F3BC5615DEE238245651F5187A'
}
$SherpaCudaDlls = @('onnxruntime.dll', 'onnxruntime_providers_cuda.dll', 'onnxruntime_providers_shared.dll', 'sherpa-onnx-c-api.dll')

# Every publish puts the CPU-only sherpa-onnx DLLs back beside the exe, so the CUDA build's are kept
# here and copied over them on each install, rather than downloaded again.
$SherpaCudaCache = Join-Path $InstallDir "gpu-runtime\sherpa-onnx-$SherpaCudaVersion-cuda"

# Native files every install must have, checked after publish. A build change once dropped native
# DLLs from the publish without failing it, and leftovers from an older install hid that.
$RequiredNativeFiles = @('sherpa-onnx-c-api.dll', 'onnxruntime.dll')

# What the app checks for before it offers the GPU model (GpuRuntime.RequiredFiles).
$GpuRuntimeFiles = @(
    'onnxruntime_providers_cuda.dll', 'onnxruntime_providers_shared.dll', 'cudnn64_9.dll',
    'cudart64_13.dll', 'cublas64_13.dll', 'cublasLt64_13.dll'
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

function Get-VerifiedArchive {
    # Downloads an archive into $Work and verifies it before anything is extracted: a corrupt or
    # truncated download must hard-fail rather than land bad DLLs beside the exe. -ne is
    # case-insensitive, so hash casing never matters.
    param([hashtable]$Archive, [string]$Work)

    $name = Split-Path $Archive.Url -Leaf
    $path = Join-Path $Work $name

    Write-Step "Downloading $name"
    # The progress bar slows Windows PowerShell's download of a large file many times over.
    $previous = $ProgressPreference
    $ProgressPreference = 'SilentlyContinue'
    try {
        Invoke-WebRequest -Uri $Archive.Url -OutFile $path -UseBasicParsing
    }
    finally {
        $ProgressPreference = $previous
    }

    $actual = (Get-FileHash -Path $path -Algorithm SHA256).Hash
    if ($actual -ne $Archive.Sha256) {
        throw "SHA256 mismatch for $name (expected $($Archive.Sha256), got $actual). Refusing to extract an unverified archive."
    }
    Write-Ok 'SHA256 verified'
    return $path
}

function Expand-ArchiveFile {
    # Windows' own tar (bsdtar) reads both .zip and .tar.bz2, and is much faster than Expand-Archive
    # on an archive of over a gigabyte.
    param([string]$Path, [string]$Destination)

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    & (Join-Path $env:SystemRoot 'System32\tar.exe') -xf $Path -C $Destination
    if ($LASTEXITCODE -ne 0) {
        throw "Extracting $(Split-Path $Path -Leaf) failed (tar exit $LASTEXITCODE)."
    }
}

function Copy-FoundFile {
    # Archives nest their DLLs under versioned folders; copy by filename so the inner folder name
    # never has to be hardcoded.
    param([string]$From, [string]$Name, [string]$To)

    $found = Get-ChildItem -Path $From -Recurse -Filter $Name | Select-Object -First 1
    if (-not $found) {
        throw "Expected $Name was not found in the extracted archive."
    }
    Copy-Item -Path $found.FullName -Destination (Join-Path $To $Name) -Force
}

function Install-GpuRuntime {
    param([string]$InstallDir)

    $work = Join-Path $env:TEMP ("bishop-flow-gpu-" + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $work | Out-Null
    try {
        # CUDA runtime and cuBLAS, beside the exe. Publish never deletes them, so a re-run skips them.
        if ($CudaRedistDlls | Where-Object { -not (Test-Path (Join-Path $InstallDir $_)) }) {
            foreach ($archive in $CudaRedistArchives) {
                $zip = Get-VerifiedArchive -Archive $archive -Work $work
                Expand-ArchiveFile -Path $zip -Destination (Join-Path $work 'cuda')
            }
            foreach ($dll in $CudaRedistDlls) {
                Copy-FoundFile -From (Join-Path $work 'cuda') -Name $dll -To $InstallDir
            }
            Write-Ok 'Placed the CUDA runtime and cuBLAS beside the exe'
        }
        else {
            Write-Step 'CUDA runtime already present — skipping download'
        }

        # cuDNN, beside the exe, likewise kept across publishes.
        if (-not (Test-Path (Join-Path $InstallDir 'cudnn64_9.dll'))) {
            $zip = Get-VerifiedArchive -Archive $CudnnArchive -Work $work
            Expand-ArchiveFile -Path $zip -Destination (Join-Path $work 'cudnn')
            Get-ChildItem -Path (Join-Path $work 'cudnn') -Recurse -Filter $CudnnDllPattern |
                Copy-Item -Destination $InstallDir -Force
            Write-Ok 'Placed cuDNN beside the exe'
        }
        else {
            Write-Step 'cuDNN already present — skipping download'
        }

        # sherpa-onnx's CUDA build: cached, then copied over the CPU-only DLLs publish just wrote.
        if ($SherpaCudaDlls | Where-Object { -not (Test-Path (Join-Path $SherpaCudaCache $_)) }) {
            $archive = Get-VerifiedArchive -Archive $SherpaCudaArchive -Work $work
            Expand-ArchiveFile -Path $archive -Destination (Join-Path $work 'sherpa')
            New-Item -ItemType Directory -Force -Path $SherpaCudaCache | Out-Null
            foreach ($dll in $SherpaCudaDlls) {
                Copy-FoundFile -From (Join-Path $work 'sherpa') -Name $dll -To $SherpaCudaCache
            }
        }
        foreach ($dll in $SherpaCudaDlls) {
            Copy-Item -Path (Join-Path $SherpaCudaCache $dll) -Destination (Join-Path $InstallDir $dll) -Force
        }
        Write-Ok "Placed sherpa-onnx $SherpaCudaVersion's CUDA build beside the exe"
    }
    finally {
        Remove-Item -Path $work -Recurse -Force -ErrorAction SilentlyContinue
    }

    $missing = @($GpuRuntimeFiles | Where-Object { -not (Test-Path (Join-Path $InstallDir $_)) })
    if ($missing.Count -gt 0) {
        throw ("The GPU runtime is incomplete; missing:`n  " + ($missing -join "`n  "))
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
# csproj) keeps the sherpa-onnx and ONNX Runtime DLLs beside the exe, where the GPU runtime step
# below can replace them and CUDA can find its own DLLs.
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

# --- GPU runtime (NVIDIA machines only) ----------------------------------------------------------
if (Test-NvidiaGpu) {
    Install-GpuRuntime -InstallDir $InstallDir
    Write-Ok 'GPU runtime ready: the Parakeet GPU model is offered and is the default'
}
else {
    Write-Step 'No NVIDIA GPU detected (nvidia-smi absent or failed) — skipping the GPU runtime; Parakeet will run on the CPU'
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
