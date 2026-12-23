[CmdletBinding()]
param([Parameter(Mandatory)][string]$EngineRepository,
    [ValidateSet('Build','Verify','Publish')][string]$Action='Build',
    [string]$OutputDirectory)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'BuildStorage.ps1')
$paths=Get-BuildStoragePaths
$private=(Resolve-Path -LiteralPath $EngineRepository).Path
Assert-NoStorageLinks $private
if ((Test-PathWithin $private $paths.Workspace) -or $private -eq $paths.Workspace) {
    throw 'Keep the private engine repository outside the public source tree.'
}
$previousPath=$env:IntelligencePath
$previousHash=$env:IntelligenceSha256
$null=Invoke-BuildStoragePolicy $paths.Root $paths.Workspace -ReserveBytes 5GB -AllowSdkCleanup
$lease=[IO.File]::Open((Join-Path $paths.Root '.engine.lock'),'OpenOrCreate','ReadWrite','None')
try {
    $binary=Join-Path $paths.Sdk 'publish/Intelligence/native/Intelligence.exe'
    Assert-NoStorageLinks $binary
    if (Get-Process -Name Intelligence -ErrorAction SilentlyContinue | Where-Object Path -EQ $binary) {
        throw 'The staged engine is in use.'
    }
    & pwsh -NoProfile -File (Join-Path $private 'Publish.ps1') -ArtifactsPath $paths.Sdk
    if ($LASTEXITCODE) { throw 'Native engine build failed.' }
    $env:IntelligencePath=$binary
    $env:IntelligenceSha256=(Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash
    & (Join-Path $PSScriptRoot 'Test-PublicationPrivacy.ps1') -IntelligencePath $binary
    & (Join-Path $PSScriptRoot 'Test-IntelligenceProtocol.ps1') -Executable $binary -ExpectedSha256 $env:IntelligenceSha256
    New-Item -ItemType Directory -Force -Path $paths.Evidence | Out-Null
    @{protocol=1;sha256=$env:IntelligenceSha256;runtime='win-x64';sdk=(dotnet --version)} |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $paths.Evidence "engine-$env:IntelligenceSha256.json")
    if ($Action -eq 'Build') { & (Join-Path $PSScriptRoot 'Build.ps1') }
    else { & (Join-Path $PSScriptRoot 'Publish-Portable.ps1') -OutputDirectory $OutputDirectory -VerifyOnly:($Action -eq 'Verify') }
} finally {
    $env:IntelligencePath=$previousPath
    $env:IntelligenceSha256=$previousHash
    $lease.Dispose()
    $null=Invoke-BuildStoragePolicy $paths.Root $paths.Workspace
}
