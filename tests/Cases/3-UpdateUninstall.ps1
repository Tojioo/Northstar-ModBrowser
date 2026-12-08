# Replaces the real install from 2-Install with a fake old version, so update has something to replace
foreach ($folder in Get-PackageFolders 'Team036-DamageHistoryCallback') {
    Remove-Item (Join-Path $packages $folder) -Recurse
}
New-FakePackage 'Team036-DamageHistoryCallback-0.0.1'

$response = Send-Request 'update' 'Team036-DamageHistoryCallback'
Assert-Equal $response.status 'ok' 'update answers ok'
$folders = Get-PackageFolders 'Team036-DamageHistoryCallback'
Assert-Equal $folders.Count 1 'only one version remains after update'
Assert-Equal ($folders[0] -ne 'Team036-DamageHistoryCallback-0.0.1') $true 'old version folder is gone'

$response = Send-Request 'update' 'Team036-DamageHistoryCallback'
Assert-Equal $response.status 'rejected' 'updating an up-to-date package is rejected'

$response = Send-Request 'uninstall' 'Team036-DamageHistoryCallback' -TimeoutSeconds 10
Assert-Equal $response.status 'ok' 'uninstall answers ok'
Assert-Equal (Get-PackageFolders 'Team036-DamageHistoryCallback').Count 0 'package folder is gone'
Assert-Equal (Get-PackageFolders 'Team036-ClPlayerCallback').Count 1 'dependency stays after uninstall'

$response = Send-Request 'uninstall' 'Team036-DamageHistoryCallback' -TimeoutSeconds 10
Assert-Equal $response.status 'rejected' 'uninstalling a missing package is rejected'