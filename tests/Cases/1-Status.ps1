# The first request waits for the receiver to compile, hence the default 120 s timeout
$response = Send-Request 'status'
Assert-Equal $response.status 'ok' 'status answers ok'
Assert-Equal @($response.installed).Count 0 'empty profile lists no packages'

New-FakePackage 'Tojioo-FakeMod-1.0.0'
$response = Send-Request 'status'
Assert-Equal @($response.installed).Count 1 'one package folder is listed'
Assert-Equal $response.installed[0].package 'Tojioo-FakeMod' 'listed package name'
Assert-Equal $response.installed[0].version '1.0.0' 'listed package version'
Remove-Item (Join-Path $packages 'Tojioo-FakeMod-1.0.0') -Recurse

$response = Send-Request 'reinstall'
Assert-Equal $response.status 'rejected' 'unknown request type is rejected'
Assert-Equal (Test-Path (Join-Path $save 'request.processing')) $false 'claimed request file is cleaned up'