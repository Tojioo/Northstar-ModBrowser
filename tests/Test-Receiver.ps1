#Requires -Version 7
# Runs the receiver against a temporary game folder and checks its answers. Needs network access to Thunderstore.
# -Only takes case file names without extension, e.g. -Only 1-Status, 2-Install.
param([string[]] $Only = @())
$ErrorActionPreference = 'Stop'

# dotnet run builds each file into one shared folder, so a running receiver blocks the test's build
if (Get-Process -Name Receiver -ErrorAction SilentlyContinue) {
    Write-Host 'A receiver is running. Stop it with Ctrl+C before running the tests.' -ForegroundColor Yellow
    exit 1
}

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
$packages = Join-Path $game 'R2Northstar\packages'
$save = Join-Path $game 'R2Northstar\save_data\Tojioo.ModBrowser'
New-Item -ItemType Directory -Force $packages, $save | Out-Null
New-Item -ItemType File (Join-Path $game 'NorthstarLauncher.exe') | Out-Null

$script:failures = 0
$script:requestCount = 0

function Assert-Equal($Actual, $Expected, [string] $What) {
    if ($Actual -eq $Expected) {
        Write-Host "ok    $What"
    }
    else {
        Write-Host "FAIL  ${What}: expected [$Expected], got [$Actual]" -ForegroundColor Red
        $script:failures++
    }
}

function Send-Request([string] $Type, [string] $Package = '', [int] $TimeoutSeconds = 120) {
    $script:requestCount++
    $id = "test-$script:requestCount"
    $responseFile = Join-Path $save 'response.json'
    Remove-Item $responseFile -ErrorAction SilentlyContinue
    @{ id = $id; type = $Type; package = $Package } | ConvertTo-Json -Compress | Set-Content -NoNewline (Join-Path $save 'request.json')

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-Path $responseFile) {
            $response = Get-Content $responseFile -Raw | ConvertFrom-Json
            if ($response.id -eq $id) {
                return $response
            }
        }

        Start-Sleep -Milliseconds 250
    }

    throw "No response to '$Type $Package' within $TimeoutSeconds s"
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

$receiverStart = @{
    FilePath = 'dotnet'
    ArgumentList = @('run', "`"$repo\receiver\Receiver.cs`"", '--', "`"$game`"", '--permanent-delete')
    PassThru = $true
    WindowStyle = 'Hidden'
    RedirectStandardOutput = (Join-Path $game 'receiver.out.txt')
    RedirectStandardError = (Join-Path $game 'receiver.err.txt')
}
$receiver = Start-Process @receiverStart

try {
    # Cases run in name order and share the same profile, later cases rely on earlier ones
    foreach ($case in $cases) {
        Write-Host "--- $($case.BaseName)"
        . $case.FullName
    }
}
finally {
    $receiver.Kill($true)
    $receiver.WaitForExit()
    Remove-Item $game -Recurse -Force
}

Write-Host ($script:failures -eq 0 ? 'All checks passed.' : "$script:failures check(s) failed.")
exit [int]($script:failures -gt 0)