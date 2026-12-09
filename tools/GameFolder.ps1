# Helpers the scripts in tools share. Dot-source this file, it does nothing on its own.

function Find-SteamGameFolder {
    $steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
    if (-not $steam) {
        return $null
    }

    $libraryFile = Join-Path $steam 'steamapps\libraryfolders.vdf'
    if (-not (Test-Path -LiteralPath $libraryFile)) {
        return $null
    }

    # Steam lists every library folder, the game sits in the one holding its app manifest
    foreach ($library in [regex]::Matches((Get-Content -LiteralPath $libraryFile -Raw), '"path"\s+"([^"]+)"')) {
        $libraryPath = $library.Groups[1].Value.Replace('\\', '\')
        $manifest = Join-Path $libraryPath 'steamapps\appmanifest_1237970.acf'
        if (Test-Path -LiteralPath $manifest) {
            $installDir = [regex]::Match((Get-Content -LiteralPath $manifest -Raw), '"installdir"\s+"([^"]+)"').Groups[1].Value
            return Join-Path $libraryPath "steamapps\common\$installDir"
        }
    }

    $null
}

function Get-GameFolder([string] $GameFolder) {
    if (-not $GameFolder) {
        $GameFolder = Find-SteamGameFolder
        if (-not $GameFolder) {
            Write-Host 'Titanfall 2 not found through Steam. Pass the game folder with -GameFolder.' -ForegroundColor Yellow
            return $null
        }
    }

    $northstar = Join-Path $GameFolder 'R2Northstar'
    if (-not (Test-Path -LiteralPath $northstar -PathType Container)) {
        Write-Host "No Northstar folder at $northstar. Pass the Titanfall 2 folder with -GameFolder." -ForegroundColor Yellow
        return $null
    }

    $GameFolder
}

function Test-GameRunning {
    [bool](Get-Process -Name NorthstarLauncher, Titanfall2 -ErrorAction SilentlyContinue)
}