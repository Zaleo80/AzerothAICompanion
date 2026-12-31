#requires -Version 7.0
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'BuildStorage.ps1')
$paths = Get-BuildStoragePaths
$null = Invoke-BuildStoragePolicy $paths.Root $paths.Workspace -ReserveBytes 2GB
$reportDirectory = Join-Path $paths.Evidence ('transport-approaches-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff'))
New-Item -ItemType Directory -Path $reportDirectory | Out-Null

$previous = $env:AAC_TEST_TRANSPORT_APPROACH_DIR
$env:AAC_TEST_TRANSPORT_APPROACH_DIR = $reportDirectory
Push-Location $paths.Workspace
try {
    dotnet test tests/AzerothAICompanion.Tests/AzerothAICompanion.Tests.csproj -c Release --filter FullyQualifiedName~TransportApproachAuditTests
    if ($LASTEXITCODE -ne 0) { throw 'Transport approach audit failed.' }
    foreach ($edition in 'Forever', 'Retail') {
        $report = Join-Path $reportDirectory "$edition-flight-approach-gaps.csv"
        if (!(Test-Path -LiteralPath $report -PathType Leaf)) { throw "Missing $edition approach report." }
        Write-Output $report
    }
} finally {
    Pop-Location
    $env:AAC_TEST_TRANSPORT_APPROACH_DIR = $previous
}
