#requires -Version 7.0
<#
.SYNOPSIS
  Runs the Bishop.Flow test suite under coverage and emits the canonical summary
  consumed by the /bish-coverage skill.

.DESCRIPTION
  1. Runs `dotnet test` under the Microsoft Testing Platform with its native code
     coverage (`--coverage`), configured by coverage.settings.xml, producing a
     Cobertura XML report under TestResults/.
  2. Runs ReportGenerator to produce the human report
     (TestResults/coverage-report/index.html) and Summary.json.
  3. Parses the Cobertura XML and writes the normalized per-class summary at
     TestResults/coverage-summary.json (schemaVersion 1) that the skill reads.

  Exits non-zero if the test run fails — a red suite invalidates any gap list.
#>
[CmdletBinding()]
param(
    # Line-coverage gate (percent) stamped into the summary; the skill defaults to 80.
    [int]$Threshold = 80
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$repoRoot      = $PSScriptRoot
$resultsDir    = Join-Path $repoRoot 'TestResults'
$reportDir     = Join-Path $resultsDir 'coverage-report'
$summaryPath   = Join-Path $resultsDir 'coverage-summary.json'
$testProject   = Join-Path $repoRoot 'tests/Bishop.Flow.Tests/Bishop.Flow.Tests.csproj'
$coverageSettings = Join-Path $repoRoot 'coverage.settings.xml'

# ---------------------------------------------------------------------------
# 1. Clean prior coverage artifacts so we never read a stale report.
# ---------------------------------------------------------------------------
if (Test-Path $resultsDir) {
    Get-ChildItem $resultsDir -Directory |
        Where-Object { $_.Name -ne 'coverage-report' } |
        Remove-Item -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $resultsDir | Out-Null

# ---------------------------------------------------------------------------
# 2. Run the test suite with coverage.
# ---------------------------------------------------------------------------
Write-Host "Running tests with coverage..." -ForegroundColor Cyan
dotnet test $testProject `
    -- `
    --results-directory $resultsDir `
    --coverage `
    --coverage-output-format cobertura `
    --coverage-output coverage.cobertura.xml `
    --coverage-settings $coverageSettings
if ($LASTEXITCODE -ne 0) {
    Write-Error "dotnet test failed (exit $LASTEXITCODE). Fix the suite before scoping coverage work."
    exit $LASTEXITCODE
}

# ---------------------------------------------------------------------------
# 3. Locate the freshest Cobertura report.
# ---------------------------------------------------------------------------
$cobertura = Get-ChildItem $resultsDir -Recurse -Filter 'coverage.cobertura.xml' |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1
if (-not $cobertura) {
    Write-Error "No coverage.cobertura.xml found under $resultsDir."
    exit 1
}

# ---------------------------------------------------------------------------
# 4. ReportGenerator: human HTML + Summary.json for drilling into classes.
# ---------------------------------------------------------------------------
Write-Host "Generating HTML report..." -ForegroundColor Cyan
reportgenerator `
    "-reports:$($cobertura.FullName)" `
    "-targetdir:$reportDir" `
    "-reporttypes:Html;JsonSummary"
if ($LASTEXITCODE -ne 0) {
    Write-Error "reportgenerator failed (exit $LASTEXITCODE). Is the global tool installed? 'dotnet tool install -g dotnet-reportgenerator-globaltool'"
    exit $LASTEXITCODE
}

# ---------------------------------------------------------------------------
# 5. Parse Cobertura -> normalized per-class summary.
# ---------------------------------------------------------------------------
Write-Host "Writing $summaryPath..." -ForegroundColor Cyan
[xml]$xml = Get-Content $cobertura.FullName -Raw

# Cobertura <sources> hold the base directories; class filenames are relative to one of them.
# Coverlet emits <sources>; MS-coverage omits it and writes absolute filenames instead, so
# probe for the node rather than dereferencing it (StrictMode throws on a missing property).
$sourceRoots = @()
$sourcesNode = $xml.coverage.SelectSingleNode('sources')
if ($sourcesNode -and $sourcesNode.source) {
    $sourceRoots = @($sourcesNode.source)
}

function Resolve-RepoRelative([string]$filename) {
    if ([string]::IsNullOrWhiteSpace($filename)) { return $filename }
    $full = $null
    if ([System.IO.Path]::IsPathRooted($filename)) {
        $full = $filename
    } else {
        foreach ($root in $sourceRoots) {
            $candidate = Join-Path $root $filename
            if (Test-Path $candidate) { $full = $candidate; break }
        }
        if (-not $full -and $sourceRoots.Count -gt 0) {
            $full = Join-Path $sourceRoots[0] $filename
        }
        if (-not $full) { $full = $filename }
    }
    try {
        $rel = [System.IO.Path]::GetRelativePath($repoRoot, $full)
    } catch {
        $rel = $full
    }
    return ($rel -replace '\\', '/')
}

# A single .NET class can span multiple <class> entries (partial classes / per-file
# splits). Aggregate by class name: sum coverable/covered lines and complexity.
$classes = @{}
foreach ($pkg in $xml.coverage.packages.package) {
    if (-not $pkg.classes) { continue }
    foreach ($cls in $pkg.classes.class) {
        $name = [string]$cls.name
        if (-not $classes.ContainsKey($name)) {
            $classes[$name] = [pscustomobject]@{
                name       = $name
                file       = Resolve-RepoRelative ([string]$cls.filename)
                fileLines  = 0      # coverable lines in the entry that owns `file`
                coverable  = 0
                covered    = 0
                complexity = 0.0
            }
        }
        $agg = $classes[$name]

        $entryCoverable = 0
        $entryCovered   = 0
        if ($cls.lines -and $cls.lines.line) {
            foreach ($line in $cls.lines.line) {
                $entryCoverable++
                if ([int]$line.hits -gt 0) { $entryCovered++ }
            }
        }
        $agg.coverable += $entryCoverable
        $agg.covered   += $entryCovered

        # Class-level complexity attribute is the sum of its methods'.
        if ($cls.complexity) { $agg.complexity += [double]$cls.complexity }

        # Keep the filename of the entry contributing the most coverable lines.
        if ($entryCoverable -gt $agg.fileLines) {
            $agg.fileLines = $entryCoverable
            $agg.file      = Resolve-RepoRelative ([string]$cls.filename)
        }
    }
}

$modules = foreach ($c in $classes.Values) {
    $rate = if ($c.coverable -gt 0) { $c.covered / $c.coverable } else { 1.0 }
    $linePct = [math]::Round($rate * 100, 2)
    # CRAP = complexity^2 * (1 - coverage)^3 + complexity, coverage as a 0..1 fraction.
    $crap = [math]::Round(([math]::Pow($c.complexity, 2) * [math]::Pow(1 - $rate, 3)) + $c.complexity, 2)
    [pscustomobject]@{
        name               = $c.name
        file               = $c.file
        lineCoverage       = $linePct
        linesCoverable     = $c.coverable
        cyclomaticComplexity = [int]$c.complexity
        crapScore          = $crap
    }
}

$summary = [ordered]@{
    schemaVersion = 1
    threshold     = $Threshold
    generatedAt   = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    modules       = @($modules | Sort-Object crapScore -Descending)
}

$summary | ConvertTo-Json -Depth 6 | Set-Content -Path $summaryPath -Encoding utf8

Write-Host ""
Write-Host "Coverage summary written to $summaryPath" -ForegroundColor Green
Write-Host "HTML report: $(Join-Path $reportDir 'index.html')" -ForegroundColor Green
