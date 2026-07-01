#requires -Version 7.0
<#
.SYNOPSIS
  Runs Stryker.NET mutation testing over Bishop.Flow and emits the canonical
  summary consumed by the /bish-tests skill.

.DESCRIPTION
  1. Runs `dotnet stryker` from the test project directory (config lives in
     tests/Bishop.Flow.Tests/stryker-config.json), producing the standard
     mutation-testing-elements JSON report under StrykerOutput/.
  2. Parses that report and writes the normalized per-class summary at
     TestResults/mutation-summary.json (schemaVersion 1) that the skill reads:
     per module a mutationScore (based on covered code), the covered-mutant
     count, and the list of survived mutants with their quoted original ->
     replacement text.

  Coverage tells you WHETHER a line ran; mutation score tells you whether the
  tests would actually CATCH a bug on that line. /bish-tests targets the
  intersection — well-covered classes whose mutants nonetheless survive.

  Stryker's `break` threshold is pinned to 0 in the config so a weak score
  never fails this script: we always want the summary written so the skill has
  something to read.
#>
[CmdletBinding()]
param(
    # Mutation-score gate (percent) stamped into the summary; the skill defaults to 60.
    [int]$Threshold = 60
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot    = $PSScriptRoot
$resultsDir  = Join-Path $repoRoot 'TestResults'
$summaryPath = Join-Path $resultsDir 'mutation-summary.json'
$testDir     = Join-Path $repoRoot 'tests/Bishop.Flow.Tests'
$strykerOut  = Join-Path $testDir 'StrykerOutput'

New-Item -ItemType Directory -Force -Path $resultsDir | Out-Null

# ---------------------------------------------------------------------------
# 1. Clean prior Stryker output so we never read a stale report.
# ---------------------------------------------------------------------------
if (Test-Path $strykerOut) {
    Remove-Item $strykerOut -Recurse -Force
}

# ---------------------------------------------------------------------------
# 2. Run Stryker from the test project directory. The config there names the
#    project under test and enables the json + html reporters.
# ---------------------------------------------------------------------------
Write-Host "Running mutation tests (this is slow)..." -ForegroundColor Cyan
Push-Location $testDir
try {
    dotnet stryker
    $strykerExit = $LASTEXITCODE
} finally {
    Pop-Location
}
if ($strykerExit -ne 0) {
    Write-Error "dotnet stryker failed (exit $strykerExit). Fix the run before scoping mutation work."
    exit $strykerExit
}

# ---------------------------------------------------------------------------
# 3. Locate the freshest mutation-report.json.
# ---------------------------------------------------------------------------
$report = Get-ChildItem $strykerOut -Recurse -Filter 'mutation-report.json' -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1
if (-not $report) {
    Write-Error "No mutation-report.json found under $strykerOut. Is the 'json' reporter enabled in stryker-config.json?"
    exit 1
}

# ---------------------------------------------------------------------------
# 4. Parse the report -> normalized per-class summary.
#    The report is keyed by absolute file path; each file carries its full
#    source plus a flat list of mutants with 1-based start/end locations.
# ---------------------------------------------------------------------------
Write-Host "Writing $summaryPath..." -ForegroundColor Cyan
$json = Get-Content $report.FullName -Raw | ConvertFrom-Json

function ConvertTo-RepoRelative([string]$absolute) {
    try {
        $rel = [System.IO.Path]::GetRelativePath($repoRoot, $absolute)
    } catch {
        $rel = $absolute
    }
    return ($rel -replace '\\', '/')
}

# src/Bishop.Flow/Settings/SettingsFormLogic.cs -> Bishop.Flow.Settings.SettingsFormLogic
function ConvertTo-ModuleName([string]$repoRelative) {
    $name = $repoRelative -replace '^src/', '' -replace '\.cs$', ''
    return ($name -replace '[\\/]', '.')
}

# Extract the original source text for a mutant span. Columns are 1-based; a
# single-line span is the common case, but Stryker can emit multi-line spans
# (e.g. block mutations), so handle both.
function Get-SourceSpan([string[]]$lines, $start, $end) {
    $sl = [int]$start.line - 1
    $sc = [int]$start.column - 1
    $el = [int]$end.line - 1
    $ec = [int]$end.column - 1
    if ($sl -lt 0 -or $sl -ge $lines.Count) { return '' }
    if ($sl -eq $el) {
        $line = $lines[$sl]
        if ($sc -ge $line.Length -or $sc -lt 0) { return '' }
        $len = [Math]::Min($ec, $line.Length) - $sc
        if ($len -le 0) { return '' }
        return $line.Substring($sc, $len)
    }
    $sb = [System.Text.StringBuilder]::new()
    [void]$sb.Append($lines[$sl].Substring([Math]::Min([Math]::Max($sc, 0), $lines[$sl].Length)))
    for ($i = $sl + 1; $i -lt $el -and $i -lt $lines.Count; $i++) {
        [void]$sb.Append("`n").Append($lines[$i])
    }
    if ($el -lt $lines.Count) {
        [void]$sb.Append("`n").Append($lines[$el].Substring(0, [Math]::Min([Math]::Max($ec, 0), $lines[$el].Length)))
    }
    return $sb.ToString()
}

$modules = foreach ($prop in $json.files.PSObject.Properties) {
    $absolute = $prop.Name
    $file     = $prop.Value

    $lines = ($file.source -replace "`r`n", "`n" -replace "`r", "`n") -split "`n"

    $killed = 0; $timeout = 0; $survived = 0
    $survivors = [System.Collections.Generic.List[object]]::new()

    foreach ($m in $file.mutants) {
        switch ($m.status) {
            'Killed'   { $killed++ }
            'Timeout'  { $timeout++ }
            'Survived' {
                $survived++
                $original = Get-SourceSpan $lines $m.location.start $m.location.end
                $survivors.Add([ordered]@{
                    line        = [int]$m.location.start.line
                    mutator     = [string]$m.mutatorName
                    original    = $original.Trim()
                    replacement = [string]$m.replacement
                })
            }
            # NoCoverage / CompileError / Ignored / Pending are not "covered" and
            # do not count toward the score or the survived list.
        }
    }

    $covered = $killed + $timeout + $survived
    $detected = $killed + $timeout
    $score = if ($covered -gt 0) { [math]::Round(($detected / $covered) * 100, 2) } else { 100.0 }
    $repoRel = ConvertTo-RepoRelative $absolute

    [pscustomobject]@{
        name           = ConvertTo-ModuleName $repoRel
        file           = $repoRel
        mutationScore  = $score
        mutantsCovered = $covered
        survived       = @($survivors)
    }
}

$summary = [ordered]@{
    schemaVersion = 1
    threshold     = $Threshold
    generatedAt   = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    modules       = @($modules | Sort-Object mutationScore)
}

$summary | ConvertTo-Json -Depth 8 | Set-Content -Path $summaryPath -Encoding utf8

$htmlReport = Get-ChildItem $strykerOut -Recurse -Filter 'mutation-report.html' -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1

Write-Host ""
Write-Host "Mutation summary written to $summaryPath" -ForegroundColor Green
if ($htmlReport) {
    Write-Host "HTML report: $($htmlReport.FullName)" -ForegroundColor Green
}
