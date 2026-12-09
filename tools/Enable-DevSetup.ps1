#Requires -Version 7
# Switches the game to this working copy: deploys the plugin, parks installed ModBrowser packages and links the mod folder.
# Disable-DevSetup.ps1 undoes it. Without -GameFolder it finds the Titanfall 2 folder through Steam.
param([string] $GameFolder = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'GameFolder.ps1')

if (Test-GameRunning) {
    Write-Host 'The game is running. Quit it first.' -ForegroundColor Yellow
    exit 1
}

$GameFolder = Get-GameFolder $GameFolder
if (-not $GameFolder) {
    exit 1
}

$repo = Split-Path $PSScriptRoot -Parent
$northstar = Join-Path $GameFolder 'R2Northstar'
$modSource = Join-Path $repo 'mods\Tojioo.ModBrowser'
$link = Join-Path $northstar 'mods\Tojioo.ModBrowser'
$parked = Join-Path $northstar 'Tojioo.ModBrowser.dev-backup'

# A real folder at the link path may hold someone's own files, so it is never replaced
$existing = Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
if ($existing -and $existing.LinkType -ne 'Junction') {
    Write-Host "$link is a real folder, not a link. Move it away first. Nothing was changed." -ForegroundColor Yellow
    exit 1
}

$packages = @(Get-ChildItem -LiteralPath (Join-Path $northstar 'packages') -Directory -Filter 'Tojioo-ModBrowser-*' -ErrorAction SilentlyContinue)
foreach ($package in $packages) {
    if (Test-Path -LiteralPath (Join-Path $parked $package.Name)) {
        Write-Host "$($package.Name) is already parked in $parked. Remove one of the two copies first. Nothing was changed." -ForegroundColor Yellow
        exit 1
    }
}

& (Join-Path $PSScriptRoot 'Deploy-Plugin.ps1') -GameFolder $GameFolder
if ($LASTEXITCODE -ne 0) {
    exit 1
}

# Northstar disables a mod that is installed twice, and a second plugin copy would find the profile in use
foreach ($package in $packages) {
    New-Item -ItemType Directory -Force $parked | Out-Null
    Move-Item -LiteralPath $package.FullName -Destination $parked
    Write-Host "Parked $($package.Name) in $parked"
}

if ($existing) {
    # Deleting a junction without recursion removes only the link, never the folder it points to
    [IO.Directory]::Delete($link)
}

New-Item -ItemType Junction -Path $link -Target $modSource | Out-Null
Write-Host "Linked $link to $modSource"