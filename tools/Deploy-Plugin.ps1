#Requires -Version 7
# Publishes the plugin into artifacts\plugin and copies the DLL and PDB into the game's R2Northstar\plugins folder.
# Without -GameFolder it finds the Titanfall 2 folder through Steam.
param([string] $GameFolder = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'GameFolder.ps1')

# Windows won't overwrite a plugin DLL the game has loaded, and a new one only loads at the next start anyway
if (Test-GameRunning) {
    Write-Host 'The game is running. Quit it before deploying the plugin.' -ForegroundColor Yellow
    exit 1
}

$GameFolder = Get-GameFolder $GameFolder
if (-not $GameFolder) {
    exit 1
}

$plugins = Join-Path $GameFolder 'R2Northstar\plugins'
if (-not (Test-Path -LiteralPath $plugins -PathType Container)) {
    Write-Host "No Northstar plugins folder at $plugins. Pass the Titanfall 2 folder with -GameFolder." -ForegroundColor Yellow
    exit 1
}

$repo = Split-Path $PSScriptRoot -Parent
$output = Join-Path $repo 'artifacts\plugin'

# The Native AOT link step finds the Visual Studio linker through vswhere.exe
$installer = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
if ($installer -notin ($env:PATH -split ';')) {
    $env:PATH += ";$installer"
}

dotnet publish (Join-Path $repo 'plugin\ModBrowserPlugin.cs') -c Release -o $output
if ($LASTEXITCODE -ne 0) {
    Write-Host 'Publishing the plugin failed, nothing was copied.' -ForegroundColor Yellow
    exit 1
}

Copy-Item -LiteralPath (Join-Path $output 'ModBrowserPlugin.dll'), (Join-Path $output 'ModBrowserPlugin.pdb') -Destination $plugins
Write-Host "Copied ModBrowserPlugin.dll and ModBrowserPlugin.pdb to $plugins"