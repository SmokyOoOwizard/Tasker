#requires -Version 7.0
<#
.SYNOPSIS
Builds the Windows Velopack installer and delta update packages for Tasker Desktop.

.DESCRIPTION
Publishes Tasker.Desktop self-contained for win-x64 and runs `vpk [win] pack` with
packId TaskerDesktop, channel win-x64, version from VERSION. The output directory
contains the Setup exe, full (and, when a previous release is available, delta)
nupkg packages and releases.win-x64.json for a public GitHub Release.

Velopack builds deltas against the release feed already present in the output
directory. Pass -PreviousDir with the Velopack assets of an earlier release, or
let the script download them with the GitHub CLI from the latest published stable
GitHub Release that has a releases.win-x64.json asset. When no previous release
exists the script warns and produces a full package only. The optional
TASKER_VELOPACK_PREVIOUS_DIR environment variable is used when -PreviousDir is
not given.

The build is unsigned. No code signing certificate, password or key is needed.

.EXAMPLE
.\scripts\package-desktop-velopack.ps1

.EXAMPLE
.\scripts\package-desktop-velopack.ps1 -PreviousDir .\artifacts\desktop\velopack
.EXAMPLE
.\scripts\package-desktop-velopack.ps1 -ReleaseNotes .\release-notes.md -SkipPreviousDownload
#>
[CmdletBinding()]
param(
    [string]$OutputDir,
    [string]$PreviousDir = $env:TASKER_VELOPACK_PREVIOUS_DIR,
    [string]$ReleaseNotes,
    [switch]$SkipPublish,
    [switch]$SkipPreviousDownload
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'dotnet/src/Tasker.Desktop/Tasker.Desktop.csproj'
$icon = Join-Path $root 'dotnet/src/Tasker.Desktop/Assets/tasker.ico'
$versionFile = Join-Path $root 'VERSION'
$artifactsRoot = [System.IO.Path]::GetFullPath((Join-Path $root 'artifacts/desktop'))
$publishDir = Join-Path $artifactsRoot 'velopack-publish-win-x64'

$packId = 'TaskerDesktop'
$channel = 'win-x64'
$runtime = 'win-x64'
$mainExe = 'Tasker.Desktop.exe'
$packTitle = 'Tasker Desktop'
$packAuthors = 'Technotronika'
$velopackVersion = '1.2.158'
$repository = 'SmokyOoOwizard/Tasker'

$version = (Get-Content -LiteralPath $versionFile -Raw).Trim()
if ($version -notmatch '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$') {
    throw "VERSION must be a SemVer version, got '$version'"
}

if (-not $OutputDir) {
    $OutputDir = Join-Path $artifactsRoot 'velopack'
}
$releaseDir = [System.IO.Path]::GetFullPath($OutputDir)

function Assert-UnderArtifacts([string]$Path) {
    $full = [System.IO.Path]::GetFullPath($Path)
    $prefix = $artifactsRoot.TrimEnd([System.IO.Path]::DirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar
    if (-not $full.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to touch $full outside $artifactsRoot"
    }
    return $full
}

# vpk must be exactly the version of the Velopack package the app references.
$vpk = Get-Command vpk -ErrorAction SilentlyContinue
if ($null -eq $vpk) {
    throw "vpk was not found. Install Velopack CLI ${velopackVersion}: dotnet tool install --global vpk --version $velopackVersion"
}
$vpkHelp = (& vpk -h 2>&1 | Out-String)
if ($LASTEXITCODE -ne 0 -or $vpkHelp -notmatch "Velopack CLI $([regex]::Escape($velopackVersion))(\s|,)") {
    throw "Velopack CLI $velopackVersion is required (see 'vpk -h'). Update it with: dotnet tool update --global vpk --version $velopackVersion --allow-downgrade"
}

if (-not $ReleaseNotes) {
    $ReleaseNotes = $null
} elseif (-not (Test-Path -LiteralPath $ReleaseNotes)) {
    throw "Release notes file was not found: $ReleaseNotes"
} else {
    $ReleaseNotes = [System.IO.Path]::GetFullPath($ReleaseNotes)
}

if (-not (Test-Path -LiteralPath $icon)) {
    throw "Icon not found: $icon"
}

if (-not (Test-Path -LiteralPath $releaseDir)) {
    New-Item -ItemType Directory -Force -Path $releaseDir | Out-Null
}

# Start from a clean set of generated Velopack files. Unknown files in a custom
# output directory are left alone. This also removes a previous copy of the feed,
# so only the assets copied below can be a delta base.
$generated = Get-ChildItem -LiteralPath $releaseDir -File | Where-Object {
    $_.Name -like "$packId-*" -or $_.Name -like 'releases.win-x64*.json' -or $_.Name -like 'RELEASES*'
}
foreach ($item in $generated) {
    Remove-Item -LiteralPath $item.FullName -Force
}

function Test-PreviousReleaseAssets([string]$Path) {
    $feed = Join-Path $Path 'releases.win-x64.json'
    $packages = @(Get-ChildItem -LiteralPath $Path -File -Filter '*-win-x64-*.nupkg' -ErrorAction SilentlyContinue)
    return (Test-Path -LiteralPath $feed) -and ($packages.Count -gt 0)
}

function Copy-PreviousReleaseAssets([string]$Path) {
    if (-not (Test-PreviousReleaseAssets $Path)) {
        throw "Previous release assets not found in $Path (need releases.win-x64.json and *-win-x64-*.nupkg)"
    }

    $source = [System.IO.Path]::GetFullPath($Path).TrimEnd([System.IO.Path]::DirectorySeparatorChar)
    if ($source -eq $releaseDir.TrimEnd([System.IO.Path]::DirectorySeparatorChar)) {
        throw "PreviousDir must be a different directory from OutputDir: $Path"
    }

    $feed = Join-Path $Path 'releases.win-x64.json'
    Copy-Item -LiteralPath $feed -Destination (Join-Path $releaseDir 'releases.win-x64.json') -Force
    $packages = @(Get-ChildItem -LiteralPath $Path -File -Filter '*-win-x64-*.nupkg')
    foreach ($package in $packages) {
        Copy-Item -LiteralPath $package.FullName -Destination (Join-Path $releaseDir $package.Name) -Force
    }

    Write-Host "==> previous release assets copied from $Path ($($packages.Count) nupkg)"
}

function Import-PreviousReleaseFromGitHub {
    $gh = Get-Command gh -ErrorAction SilentlyContinue
    if ($null -eq $gh) {
        Write-Warning "GitHub CLI (gh) is not available; building without previous release assets (no delta packages)."
        return
    }

    $raw = & gh api "repos/$repository/releases?per_page=50" 2>$null | Out-String
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($raw)) {
        Write-Warning "Could not read GitHub Releases; building without previous release assets (no delta packages)."
        return
    }

    $releases = @($raw | ConvertFrom-Json)
    $candidate = $null
    foreach ($release in $releases) {
        if ($release.draft -or $release.prerelease) { continue }
        if ($release.tag_name -eq "v$version") { continue }
        $hasFeed = @($release.assets | Where-Object { $_.name -eq 'releases.win-x64.json' }).Count -gt 0
        if (-not $hasFeed) { continue }
        $candidate = $release
        break
    }

    if ($null -eq $candidate) {
        Write-Warning "No published stable GitHub Release with win-x64 Velopack assets was found; building without previous release assets (no delta packages)."
        return
    }

    Write-Host "==> previous release: $($candidate.tag_name) (delta base)"
    & gh release download $candidate.tag_name --repo $repository --pattern 'releases.win-x64.json' --pattern '*-win-x64-*.nupkg' --dir $releaseDir --clobber
    if ($LASTEXITCODE -ne 0) {
        Write-Warning "Could not download previous release assets; building without delta packages."
        return
    }

    if (-not (Test-PreviousReleaseAssets $releaseDir)) {
        Write-Warning "Downloaded previous release assets are incomplete; building without delta packages."
        return
    }

    Write-Host "==> previous release assets downloaded from $($candidate.tag_name)"
}

if ($PreviousDir) {
    Copy-PreviousReleaseAssets $PreviousDir
} elseif (-not $SkipPreviousDownload) {
    Import-PreviousReleaseFromGitHub
} else {
    Write-Host "==> previous release assets skipped; building a full package only"
}

if (-not $SkipPublish) {
    $publishDir = Assert-UnderArtifacts $publishDir
    if (Test-Path -LiteralPath $publishDir) {
        Remove-Item -LiteralPath $publishDir -Recurse -Force
    }

    Write-Host "==> dotnet publish $runtime (self-contained, Release)"
    & dotnet publish $project -c Release -r $runtime --self-contained true `
        -p:Version=$version -p:DebugType=None -p:DebugSymbols=false --nologo -o $publishDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }
}

if (-not (Test-Path -LiteralPath (Join-Path $publishDir $mainExe))) {
    throw "Publish output was not found: $publishDir (expected $mainExe; run without -SkipPublish)"
}

$packArgs = @(
    '[win]', 'pack',
    '--packId', $packId,
    '--packVersion', $version,
    '--packDir', $publishDir,
    '--outputDir', $releaseDir,
    '--channel', $channel,
    '--runtime', $runtime,
    '--mainExe', $mainExe,
    '--packTitle', $packTitle,
    '--packAuthors', $packAuthors,
    '--icon', $icon,
    '--shortcuts', 'StartMenuRoot'
)
if ($ReleaseNotes) {
    $packArgs += @('--releaseNotes', $ReleaseNotes)
}

Write-Host "==> vpk [win] pack $packId $version ($channel)"
& vpk @packArgs
if ($LASTEXITCODE -ne 0) {
    throw "vpk pack failed with exit code $LASTEXITCODE"
}

$feed = Join-Path $releaseDir 'releases.win-x64.json'
$fullPackages = @(Get-ChildItem -LiteralPath $releaseDir -File -Filter "$packId-*-$channel-full.nupkg")
$setups = @(Get-ChildItem -LiteralPath $releaseDir -File -Filter "$packId-$channel-*Setup.exe")
$portable = @(Get-ChildItem -LiteralPath $releaseDir -File -Filter "$packId-$channel-Portable.zip")
$deltas = @(Get-ChildItem -LiteralPath $releaseDir -File -Filter "$packId-*-$channel-delta.nupkg")

if (-not (Test-Path -LiteralPath $feed)) { throw "Velopack feed was not created: $feed" }
if ($fullPackages.Count -lt 1) { throw "No full nupkg was created in $releaseDir" }
if ($setups.Count -ne 1) { throw "Expected one Setup exe in $releaseDir, found $($setups.Count)" }

Write-Host ''
Write-Host "Velopack output: $releaseDir"
Write-Host "Version:          $version"
Write-Host "Setup:            $($setups[0].Name)"
Write-Host "Feed:             $feed"
foreach ($file in $fullPackages) { Write-Host "Full package:     $($file.Name)" }
foreach ($file in $deltas) { Write-Host "Delta package:    $($file.Name)" }
foreach ($file in $portable) { Write-Host "Portable:         $($file.Name)" }
if ($deltas.Count -eq 0) {
    Write-Host 'No delta package: the output directory had no previous release feed to build from.'
}
Write-Host 'Unsigned build: no code signing certificate was used.'
