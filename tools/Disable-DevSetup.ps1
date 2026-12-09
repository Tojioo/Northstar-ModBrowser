#Requires -Version 7
# Undoes Enable-DevSetup.ps1: removes the mod link and the deployed plugin, and moves the parked ModBrowser packages back.
# Without -GameFolder it finds the Titanfall 2 folder through Steam.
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

$northstar = Join-Path $GameFolder 'R2Northstar'
$link = Join-Path $northstar 'mods\Tojioo.ModBrowser'
$packages = Join-Path $northstar 'packages'
$parked = Join-Path $northstar 'Tojioo.ModBrowser.dev-backup'

$existing = Get-Item -LiteralPath $link -Force -ErrorAction SilentlyContinue
if ($existing -and $existing.LinkType -eq 'Junction') {
    # Deleting a junction without recursion removes only the link, never the folder it points to
    [IO.Directory]::Delete($link)
    Write-Host "Removed the link $link"
}
elseif ($existing) {
    Write-Host "$link is a real folder, not a link. Left as is." -ForegroundColor Yellow
}

# The deployed plugin is only a copy of artifacts\plugin
Add-Type -AssemblyName Microsoft.VisualBasic
foreach ($name in 'ModBrowserPlugin.dll', 'ModBrowserPlugin.pdb') {
    $file = Join-Path $northstar "plugins\$name"
    if (Test-Path -LiteralPath $file) {
        [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile($file, 'OnlyErrorDialogs', 'SendToRecycleBin')
        Write-Host "Moved $file to the Recycle Bin"
    }
}

foreach ($package in @(Get-ChildItem -LiteralPath $parked -Directory -ErrorAction SilentlyContinue)) {
    if (Test-Path -LiteralPath (Join-Path $packages $package.Name)) {
        Write-Host "$($package.Name) is in packages already, the parked copy stays in $parked." -ForegroundColor Yellow
        continue
    }

    New-Item -ItemType Directory -Force $packages | Out-Null
    Move-Item -LiteralPath $package.FullName -Destination $packages
    Write-Host "Moved $($package.Name) back to $packages"
}

if ((Test-Path -LiteralPath $parked) -and -not (Get-ChildItem -LiteralPath $parked -Force)) {
    Remove-Item -LiteralPath $parked
}