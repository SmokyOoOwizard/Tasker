#requires -Version 5.1
<#
.SYNOPSIS
Installs Tasker Desktop for the current Windows user from a published folder.

.DESCRIPTION
Copies the self-contained publish output to %LOCALAPPDATA%\Programs\Tasker Desktop,
creates a Start menu shortcut (and optionally a desktop shortcut), and can enable
per-user autostart in HKCU\Software\Microsoft\Windows\CurrentVersion\Run.
No administrator rights are needed. Tasker data (settings.json, desktop.json and
workspaces) is never touched, including on uninstall.

.EXAMPLE
.\install-desktop.ps1
.EXAMPLE
.\install-desktop.ps1 -DesktopShortcut -Autostart
.EXAMPLE
.\install-desktop.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [string]$Source = $PSScriptRoot,
    [string]$InstallDirectory = (Join-Path $env:LOCALAPPDATA 'Programs\Tasker Desktop'),
    [switch]$DesktopShortcut,
    [switch]$Autostart,
    [switch]$NoShortcuts,
    [switch]$NoLaunch,
    [switch]$Uninstall
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$exeName = 'Tasker.Desktop.exe'
$installPath = [System.IO.Path]::GetFullPath($InstallDirectory)
$targetExe = Join-Path $installPath $exeName
$startMenuShortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Tasker Desktop.lnk'
$desktopShortcutPath = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Tasker Desktop.lnk'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function Write-Step([string]$Message) {
    Write-Host "==> $Message"
}

function New-Shortcut([string]$Path, [string]$Target) {
    $directory = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $directory)) {
        New-Item -ItemType Directory -Force -Path $directory | Out-Null
    }
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($Path)
    $shortcut.TargetPath = $Target
    $shortcut.WorkingDirectory = Split-Path -Parent $Target
    $shortcut.Description = 'Tasker desktop client'
    $shortcut.IconLocation = "$Target,0"
    $shortcut.Save()
}

function Remove-IfExists([string]$Path) {
    if (Test-Path -LiteralPath $Path) {
        Remove-Item -LiteralPath $Path -Force
    }
}

function Get-RunValue() {
    try {
        return Get-ItemPropertyValue -Path $runKey -Name 'Tasker' -ErrorAction Stop
    }
    catch {
        return $null
    }
}

if ($Uninstall) {
    if (-not $NoShortcuts) {
        Write-Step 'Removing shortcuts'
        Remove-IfExists $startMenuShortcut
        Remove-IfExists $desktopShortcutPath
    }

    Write-Step 'Removing the autostart entry'
    $runValue = Get-RunValue
    if ($null -ne $runValue -and (Test-Path -LiteralPath $runKey)) {
        if ([string]$runValue -match [regex]::Escape($exeName)) {
            Remove-ItemProperty -Path $runKey -Name 'Tasker' -ErrorAction SilentlyContinue
        }
    }

    if (Test-Path -LiteralPath $installPath) {
        if (-not (Test-Path -LiteralPath $targetExe)) {
            throw "Refusing to remove $installPath because $exeName was not found there."
        }
        $running = @(Get-Process -Name 'Tasker.Desktop' -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -eq $targetExe })
        if ($running.Count -gt 0) {
            throw "Tasker Desktop is running from $installPath. Close it and run the uninstall again."
        }
        Write-Step "Removing $installPath"
        Remove-Item -LiteralPath $installPath -Recurse -Force
    }
    else {
        Write-Host "Tasker Desktop is not installed at $installPath."
    }

    Write-Host 'Tasker Desktop removed. Tasker data (settings, workspaces) was not touched.'
    return
}

$sourceExe = Join-Path $Source $exeName
if (-not (Test-Path -LiteralPath $sourceExe)) {
    throw "Tasker.Desktop.exe was not found in $Source. Pass -Source with the published folder."
}

$running = @(Get-Process -Name 'Tasker.Desktop' -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    throw 'Close Tasker Desktop before installing or updating it.'
}

Write-Step "Installing to $installPath"
New-Item -ItemType Directory -Force -Path $installPath | Out-Null
Copy-Item -Path (Join-Path $Source '*') -Destination $installPath -Recurse -Force

if (-not (Test-Path -LiteralPath $targetExe)) {
    throw "The copy did not produce $targetExe."
}

if (-not $NoShortcuts) {
    Write-Step "Creating the Start menu shortcut: $startMenuShortcut"
    New-Shortcut $startMenuShortcut $targetExe
    if ($DesktopShortcut) {
        Write-Step "Creating the desktop shortcut: $desktopShortcutPath"
        New-Shortcut $desktopShortcutPath $targetExe
    }
}

if ($Autostart) {
    Write-Step 'Enabling autostart for the current user (HKCU Run)'
    if (-not (Test-Path -LiteralPath $runKey)) {
        New-Item -Path $runKey -Force | Out-Null
    }
    New-ItemProperty -Path $runKey -Name 'Tasker' -Value ('"' + $targetExe + '"') -PropertyType String -Force | Out-Null
}

Write-Host "Installed: $targetExe"
if (-not $NoLaunch) {
    Write-Step 'Starting Tasker Desktop'
    Start-Process -FilePath $targetExe -WorkingDirectory $installPath
}
