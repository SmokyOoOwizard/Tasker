#requires -Version 5.1
<#
.SYNOPSIS
Publishes Tasker Desktop (self-contained) and builds a redistributable archive.

.DESCRIPTION
win-x64: dotnet publish -> zip archive with install-desktop.ps1 next to the app.
linux-x64: dotnet publish -> tar.gz archive.
The publish output and archives are written under artifacts\desktop (not tracked by git).
Requires the .NET 10 SDK and network access for the first restore of a runtime pack.

.EXAMPLE
.\scripts\package-desktop.ps1
.EXAMPLE
.\scripts\package-desktop.ps1 -Runtime linux-x64
.EXAMPLE
.\scripts\package-desktop.ps1 -SkipPublish
#>
[CmdletBinding()]
param(
    [ValidateSet('win-x64', 'linux-x64')]
    [string]$Runtime = 'win-x64',
    [switch]$SkipPublish,
    [switch]$FrameworkDependent
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'dotnet\src\Tasker.Desktop\Tasker.Desktop.csproj'
$artifactsRoot = [System.IO.Path]::GetFullPath((Join-Path $root 'artifacts\desktop'))
$publishDir = Join-Path $artifactsRoot $Runtime
$packagesDir = Join-Path $artifactsRoot 'packages'
$version = (Get-Content -LiteralPath (Join-Path $root 'VERSION') -Raw).Trim()

function Assert-UnderArtifacts([string]$Path) {
    $full = [System.IO.Path]::GetFullPath($Path)
    $prefix = $artifactsRoot.TrimEnd('\') + '\'
    if (-not $full.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to touch $full outside $artifactsRoot"
    }
    return $full
}

if (-not $SkipPublish) {
    Write-Host "==> dotnet publish $Runtime (self-contained=$(-not $FrameworkDependent))"
    $selfContained = if ($FrameworkDependent) { 'false' } else { 'true' }
    & dotnet publish $project -c Release -r $Runtime --self-contained $selfContained `
        -p:DebugType=None -p:DebugSymbols=false --nologo -o $publishDir
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE"
    }
}

if (-not (Test-Path -LiteralPath $publishDir)) {
    throw "Publish output was not found: $publishDir (run without -SkipPublish)"
}

New-Item -ItemType Directory -Force -Path $packagesDir | Out-Null

if ($Runtime -eq 'win-x64') {
    $stage = Assert-UnderArtifacts (Join-Path $artifactsRoot 'package-win-x64')
    if (Test-Path -LiteralPath $stage) {
        Remove-Item -LiteralPath $stage -Recurse -Force
    }
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Copy-Item -Path (Join-Path $publishDir '*') -Destination $stage -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'install-desktop.ps1') -Destination $stage -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'install-desktop.ps1') -Destination (Join-Path $publishDir 'install-desktop.ps1') -Force

    $archive = Join-Path $packagesDir "Tasker-Desktop-$version-win-x64.zip"
    if (Test-Path -LiteralPath $archive) {
        Remove-Item -LiteralPath $archive -Force
    }
    Write-Host "==> Compress-Archive $archive"
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $archive -CompressionLevel Optimal
}
else {
    $archive = Join-Path $packagesDir "Tasker-Desktop-$version-linux-x64.tar.gz"
    if (Test-Path -LiteralPath $archive) {
        Remove-Item -LiteralPath $archive -Force
    }
    Write-Host "==> tar -czf $archive"
    & tar -czf $archive -C $publishDir .
    if ($LASTEXITCODE -ne 0) {
        throw "tar failed with exit code $LASTEXITCODE"
    }
}

$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
$hashFile = $archive + '.sha256'
Set-Content -LiteralPath $hashFile -Value ("$hash  " + (Split-Path -Leaf $archive)) -Encoding ASCII

Write-Host "Archive: $archive"
Write-Host "SHA256:  $hash"
Write-Host "Size:    $([math]::Round((Get-Item -LiteralPath $archive).Length / 1MB, 2)) MB"
