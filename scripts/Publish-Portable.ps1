[CmdletBinding()]
param([string]$OutputDirectory,[switch]$VerifyOnly,[switch]$LocalOnly,
      [ValidateSet('Forever','Retail')][string]$FieldProduct)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'BuildStorage.ps1')
. (Join-Path $PSScriptRoot 'Assert-PortableOutputClosed.ps1')
$paths=Get-BuildStoragePaths
if (!$OutputDirectory) { $OutputDirectory=$paths.Portable }
$OutputDirectory=[IO.Path]::GetFullPath($OutputDirectory)
if ((Test-PathWithin $OutputDirectory $paths.Root) -or $OutputDirectory -eq $paths.Root) { throw 'The persistent portable installation must be outside temporary build storage.' }
Assert-NoStorageLinks $OutputDirectory
$exe=Join-Path $OutputDirectory 'AzerothAICompanion.exe'
if (!$VerifyOnly) { Assert-PortableOutputClosed -Executable $exe }
$usePin=!$LocalOnly -and !$env:IntelligencePath -and !$env:IntelligenceSha256
if ($usePin) {
    # A developer who already staged the pinned native build can keep using this entry point.
    $candidateEngine=Join-Path $paths.Sdk 'publish/Intelligence/native/Intelligence.exe'
    $pin=(Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'Intelligence.sha256')).Trim()
    if (!(Test-Path -LiteralPath $candidateEngine -PathType Leaf) -or
        (Get-FileHash -LiteralPath $candidateEngine -Algorithm SHA256).Hash -ne $pin) {
        throw 'Build the official worker with Build-Intelligence.ps1 or use -LocalOnly for a source-only package.'
    }
}
if ($LocalOnly -and $env:IntelligencePath) { throw 'A local-only package cannot include an intelligence engine.' }
$null=Invoke-BuildStoragePolicy $paths.Root $paths.Workspace -ReserveBytes 4GB -AllowSdkCleanup
$publishLock=[IO.File]::Open((Join-Path $paths.Root '.publish.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
$stage=$null; $stageLease=$null
$previousFieldRevision = $env:AzerothFieldRevision
Push-Location $paths.Workspace
try {
    $env:AzerothFieldRevision = $null
    if ($FieldProduct) {
        $head = git ls-remote https://github.com/Zaleo80/AzerothAICompanion.git refs/heads/main
        if ($LASTEXITCODE -or $head -cnotmatch '^([0-9a-f]{40})\s+refs/heads/main$') {
            throw 'Cannot resolve the public field data revision.'
        }
        $env:AzerothFieldRevision = $Matches[1]
    } elseif (!$VerifyOnly -and !$LocalOnly) {
        if (!(Test-Path '.git') -or !(Get-Command git -ErrorAction SilentlyContinue)) {
            throw 'Publish from a Git checkout or specify -FieldProduct for an exported field build.'
        }
        $changes = git status --porcelain --untracked-files=all -- vendor
        if ($LASTEXITCODE -or $changes) {
            throw 'Commit the public vendor inputs before release or specify -FieldProduct for local testing.'
        }
    }
    if ($usePin) {
        $env:IntelligencePath=$candidateEngine
        $env:IntelligenceSha256=$pin
    }
    & (Join-Path $PSScriptRoot 'Build.ps1')
    $stage=Join-Path $paths.Staging ('publish-'+[Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $stage -Force | Out-Null
    @{schema=1;purpose='generated-smoke-only';workspace=$paths.Workspace} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $stage 'managed-stage.json')
    $stageLease=[IO.File]::Open((Join-Path $stage '.stage.lock'),[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    dotnet publish src/AzerothAICompanion.Bridge/AzerothAICompanion.Bridge.csproj -c Release -r win-x64 --self-contained true -o $stage
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
    $stagedExe=Join-Path $stage 'AzerothAICompanion.exe'
    $version=([xml](Get-Content -Raw 'src/AzerothAICompanion.Bridge/AzerothAICompanion.Bridge.csproj')).Project.PropertyGroup.Version | Where-Object {$_} | Select-Object -First 1
    $sourceBundle=Join-Path $stage "AzerothAICompanion-$version-source.zip"
    & (Join-Path $PSScriptRoot 'Create-SourceBundle.ps1') -OutputPath $sourceBundle
    & (Join-Path $PSScriptRoot 'Test-PublicationPrivacy.ps1') -Path $stagedExe,'LICENSE','THIRD-PARTY-NOTICES.md'
    $report=Join-Path $stage 'smoke.json'
    $info=[Diagnostics.ProcessStartInfo]::new($stagedExe)
    $info.UseShellExecute=$false; $info.CreateNoWindow=$true
    foreach ($argument in @('--smoke-test','--check-updater','--game-fixtures',(Join-Path $PSScriptRoot '../vendor'),'--report',$report)) { $info.ArgumentList.Add($argument) }
    $smoke=[Diagnostics.Process]::Start($info)
    try {
        if (!$smoke.WaitForExit(60000)) { $smoke.Kill($true); $smoke.WaitForExit(); throw 'Published runtime check timed out.' }
        if ($smoke.ExitCode -ne 0 -or !(Get-Content -Raw -LiteralPath $report | ConvertFrom-Json).success) { throw 'Published runtime check failed. The installed executable was not changed.' }
    } finally { $smoke.Dispose() }
    New-Item -ItemType Directory -Path $paths.Evidence -Force | Out-Null
    $result=Get-Content -Raw -LiteralPath $report | ConvertFrom-Json
    if ($result.nativeIntelligence -ne (!$LocalOnly)) { throw 'Unexpected intelligence engine in published package.' }
    Save-ReleaseSource $sourceBundle $paths.Evidence
    $hash=(Get-FileHash -LiteralPath $sourceBundle -Algorithm SHA256).Hash.ToLowerInvariant()
    Copy-Item -LiteralPath $report -Destination (Join-Path $paths.Evidence "smoke-$version-$hash.json") -Force
    if ($VerifyOnly) {
        Write-Output "Staged package smoke passed. Existing installation unchanged. Evidence: $($paths.Evidence)"
        return
    }
    Assert-PortableOutputClosed -Executable $exe
    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    Assert-PortableOutputClosed -Executable (Join-Path $OutputDirectory 'AIAssistant.exe')
    if ($FieldProduct) {
        & (Join-Path $PSScriptRoot 'Prepare-FieldReferences.ps1') -Product $FieldProduct -OutputDirectory $OutputDirectory -ComparePublic
    }
    Save-PreviousPortablePackage $OutputDirectory $paths.Workspace $paths.Evidence
    $candidate=Join-Path $OutputDirectory ('.AzerothAICompanion-'+[Guid]::NewGuid().ToString('N')+'.tmp')
    try {
        Copy-Item -LiteralPath $stagedExe -Destination $candidate
        Copy-Item -LiteralPath $sourceBundle -Destination $OutputDirectory -Force
        Copy-Item -LiteralPath LICENSE,THIRD-PARTY-NOTICES.md -Destination $OutputDirectory -Force
        Assert-PortableOutputClosed -Executable $exe
        [IO.File]::Move($candidate,$exe,$true)
    } finally { if (Test-Path -LiteralPath $candidate) { Remove-Item -LiteralPath $candidate -Force } }
    foreach ($old in @(Get-ChildItem -LiteralPath $OutputDirectory -File -Filter 'AzerothAICompanion-*-source.zip')) {
        if ($old.Name -ne [IO.Path]::GetFileName($sourceBundle)) { Remove-Item -LiteralPath $old.FullName -Force }
    }
    $hash=(Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $OutputDirectory 'AzerothAICompanion.exe.sha256'), "$hash  AzerothAICompanion.exe")
    Write-Output "Published and smoke-tested portable application: $exe"
} catch {
    New-Item -ItemType Directory -Path $paths.Evidence -Force | Out-Null
    $failure=Join-Path $paths.Evidence ('publish-failure-'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff')+'.txt')
    $_ | Out-String | Set-Content -LiteralPath $failure
    if ($stage -and (Test-Path -LiteralPath (Join-Path $stage 'smoke.json'))) { Copy-Item -LiteralPath (Join-Path $stage 'smoke.json') -Destination ($failure+'.smoke.json') }
    throw
} finally {
    $env:AzerothFieldRevision = $previousFieldRevision
    if ($usePin) {
        $env:IntelligencePath=$null
        $env:IntelligenceSha256=$null
    }
    Pop-Location
    if ($stageLease) { $stageLease.Dispose() }
    try {
        if ($stage -and (Test-Path -LiteralPath $stage)) { Remove-ManagedBuildTree $stage $paths.Root -SmokeStage }
        $null=Invoke-BuildStoragePolicy $paths.Root $paths.Workspace -AllowSdkCleanup
    } finally { $publishLock.Dispose() }
}
