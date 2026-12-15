<#
.SYNOPSIS
    Builds the Windows installer (Setup.exe) and update packages with Velopack.

.DESCRIPTION
    Publishes a self-contained, single-file win-x64 build stamped with -Version, then runs Velopack's
    vpk to package it into -OutputDir: <PackId>-win-Setup.exe for new installs, a full .nupkg plus a
    delta against the previous release (when that release is already in -OutputDir) for updates,
    and the releases index the app's update check reads.

    The release workflow (.github/workflows/release.yml) runs this on a version tag and uploads the
    result to GitHub Releases. Locally it's for trying the installer: run Setup.exe from -OutputDir.

    The GPU runtime is not packaged: the app downloads it on demand (Settings > GPU).

    The release notes are -Version's section of CHANGELOG.md (the lines under "## <Version>", up to
    the next "## "). vpk packs them, and the GitHub upload uses them as the release's description.

.PARAMETER RequireReleaseNotes
    Fail if CHANGELOG.md has no section for -Version. The release workflow sets it, so a release
    can't go out without notes; a local test pack doesn't need any.

.PARAMETER Version
    The version to stamp, semver (e.g. 1.2.0, or 1.2.0-beta.1).

.PARAMETER OutputDir
    Where the packages go. Defaults to .\releases (gitignored).

.EXAMPLE
    pwsh pack.ps1 -Version 0.1.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string]$Version,

    [string]$OutputDir = (Join-Path $PSScriptRoot 'releases'),

    [switch]$RequireReleaseNotes
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# The install identity: the install folder (%LOCALAPPDATA%\<PackId>), the Start menu and Apps &
# Features entries, and the update feed all hang off these. Never change PackId after a release has
# shipped: installed copies would stop updating. It isn't plain 'Wafl' because %LOCALAPPDATA%\Wafl is
# the app's data folder (models, clips), and uninstalling deletes the whole install folder.
$PackId    = 'Wafl.App'
$PackTitle = 'Wafl'
$Project   = Join-Path $PSScriptRoot 'src\Wafl\Wafl.csproj'
$Icon      = Join-Path $PSScriptRoot 'src\Wafl\Assets\icon-dictation.ico'
$Publish   = Join-Path ([System.IO.Path]::GetTempPath()) "wafl-pack-$([Guid]::NewGuid().ToString('N'))"
$Notes     = "$Publish-notes.md"

# -Version's section of the changelog: the lines after its "## <Version>" heading, up to the next one.
# A wrapped line (indented) is joined onto the one before, since GitHub shows a release's line breaks.
function Get-ReleaseNotes([string]$Changelog, [string]$Version) {
    $section = $null
    foreach ($line in Get-Content -Path $Changelog -Encoding utf8) {
        if ($line -match '^## ') {
            if ($null -ne $section) { break }
            if ($line -match "^## $([regex]::Escape($Version))(\s|$)") { $section = @() }
            continue
        }
        if ($null -eq $section) { continue }
        if ($line -match '^\s+\S' -and $section.Count -gt 0 -and $section[-1]) {
            $section[-1] += ' ' + $line.Trim()
        }
        else {
            $section += $line
        }
    }
    if ($null -eq $section) { return $null }
    $text = ($section -join "`n").Trim()
    if ($text) { return $text } else { return $null }
}

$releaseNotes = Get-ReleaseNotes (Join-Path $PSScriptRoot 'CHANGELOG.md') $Version
if (-not $releaseNotes -and $RequireReleaseNotes) {
    throw "CHANGELOG.md has no notes under '## $Version'. Rename its Unreleased heading to the version, commit, then tag again."
}

dotnet tool restore | Out-Null

try {
    Write-Host "==> Publishing $PackTitle $Version" -ForegroundColor Cyan
    dotnet publish $Project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true `
        "-p:Version=$Version" -o $Publish --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed (exit $LASTEXITCODE)."
    }

    Write-Host "==> Packaging with Velopack into $OutputDir" -ForegroundColor Cyan
    $notesArgs = @()
    if ($releaseNotes) {
        Set-Content -Path $Notes -Value $releaseNotes -Encoding utf8
        $notesArgs = @('--releaseNotes', $Notes)
    }
    else {
        Write-Host "    No '## $Version' section in CHANGELOG.md; packing without release notes" -ForegroundColor Yellow
    }

    # A tray app: a Start menu entry, no desktop icon. Autostart is the app's own setting.
    dotnet tool run vpk -- pack @notesArgs `
        --packId $PackId `
        --packVersion $Version `
        --packTitle $PackTitle `
        --packDir $Publish `
        --runtime win-x64 `
        --mainExe 'Wafl.exe' `
        --icon $Icon `
        --shortcuts StartMenuRoot `
        --outputDir $OutputDir
    if ($LASTEXITCODE -ne 0) {
        throw "vpk pack failed (exit $LASTEXITCODE)."
    }
}
finally {
    Remove-Item -Path $Publish -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item -Path $Notes -Force -ErrorAction SilentlyContinue
}

Write-Host "    Done: $(Join-Path $OutputDir "$PackId-win-Setup.exe")" -ForegroundColor Green
