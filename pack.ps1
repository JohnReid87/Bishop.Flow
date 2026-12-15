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

    [string]$OutputDir = (Join-Path $PSScriptRoot 'releases')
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

dotnet tool restore | Out-Null

try {
    Write-Host "==> Publishing $PackTitle $Version" -ForegroundColor Cyan
    dotnet publish $Project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true `
        "-p:Version=$Version" -o $Publish --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed (exit $LASTEXITCODE)."
    }

    Write-Host "==> Packaging with Velopack into $OutputDir" -ForegroundColor Cyan
    # A tray app: a Start menu entry, no desktop icon. Autostart is the app's own setting.
    dotnet tool run vpk -- pack `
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
}

Write-Host "    Done: $(Join-Path $OutputDir "$PackId-win-Setup.exe")" -ForegroundColor Green
