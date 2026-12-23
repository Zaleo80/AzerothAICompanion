[CmdletBinding()]
param([switch]$SkipTests)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'BuildStorage.ps1')
$paths=Get-BuildStoragePaths
$testLog=if ($env:IntelligencePath) { 'official.trx' } else { 'latest.trx' }
$null=Invoke-BuildStoragePolicy $paths.Root $paths.Workspace -ReserveBytes 4GB -AllowSdkCleanup
Push-Location $paths.Workspace
try {
    & (Join-Path $PSScriptRoot 'Prepare-BundledAssets.ps1')
    & (Join-Path $PSScriptRoot 'Test-BuildStorage.ps1')
    dotnet build AzerothAICompanion.sln -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    if (!$SkipTests) {
        dotnet test AzerothAICompanion.sln -c Release --no-build --logger "trx;LogFileName=$testLog"
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
} catch {
    New-Item -ItemType Directory -Path $paths.Evidence -Force | Out-Null
    $_ | Out-String | Set-Content -LiteralPath (Join-Path $paths.Evidence ('build-failure-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff')+'.txt'))
    throw
} finally {
    Pop-Location
    $result=Join-Path $paths.Root "results/$testLog"
    if (Test-Path -LiteralPath $result) {
        New-Item -ItemType Directory -Path $paths.Evidence -Force | Out-Null
        $hash=(Get-FileHash -LiteralPath $result -Algorithm SHA256).Hash.ToLowerInvariant()
        $saved=Join-Path $paths.Evidence "tests-$hash.trx"
        if (!(Test-Path -LiteralPath $saved)) { Copy-Item -LiteralPath $result -Destination $saved }
    }
    $null=Invoke-BuildStoragePolicy $paths.Root $paths.Workspace -AllowSdkCleanup
}
