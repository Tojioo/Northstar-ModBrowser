$response = Send-Request 'install' 'Team036-DamageHistoryCallback'
Assert-Equal $response.status 'ok' 'install with dependency answers ok'
Assert-Equal (Get-PackageFolders 'Team036-DamageHistoryCallback').Count 1 'package folder exists'
Assert-Equal (Get-PackageFolders 'Team036-ClPlayerCallback').Count 1 'dependency folder exists'
Assert-Equal @($response.installed | Where-Object package -eq 'Team036-ClPlayerCallback').Count 1 'response lists the dependency'

$response = Send-Request 'install' 'Team036-DamageHistoryCallback'
Assert-Equal $response.status 'rejected' 'installing an installed package is rejected'

$response = Send-Request 'install' 'northstar-Northstar'
Assert-Equal $response.status 'rejected' 'Northstar itself is rejected'

$response = Send-Request 'install' 'Tojioo-DoesNotExist'
Assert-Equal $response.status 'rejected' 'unknown package is rejected'