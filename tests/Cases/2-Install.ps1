$response = Send-Request 'install' 'Team036-DamageHistoryCallback'
Assert-Equal $response.status 'ok' 'install with dependency answers ok'
Assert-Equal (Get-PackageFolders 'Team036-DamageHistoryCallback').Count 1 'package folder exists'
Assert-Equal (Get-PackageFolders 'Team036-ClPlayerCallback').Count 1 'dependency folder exists'
Assert-Equal @($response.installed | Where-Object package -eq 'Team036-ClPlayerCallback').Count 1 'response lists the dependency'

$response = Send-Request 'install' 'Team036-DamageHistoryCallback'
Assert-Equal $response.status 'rejected' 'installing an installed package is rejected'

# Package names compare case-sensitively, so only the folder check sees the same folder in lower case
$damageHistoryFolder = (Get-PackageFolders 'Team036-DamageHistoryCallback')[0]
Rename-Item (Join-Path $packages $damageHistoryFolder) $damageHistoryFolder.ToLowerInvariant()
$response = Send-Request 'install' 'Team036-DamageHistoryCallback'
Assert-Equal $response.status 'rejected' 'folder that differs only in case is rejected'
Assert-Equal $response.message "$damageHistoryFolder already exists in packages." 'rejection names the existing folder'
Rename-Item (Join-Path $packages $damageHistoryFolder.ToLowerInvariant()) $damageHistoryFolder

$response = Send-Request 'install' 'northstar-Northstar'
Assert-Equal $response.status 'rejected' 'Northstar itself is rejected'

$response = Send-Request 'install' 'Kesomannen-GaleModManager'
Assert-Equal $response.message 'Kesomannen-GaleModManager is Northstar or a mod manager, not a mod.' 'mod manager is rejected'

$response = Send-Request 'install' 'Team036-BetterMatchmaking'
Assert-Equal $response.status 'ok' 'deprecated mod is installed'
Assert-Equal (Get-PackageFolders 'Team036-BetterMatchmaking').Count 1 'deprecated mod folder exists'

$response = Send-Request 'install' 'Tojioo-DoesNotExist'
Assert-Equal $response.status 'rejected' 'unknown package is rejected'