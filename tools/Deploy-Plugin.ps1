#Requires -Version 7
# Publishes the plugin into artifacts\plugin and copies the DLL and PDB into the game's R2Northstar\plugins folder.
# Without -GameFolder it finds the Titanfall 2 folder through Steam.
param([string] $GameFolder = '')
$ErrorActionPreference = 'Stop'

function Find-SteamGameFolder {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if (-not $steam) {
        return $null
    }

    $libraryFile = Join-Path $steam 'steamapps\libraryfolders.vdf'
    if (-not (Test-Path $libraryFile)) {
        return $null
    }

    # Steam lists every library folder, the game sits in the one holding its app manifest
    foreach ($library in [regex]::Matches((Get-Content $libraryFile -Raw), '"path"\s+"([^"]+)"')) {
        $libraryPath = $library.Groups[1].Value.Replace('\\', '\')
        $manifest = Join-Path $libraryPath 'steamapps\appmanifest_1237970.acf'
        if (Test-Path $manifest) {
            $installDir = [regex]::Match((Get-Content $manifest -Raw), '"installdir"\s+"([^"]+)"').Groups[1].Value
            return Join-Path $libraryPath "steamapps\common\$installDir"
        }
    }

    $null
}

# Windows won't overwrite a plugin DLL the game has loaded, and a new one only loads at the next start anyway
if (Get-Process -Name NorthstarLauncher, Titanfall2 -ErrorAction SilentlyContinue) {
    Write-Host 'The game is running. Quit it before deploying the plugin.' -ForegroundColor Yellow
    exit 1
}

if (-not $GameFolder) {
    $GameFolder = Find-SteamGameFolder
    if (-not $GameFolder) {
        Write-Host 'Titanfall 2 not found through Steam. Pass the game folder with -GameFolder.' -ForegroundColor Yellow
        exit 1
    }
}

$plugins = Join-Path $GameFolder 'R2Northstar\plugins'
if (-not (Test-Path $plugins -PathType Container)) {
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

Copy-Item (Join-Path $output 'ModBrowserPlugin.dll'), (Join-Path $output 'ModBrowserPlugin.pdb') $plugins
Write-Host "Copied ModBrowserPlugin.dll and ModBrowserPlugin.pdb to $plugins"