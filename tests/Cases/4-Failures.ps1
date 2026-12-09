# Needs the folder name 2-Install recorded and the dependency 3-UpdateUninstall left installed
if (-not $damageHistoryFolder) {
    throw '4-Failures needs 2-Install and 3-UpdateUninstall in the same run.'
}

$responseFile = Join-Path $save 'response.json'
$processing = Join-Path $save 'request.processing'
$staging = Join-Path $profile 'Tojioo.ModBrowser.staging'
$trash = Join-Path $profile 'Tojioo.ModBrowser.trash'
$pendingFile = Join-Path $profile 'Tojioo.ModBrowser.pending'

# The game's file read holds response.json without delete sharing, as this handle does
$before = Send-Request 'status'
$held = [IO.File]::Open($responseFile, 'Open', 'Read', 'Read')
try {
    $id = Write-Request 'status'
    Start-Sleep -Seconds 3
    $heldId = (Get-Content $responseFile -Raw | ConvertFrom-Json).id
}
finally {
    $held.Dispose()
}

Assert-Equal $heldId $before.id 'answer waits while the response file is held'
Assert-Equal (Wait-Response $id 5).id $id 'held answer arrives after the release'
$deadline = (Get-Date).AddSeconds(2)
while ((Test-Path $processing) -and (Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 100
}

Assert-Equal (Test-Path $processing) $false 'claimed request file is cleaned up after the held answer'

# --no-build, because a build would try to overwrite the running host's files
$before = Send-Request 'status'
$secondOut = Join-Path $game 'second.out'
$secondStart = $hostStart.Clone()
$secondStart.ArgumentList = @('run', '--no-build', "`"$repo\plugin\ReceiverHost.cs`"", '--', "`"$profile`"")
$second = Start-Process @secondStart -RedirectStandardOutput $secondOut -RedirectStandardError ([IO.Path]::ChangeExtension($secondOut, '.err'))
Wait-HostLine $second $secondOut 'profile already in use' 60
$second.WaitForExit()
Assert-Equal $second.ExitCode 1 'second host on the same profile exits with code 1'
Assert-Equal ((Get-Content $responseFile -Raw | ConvertFrom-Json).id) $before.id 'second host leaves the response file alone'
$response = Send-Request 'status'
Assert-Equal $response.status 'ok' 'first host keeps answering'
Assert-Equal ((Get-Content $secondOut -Raw) -match 'test-\d+') $false 'second host handles no request'

# A file with the target folder's name lets download and extraction succeed and makes the move fail
$blocker = Join-Path $packages $damageHistoryFolder
New-Item -ItemType File $blocker | Out-Null
$response = Send-Request 'install' 'Team036-DamageHistoryCallback'
Assert-Equal $response.status 'failed' 'install blocked by a file answers failed'
# Only the move names the packages path, a download or extraction error would not
Assert-Equal $response.message.Contains($blocker) $true 'failure comes from the move into packages'
Assert-Equal (Get-PackageFolders 'Team036-DamageHistoryCallback').Count 0 'failed install leaves no package folder'
Assert-Equal @(Get-ChildItem $staging -Force -ErrorAction SilentlyContinue).Count 0 'failed install leaves staging empty'
Remove-Item $blocker

New-FakePackage 'Tojioo-HeldMod-1.0.0'
$held = [IO.File]::Open((Join-Path $packages 'Tojioo-HeldMod-1.0.0\manifest.json'), 'Open', 'Read', 'None')
try {
    $response = Send-Request 'uninstall' 'Tojioo-HeldMod' -TimeoutSeconds 10
}
finally {
    $held.Dispose()
}

Assert-Equal $response.status 'ok' 'uninstall of a held folder answers ok'
Assert-Equal ($response.message -match 'Tojioo-HeldMod-1\.0\.0 is removed at the next game start\.') $true 'answer says removed at the next game start'
Assert-Equal (@(Get-Content $pendingFile -ErrorAction SilentlyContinue) -contains 'Tojioo-HeldMod-1.0.0') $true 'held folder is on the pending list'
Assert-Equal @($response.installed | Where-Object package -eq 'Tojioo-HeldMod').Count 0 'held folder is missing from installed'
Assert-Equal (Test-Path (Join-Path $packages 'Tojioo-HeldMod-1.0.0')) $true 'held folder stays until the restart'

if (-not ('ModBrowserTest.Native' -as [type])) {
    Add-Type -Namespace ModBrowserTest -Name Native -MemberDefinition @'
[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
public static extern IntPtr LoadLibraryExW(string path, IntPtr file, uint flags);
[DllImport("kernel32.dll", SetLastError = true)]
public static extern bool FreeLibrary(IntPtr module);
'@
}

New-FakePackage 'Tojioo-PluginMod-1.0.0'
$plugins = Join-Path $packages 'Tojioo-PluginMod-1.0.0\plugins'
New-Item -ItemType Directory $plugins | Out-Null
Copy-Item (Join-Path ([Environment]::SystemDirectory) 'version.dll') (Join-Path $plugins 'Fake.dll')

# 0x20 (LOAD_LIBRARY_AS_IMAGE_RESOURCE) maps the DLL like a loaded plugin without running it, so Windows refuses a delete but allows a rename
$module = [ModBrowserTest.Native]::LoadLibraryExW((Join-Path $plugins 'Fake.dll'), [IntPtr]::Zero, 0x20)
try {
    $response = Send-Request 'uninstall' 'Tojioo-PluginMod' -TimeoutSeconds 10
}
finally {
    [void] [ModBrowserTest.Native]::FreeLibrary($module)
}

Assert-Equal $response.message 'Removed Tojioo-PluginMod-1.0.0. Reload mods to apply.' 'folder with a loaded DLL is removed'
Assert-Equal (Test-Path (Join-Path $packages 'Tojioo-PluginMod-1.0.0')) $false 'folder with a loaded DLL is gone'
Assert-Equal @(Get-ChildItem $trash -Filter '*.dll.old' -ErrorAction SilentlyContinue).Count 1 'loaded DLL is in the trash'

$script:receiver.Kill($true)
$script:receiver.WaitForExit()
$heldFolder = Join-Path $packages 'Tojioo-HeldMod-1.0.0'
$held = [IO.File]::Open((Join-Path $heldFolder 'manifest.json'), 'Open', 'Read', 'None')
try {
    $script:receiver = Start-ReceiverHost (Join-Path $game 'restart-held.out')
    Assert-Equal (Test-Path $heldFolder) $true 'folder still held at start stays'
    Assert-Equal (@(Get-Content $pendingFile -ErrorAction SilentlyContinue) -contains 'Tojioo-HeldMod-1.0.0') $false 'unremovable folder leaves the pending list'
    $response = Send-Request 'status'
    Assert-Equal @($response.installed | Where-Object package -eq 'Tojioo-HeldMod').Count 1 'unremovable folder is installed again'
    Assert-Equal ((Get-Content (Join-Path $game 'restart-held.out') -Raw) -match 'Could not remove Tojioo-HeldMod-1\.0\.0 at start, it stays installed: ') $true 'start warns about the unremovable folder'

    # Uninstalling again while the file is held puts the folder back on the pending list for the restart check below
    $response = Send-Request 'uninstall' 'Tojioo-HeldMod' -TimeoutSeconds 10
    Assert-Equal (@(Get-Content $pendingFile -ErrorAction SilentlyContinue) -contains 'Tojioo-HeldMod-1.0.0') $true 'held folder is pending again'
}
finally {
    $held.Dispose()
}

$script:receiver.Kill($true)
$script:receiver.WaitForExit()
$script:receiver = Start-ReceiverHost (Join-Path $game 'restart.out')
Assert-Equal (Test-Path (Join-Path $packages 'Tojioo-HeldMod-1.0.0')) $false 'pending folder is gone after the restart'
Assert-Equal @(Get-Content $pendingFile -ErrorAction SilentlyContinue).Count 0 'pending list is empty after the restart'
Assert-Equal (Test-Path $trash) $false 'trash is gone after the restart'
$response = Send-Request 'status'
Assert-Equal $response.status 'ok' 'restarted host answers'