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

    The GPU model is available when the app has downloaded GPU support (Settings > GPU).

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

$Project = Join-Path $PSScriptRoot 'tools\Bishop.Flow.Bench\Bishop.Flow.Bench.csproj'
$Exe     = Join-Path $PSScriptRoot 'tools\Bishop.Flow.Bench\bin\Release\net10.0-windows\Bishop.Flow.Bench.exe'

dotnet build $Project -c Release --nologo -v quiet | Out-Host
if ($LASTEXITCODE -ne 0) {
    throw 'The bench failed to build.'
}

& $Exe @BenchArgs
exit $LASTEXITCODE
