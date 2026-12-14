<#
.SYNOPSIS
    Builds and runs the speech benchmark (tools/Bishop.Flow.Bench) on your saved dictation clips.

.DESCRIPTION
    Passes its arguments to the bench. Commands:
        clips                  how many clips are saved and reviewed
        review [--all]         listen to clips and confirm or correct their text
        run [--model <id>] [--glossary] [--beam <n>] [--threads <n>] [--label <text>]
                               transcribe every clip; report speed, and accuracy on reviewed clips
        results                compare past runs
    Clips come from Settings > Advanced > Save my dictation clips for benchmarking.

    The bench runs from tools/Bishop.Flow.Bench/run. When install.ps1 has installed the GPU runtime,
    its CUDA libraries are copied there from the install folder (once), so the bench can run the GPU
    model with exactly what the app uses.

.EXAMPLE
    pwsh bench.ps1 review

.EXAMPLE
    pwsh bench.ps1 run --model parakeet-unified-gpu --label baseline
#>
[CmdletBinding()]
param(
    [Parameter(ValueFromRemainingArguments)]
    [string[]]$BenchArgs = @()
)

$ErrorActionPreference = 'Stop'

$Project    = Join-Path $PSScriptRoot 'tools\Bishop.Flow.Bench\Bishop.Flow.Bench.csproj'
$BuildDir   = Join-Path $PSScriptRoot 'tools\Bishop.Flow.Bench\bin\Release\net10.0-windows'
$RunDir     = Join-Path $PSScriptRoot 'tools\Bishop.Flow.Bench\run'
$InstallDir = Join-Path $env:LOCALAPPDATA 'Programs\Bishop.Flow'

# The installed app's CUDA build of sherpa-onnx's natives replaces the CPU-only ones a build copies in.
$SherpaCudaDlls = @('onnxruntime.dll', 'onnxruntime_providers_cuda.dll', 'onnxruntime_providers_shared.dll', 'sherpa-onnx-c-api.dll')
$CudaPatterns   = @('cudnn*64_9.dll', 'cudart64_13.dll', 'cublas64_13.dll', 'cublasLt64_13.dll')

dotnet build $Project -c Release --nologo -v quiet | Out-Host
if ($LASTEXITCODE -ne 0) {
    throw 'The bench failed to build.'
}

$gpu = Test-Path (Join-Path $InstallDir 'onnxruntime_providers_cuda.dll')

# Bring the run folder up to date with the build. The build output is never run in place: a build
# would put the CPU-only DLLs back over the CUDA ones each time.
New-Item -ItemType Directory -Force -Path $RunDir | Out-Null
$robocopyArgs = @($BuildDir, $RunDir, '/E', '/NFL', '/NDL', '/NJH', '/NJS', '/NP')
if ($gpu) {
    $robocopyArgs += '/XF'
    $robocopyArgs += $SherpaCudaDlls
}
robocopy @robocopyArgs | Out-Null
if ($LASTEXITCODE -ge 8) {
    throw "Copying the build to the run folder failed (robocopy exit $LASTEXITCODE)."
}

if ($gpu) {
    $files = @($SherpaCudaDlls | ForEach-Object { Get-Item (Join-Path $InstallDir $_) }) +
             @($CudaPatterns | ForEach-Object { Get-ChildItem -Path $InstallDir -Filter $_ })
    foreach ($file in $files) {
        $target = Join-Path $RunDir $file.Name
        if (-not (Test-Path $target) -or (Get-Item $target).Length -ne $file.Length) {
            Write-Host "Copying $($file.Name) from the installed app"
            Copy-Item -Path $file.FullName -Destination $target -Force
        }
    }
}

& (Join-Path $RunDir 'Bishop.Flow.Bench.exe') @BenchArgs
exit $LASTEXITCODE
