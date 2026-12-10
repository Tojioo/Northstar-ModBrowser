#Requires -Version 7
# Runs the receiver host against a temporary profile and checks its answers. Needs network access to Thunderstore.
# -Only takes case file names without extension, e.g. -Only 1-Status, 2-Install.
param([string[]] $Only = @())
$ErrorActionPreference = 'Stop'

# dotnet run builds each file into one shared folder, so a running host blocks the test's build
if (Get-Process -Name ReceiverHost -ErrorAction SilentlyContinue) {
    Write-Host 'A receiver host is running. Stop it with Ctrl+C before running the tests.' -ForegroundColor Yellow
    exit 1
}

# A comma list passed through pwsh -File arrives as one string
$Only = @($Only | ForEach-Object { $_ -split ',' } | ForEach-Object Trim | Where-Object { $_ })
$cases = @(Get-ChildItem (Join-Path $PSScriptRoot 'Cases') -Filter '*.ps1' | Sort-Object Name)
$unknown = @($Only | Where-Object { $_ -notin $cases.BaseName })
if ($unknown.Count -gt 0) {
    Write-Host "Unknown case: $($unknown -join ', ')" -ForegroundColor Yellow
    exit 1
}

if ($Only) {
    $cases = @($cases | Where-Object BaseName -in $Only)
}

$repo = Split-Path $PSScriptRoot -Parent
$game = Join-Path ([IO.Path]::GetTempPath()) ('modbrowser-test-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
$profile = Join-Path $game 'R2Northstar'
$packages = Join-Path $profile 'packages'
$save = Join-Path $profile 'save_data\Tojioo.ModBrowser'
New-Item -ItemType Directory -Force $packages | Out-Null

$script:failures = 0
$script:requestCount = 0
$script:receiver = $null

function Assert-Equal($Actual, $Expected, [string] $What) {
    if ($Actual -eq $Expected) {
        Write-Host "ok    $What"
    }
    else {
        Write-Host "FAIL  ${What}: expected [$Expected], got [$Actual]" -ForegroundColor Red
        $script:failures++
    }
}

function Write-Request([string] $Type, [string] $Package = '') {
    $script:requestCount++
    $id = "test-$script:requestCount"
    @{ id = $id; type = $Type; package = $Package } | ConvertTo-Json -Compress | Set-Content -NoNewline (Join-Path $save 'request.json')
    $id
}

function Wait-Response([string] $Id, [int] $TimeoutSeconds = 120) {
    $responseFile = Join-Path $save 'response.json'
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-Path $responseFile) {
            $response = Get-Content $responseFile -Raw | ConvertFrom-Json
            if ($response.id -eq $Id) {
                return $response
            }
        }

        Start-Sleep -Milliseconds 250
    }

    $null
}

function Send-Request([string] $Type, [string] $Package = '', [int] $TimeoutSeconds = 120) {
    Remove-Item (Join-Path $save 'response.json') -ErrorAction SilentlyContinue
    $response = Wait-Response (Write-Request $Type $Package) $TimeoutSeconds
    if (-not $response) {
        throw "No response to '$Type $Package' within $TimeoutSeconds s"
    }

    $response
}

function New-FakePackage([string] $FolderName) {
    $folder = Join-Path $packages $FolderName
    New-Item -ItemType Directory -Force (Join-Path $folder 'mods') | Out-Null
    Set-Content -NoNewline -Value '{}' (Join-Path $folder 'manifest.json')
}

function Get-PackageFolders([string] $Package) {
    # The leading comma keeps a single folder name an array instead of unrolling it to a string
    , @(Get-ChildItem $packages -Directory -Filter "$Package-*" | ForEach-Object Name)
}

$hostStart = @{
    FilePath = 'dotnet'
    # dotnet run would reuse its last build when only mod.json changed, and the version is compiled in from there
    ArgumentList = @('run', '--no-cache', "`"$repo\plugin\ReceiverHost.cs`"", '--', "`"$profile`"")
    PassThru = $true
    WindowStyle = 'Hidden'
}

function Wait-HostLine($Process, [string] $OutFile, [string] $Pattern, [int] $TimeoutSeconds = 120) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ($true) {
        # Checked before reading, so a line the host printed right before it exited still counts
        $exited = $Process.HasExited
        if ((Get-Content $OutFile -Raw -ErrorAction SilentlyContinue) -match $Pattern) {
            return
        }

        if ($exited -or (Get-Date) -gt $deadline) {
            $output = Get-Content $OutFile -Raw -ErrorAction SilentlyContinue
            $errors = Get-Content ([IO.Path]::ChangeExtension($OutFile, '.err')) -Raw -ErrorAction SilentlyContinue
            throw "No host line matching '$Pattern' ($($exited ? 'host exited' : "$TimeoutSeconds s passed")). Output: $output Errors: $errors"
        }

        Start-Sleep -Milliseconds 250
    }
}

function Start-ReceiverHost([string] $OutFile) {
    $process = Start-Process @hostStart -RedirectStandardOutput $OutFile -RedirectStandardError ([IO.Path]::ChangeExtension($OutFile, '.err'))
    try {
        Wait-HostLine $process $OutFile 'ModBrowser receiver \S+ ready, profile'
    }
    catch {
        if (-not $process.HasExited) {
            $process.Kill($true)
        }

        throw
    }

    $process
}

try {
    $script:receiver = Start-ReceiverHost (Join-Path $game 'host.out')

    # Created after the ready line, so the host always starts on a profile without a save folder
    New-Item -ItemType Directory -Force $save | Out-Null

    # Cases run in name order and share the same profile, later cases rely on earlier ones
    foreach ($case in $cases) {
        Write-Host "--- $($case.BaseName)"
        . $case.FullName
    }
}
finally {
    if ($script:receiver -and -not $script:receiver.HasExited) {
        $script:receiver.Kill($true)
        $script:receiver.WaitForExit()
    }

    # The killed host's own process can hold the lock file for a moment after dotnet run has exited
    for ($attempt = 1; $attempt -le 20 -and (Test-Path -LiteralPath $game); $attempt++) {
        try {
            Remove-Item -LiteralPath $game -Recurse -Force -ErrorAction Stop
        }
        catch {
            Start-Sleep -Milliseconds 500
        }
    }

    if (Test-Path -LiteralPath $game) {
        Write-Host "Could not remove $game, delete it by hand." -ForegroundColor Yellow
    }
}

Write-Host ($script:failures -eq 0 ? 'All checks passed.' : "$script:failures check(s) failed.")
exit [int]($script:failures -gt 0)