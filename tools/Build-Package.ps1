#Requires -Version 7
# Builds the plugin and packs artifacts\Tojioo-ModBrowser-<version>.zip in the Thunderstore layout: mods, plugins, manifest.json, LICENSE, README.md.
$ErrorActionPreference = 'Stop'

$repo = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $repo 'artifacts'
$version = (Get-Content (Join-Path $repo 'mods\Tojioo.ModBrowser\mod.json') -Raw | ConvertFrom-Json).Version

# The plugin reports its own version, and the UI blocks every action when it differs from the mod's
$pluginVersion = [regex]::Match((Get-Content (Join-Path $repo 'plugin\Core\Receiver.cs') -Raw), 'const string Version = "([^"]+)"').Groups[1].Value
if ($pluginVersion -ne $version) {
    Write-Host "mod.json says $version, plugin\Core\Receiver.cs says $pluginVersion. Make them equal first." -ForegroundColor Red
    exit 1
}

# The Native AOT link step finds the C++ tools through vswhere.exe
$installer = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer"
if (-not ($env:PATH -split ';' -contains $installer)) {
    $env:PATH += ";$installer"
}

dotnet publish (Join-Path $repo 'plugin\ModBrowserPlugin.cs') -c Release -o (Join-Path $artifacts 'plugin')
if ($LASTEXITCODE -ne 0) {
    Write-Host 'Publishing the plugin failed, no package was built.' -ForegroundColor Red
    exit 1
}

$stage = Join-Path $artifacts 'package'
if (Test-Path -LiteralPath $stage) {
    Remove-Item -LiteralPath $stage -Recurse -Force
}

New-Item -ItemType Directory (Join-Path $stage 'mods'), (Join-Path $stage 'plugins') | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'mods\Tojioo.ModBrowser') -Destination (Join-Path $stage 'mods') -Recurse
Copy-Item -LiteralPath (Join-Path $artifacts 'plugin\ModBrowserPlugin.dll') -Destination (Join-Path $stage 'plugins')
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE'), (Join-Path $repo 'README.md') -Destination $stage

$manifest = [ordered]@{
    name = 'ModBrowser'
    version_number = $version
    website_url = 'https://github.com/Tojioo/Northstar-ModBrowser'
    description = 'Browse, install, update and uninstall Thunderstore mods from inside the game.'
    dependencies = @()
}
Set-Content -LiteralPath (Join-Path $stage 'manifest.json') -Value ($manifest | ConvertTo-Json) -NoNewline

$zip = Join-Path $artifacts "Tojioo-ModBrowser-$version.zip"
if (Test-Path -LiteralPath $zip) {
    Remove-Item -LiteralPath $zip
}

# ZipFile writes forward slashes, which Thunderstore requires
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
Write-Host "Built $zip"