#requires -Version 5.1
<#
.SYNOPSIS
    Uninstall Bishop.Flow — reverses install.ps1's side effects.

.DESCRIPTION
    Removes everything install.ps1 creates for the resolved InstallDir:
      1. Stops the running instance.
      2. Removes the install folder (the published exe + native DLLs).
      3. Removes the app's Start with Windows entry (the per-user Run key) and any Startup-folder
         shortcut an older install made, so the app no longer starts on login.
      4. Removes the Start Menu shortcut.
      5. Prompts before deleting user/app data — settings, glossary, logs, and the
         downloaded speech models — under %APPDATA%\Bishop\Flow and
         %LOCALAPPDATA%\Bishop\Flow.

    InstallDir is resolved the same way as install.ps1, so uninstall targets whatever
    install produced. Pass -InstallDir to match a custom install location.

.PARAMETER InstallDir
    Folder the exe was published to. Defaults to %LOCALAPPDATA%\Programs\Bishop.Flow
    — the same default install.ps1 uses.

.PARAMETER Force
    Delete the app data without prompting. Without this, app data is only removed
    after an interactive confirmation.
#>
[CmdletBinding()]
param(
    [string]$InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\Bishop.Flow'),
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$ExeName = 'Bishop.Flow.exe'

function Write-Step($message) { Write-Host "==> $message" -ForegroundColor Cyan }
function Write-Ok($message)   { Write-Host "    $message" -ForegroundColor Green }

# Delete a path, retrying on the transient access-denied that follows process exit. When a native
# DLL is unloaded, its mapped image section lingers for a beat after the process signals exit, and
# antivirus often grabs a scan handle on the freshly-released file — both surface as "Access is
# denied" (not a sharing violation) and both clear within a second or two. Retry with a short
# backoff rather than failing the whole uninstall on a race that resolves itself.
function Remove-PathWithRetry {
    param([string]$Path, [int]$Attempts = 5, [int]$DelayMs = 500)
    for ($i = 1; $i -le $Attempts; $i++) {
        try {
            Remove-Item -Path $Path -Recurse -Force -ErrorAction Stop
            return
        }
        catch {
            if ($i -eq $Attempts) { throw }
            Start-Sleep -Milliseconds $DelayMs
        }
    }
}

# --- Stop running instance -----------------------------------------------------------------------
# A running copy holds an exclusive lock on the exe, so the install dir can't be removed until it
# exits. install.ps1 stops it for the same reason before republishing.
$processName = [IO.Path]::GetFileNameWithoutExtension($ExeName)
$running = Get-Process -Name $processName -ErrorAction SilentlyContinue
if ($running) {
    Write-Step 'Stopping the running Bishop.Flow instance'
    $running | Stop-Process -Force
    $running | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue

    # Wait-Process's timeout is swallowed above, so confirm exit rather than trust it — proceeding
    # while the process is still alive is what leaves the loaded DLLs undeletable.
    $deadline = (Get-Date).AddSeconds(10)
    while ((Get-Process -Name $processName -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
    }
    if (Get-Process -Name $processName -ErrorAction SilentlyContinue) {
        throw "Bishop.Flow is still running after 10s; aborting so the install folder is not partially deleted. Close it and re-run."
    }
    Write-Ok 'Stopped'
}

# --- Remove install folder -----------------------------------------------------------------------
if (Test-Path $InstallDir) {
    Write-Step "Removing install folder $InstallDir"
    Remove-PathWithRetry -Path $InstallDir
    Write-Ok 'Removed'
}
else {
    Write-Step "Install folder $InstallDir not present — nothing to remove"
}

# --- Remove autostart and shortcuts --------------------------------------------------------------
# The Run key value is AutoStart.ValueName; the Startup shortcut is from installs before the app
# managed its own autostart. Either would start the app again on next login.
Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'Bishop.Flow' -ErrorAction SilentlyContinue

$shortcuts = @(
    (Join-Path ([Environment]::GetFolderPath('Startup'))  'Bishop.Flow.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Programs')) 'Bishop.Flow.lnk')
)
foreach ($shortcut in $shortcuts) {
    if (Test-Path $shortcut) {
        Write-Step "Removing shortcut $shortcut"
        Remove-Item -Path $shortcut -Force
        Write-Ok 'Removed'
    }
}

# --- App data (settings / glossary / logs / model cache) -----------------------------------------
# Roaming holds user-authored settings + glossary; Local holds regenerable logs + the downloaded
# speech models (up to a few GB). Mirrors AppPaths.CreateDefault(). Deleting is
# opt-in — a reinstall reuses this data, so uninstall keeps it unless the user confirms (or -Force).
$dataRoots = @(
    (Join-Path $env:APPDATA      'Bishop\Flow'),
    (Join-Path $env:LOCALAPPDATA 'Bishop\Flow')
) | Where-Object { Test-Path $_ }

if ($dataRoots) {
    $remove = $Force
    if (-not $Force) {
        Write-Host ''
        Write-Host 'The following app data still exists (settings, glossary, logs, downloaded models):'
        $dataRoots | ForEach-Object { Write-Host "    $_" }
        $answer = Read-Host 'Delete it? [y/N]'
        $remove = $answer -match '^(y|yes)$'
    }

    if ($remove) {
        foreach ($root in $dataRoots) {
            Write-Step "Removing app data $root"
            Remove-PathWithRetry -Path $root
            Write-Ok 'Removed'
        }
    }
    else {
        Write-Step 'Leaving app data in place'
    }
}

Write-Host ''
Write-Ok 'Bishop.Flow uninstalled.'
