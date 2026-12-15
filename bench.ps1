<#
.SYNOPSIS
    Builds and runs the speech benchmark (tools/Wafl.Bench) on your saved dictation clips.

.DESCRIPTION
    Passes its arguments to the bench. With none, opens the bench window, which has every command
    below as a button. Commands:
        help                   every command and option
        clips                  how many clips are saved and reviewed
        review                 open the review window: play each clip, see the words the model
                               was unsure of, and correct its text
        review --console [--all]
                               the same in the terminal, correcting in full or as fixes:
                               Roslin = Roslyn; new get = NuGet
        run [--model <id>] [--glossary] [--beam <n>] [--threads <n>] [--label <text>]
                               transcribe every clip; report speed, and accuracy on reviewed clips
        results                compare past runs
        uncertain [--model <id>] [--glossary] [--below <percent>] [--min-clips <n>]
                               the words the model is unsure of, the replacement suggestions they'd
                               make, and how well that finds real mistakes on reviewed clips
        compare [--engine <id>] [--threads <n>] [--gpu]
                               run other engines (cohere, qwen3, parakeet-v2) over every clip, then
                               score them all against the reviewed clips
        review --disagreements
                               a second pass over only the clips another engine disagrees on
    Clips come from Settings > General > Advanced > Save my dictation clips for benchmarking.

    The GPU model is available when the app has downloaded GPU support (Settings > General >
    Speech model > Download GPU support).

.EXAMPLE
    pwsh bench.ps1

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

$Project = Join-Path $PSScriptRoot 'tools\Wafl.Bench\Wafl.Bench.csproj'
$Exe     = Join-Path $PSScriptRoot 'tools\Wafl.Bench\bin\Release\net10.0-windows\Wafl.Bench.exe'

dotnet build $Project -c Release --nologo -v quiet | Out-Host
if ($LASTEXITCODE -ne 0) {
    throw 'The bench failed to build.'
}

& $Exe @BenchArgs
exit $LASTEXITCODE
