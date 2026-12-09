$response = Send-Request 'status'
Assert-Equal $response.status 'ok' 'status answers ok'
Assert-Equal @($response.installed).Count 0 'empty profile lists no packages'
$modVersion = (Get-Content (Join-Path $repo 'mods\Tojioo.ModBrowser\mod.json') -Raw | ConvertFrom-Json).Version
Assert-Equal $response.version $modVersion 'status version matches mod.json'

New-FakePackage 'Tojioo-FakeMod-1.0.0'
$response = Send-Request 'status'
Assert-Equal @($response.installed).Count 1 'one package folder is listed'
Assert-Equal $response.installed[0].package 'Tojioo-FakeMod' 'listed package name'
Assert-Equal $response.installed[0].version '1.0.0' 'listed package version'
Remove-Item (Join-Path $packages 'Tojioo-FakeMod-1.0.0') -Recurse

$response = Send-Request 'reinstall'
Assert-Equal $response.status 'rejected' 'unknown request type is rejected'

# The receiver deletes the claimed file only after it wrote the response
$processing = Join-Path $save 'request.processing'
$deadline = (Get-Date).AddSeconds(2)
while ((Test-Path $processing) -and (Get-Date) -lt $deadline) {
    Start-Sleep -Milliseconds 100
}

Assert-Equal (Test-Path $processing) $false 'claimed request file is cleaned up'