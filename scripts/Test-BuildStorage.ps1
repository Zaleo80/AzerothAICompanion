[CmdletBinding()]
param([switch]$VerifySdkEviction)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'BuildStorage.ps1')
. (Join-Path $PSScriptRoot 'Assert-PortableOutputClosed.ps1')
$fixture=[IO.Path]::GetFullPath((Join-Path ([IO.Path]::GetTempPath()) ('AzerothAICompanionStorageTests-'+[Guid]::NewGuid().ToString('N'))))
New-Item -ItemType Directory -Path $fixture -Force | Out-Null
$workspace=Join-Path $fixture 'source'; New-Item -ItemType Directory -Path $workspace | Out-Null
$root=Initialize-BuildStorage (Join-Path $fixture 'build') $workspace
$checks=0
function Check([bool]$Condition,[string]$Message) { if (!$Condition) { throw $Message }; $script:checks++ }
function Reject([scriptblock]$Action,[string]$Message) { $rejected=$false; try { & $Action | Out-Null } catch { $rejected=$true }; Check $rejected $Message }
function Write-FixtureFile([string]$Path,[int]$Bytes=16) {
    New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($Path)) -Force | Out-Null
    [IO.File]::WriteAllBytes($Path,[byte[]]::new($Bytes))
}
try {
    Reject { Initialize-BuildStorage $workspace $workspace } 'Source root accepted as disposable storage.'
    Reject { Initialize-BuildStorage (Join-Path $workspace 'generated') $workspace } 'Output inside source accepted.'
    $unmanaged=Join-Path $fixture 'unmanaged'; Write-FixtureFile (Join-Path $unmanaged 'keep.txt')
    Reject { Initialize-BuildStorage $unmanaged $workspace } 'Nonempty unmanaged directory adopted.'
    Reject { Initialize-BuildStorage $root (Join-Path $fixture 'another-source') } 'Foreign workspace accepted.'
    Reject { Remove-ManagedBuildTree $workspace $root } 'Deletion outside marked root accepted.'
    Reject { Remove-ManagedBuildTree (Join-Path $root 'sdk') $root } 'Whole SDK storage accepted as a disposable unit.'
    $bin=Join-Path $root 'sdk/bin'
    Write-FixtureFile (Join-Path $bin 'project/Data/character.db')
    Reject { Remove-ManagedBuildTree $bin $root } 'Character data was not protected.'
    Check (Test-Path -LiteralPath (Join-Path $bin 'project/Data/character.db')) 'Character data disappeared.'
    $obj=Join-Path $root 'sdk/obj'; $locked=Join-Path $obj 'held.dll'; Write-FixtureFile $locked
    $lease=[IO.File]::Open($locked,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try { Reject { Remove-ManagedBuildTree $obj $root } 'Leased output was removed.' } finally { $lease.Dispose() }
    Check (Test-Path -LiteralPath $locked) 'Locked file disappeared.'
    Remove-ManagedBuildTree $obj $root
    Check (!(Test-Path -LiteralPath $obj)) 'Closed disposable output remained.'
    $stage=Join-Path $root ('staging/publish-'+[Guid]::NewGuid().ToString('N'))
    Write-FixtureFile (Join-Path $stage 'payload.dll') 4096
    Reject { Remove-ManagedBuildTree $stage $root -SmokeStage } 'Unmarked stage was removed.'
    @{schema=1;purpose='generated-smoke-only';workspace=$workspace} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $stage 'managed-stage.json')
    $lease=[IO.File]::Open((Join-Path $stage '.stage.lock'),[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    try { Reject { Invoke-BuildStoragePolicy $root $workspace -LimitBytes 2048 3>$null } 'Over-budget active stage did not block the build.' } finally { $lease.Dispose() }
    Check (Test-Path -LiteralPath (Join-Path $stage 'payload.dll')) 'Active stage was removed.'
    $stagedExe=Join-Path $stage 'AzerothAICompanion.exe'
    Write-FixtureFile $stagedExe
    $lease=[IO.File]::OpenRead($stagedExe)
    try {
        Remove-ManagedBuildTree $stage $root -SmokeStage 3>$null
        Check (Test-Path -LiteralPath $stagedExe) 'Busy smoke executable disappeared.'
        Check (Test-Path -LiteralPath (Join-Path $stage 'managed-stage.json')) 'Busy stage lost its marker.'
    } finally { $lease.Dispose() }
    $null=Invoke-BuildStoragePolicy $root $workspace -LimitBytes 2048
    Check (!(Test-Path -LiteralPath $stage)) 'Inactive over-budget stage was not reclaimed.'
    $outside=Join-Path $fixture 'outside'; Write-FixtureFile (Join-Path $outside 'keep.txt')
    $linked=Join-Path $root 'sdk/obj/link'
    New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($linked)) -Force | Out-Null
    New-Item -ItemType Junction -Path $linked -Target $outside | Out-Null
    try {
        Reject { Remove-ManagedBuildTree (Join-Path $root 'sdk/obj') $root } 'Linked subtree accepted.'
        Check (Test-Path -LiteralPath (Join-Path $outside 'keep.txt')) 'Junction target was modified.'
    } finally { [IO.Directory]::Delete($linked) }
    $portable=Join-Path $fixture 'portable'; $evidence=Join-Path $fixture 'evidence'
    Write-FixtureFile (Join-Path $portable 'AzerothAICompanion.exe')
    Write-FixtureFile (Join-Path $portable 'AzerothAICompanion-1-source.zip')
    Write-FixtureFile (Join-Path $portable 'Data/character.db')
    Save-PreviousPortablePackage $portable $workspace $evidence
    Write-FixtureFile (Join-Path $portable 'previous/Data/keep.db')
    Save-PreviousPortablePackage $portable $workspace $evidence
    Check (Test-Path -LiteralPath (Join-Path $portable 'Data/character.db')) 'Current player data changed during retention.'
    Check (Test-Path -LiteralPath (Join-Path $portable 'previous/Data/keep.db')) 'Previous player data changed during retention.'
    Check (@(Get-ChildItem -LiteralPath $evidence -File).Count -eq 1) 'Identical source evidence was duplicated.'
    Check (Test-Path -LiteralPath (Join-Path $portable 'previous/AzerothAICompanion.exe')) 'Rollback executable missing.'
    $previousExe=Join-Path $portable 'previous/AzerothAICompanion.exe'
    $lease=[IO.File]::Open($previousExe,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read)
    try { Reject { Save-PreviousPortablePackage $portable $workspace $evidence } 'Leased rollback executable was replaced.' } finally { $lease.Dispose() }
    $legacyPortable=Join-Path $fixture 'legacy-portable'
    Write-FixtureFile (Join-Path $legacyPortable 'AIAssistant.exe')
    Write-FixtureFile (Join-Path $legacyPortable 'Data/AIAssistant.db')
    Save-PreviousPortablePackage $legacyPortable $workspace $evidence
    $legacyPrevious=Join-Path $legacyPortable 'previous/AIAssistant.exe'
    Check (Test-Path -LiteralPath $legacyPrevious) 'Legacy rollback executable missing.'
    $lease=[IO.File]::Open($legacyPrevious,'Open','Read','Read')
    try { Reject { Save-PreviousPortablePackage $legacyPortable $workspace $evidence } 'Leased legacy executable was replaced.' } finally { $lease.Dispose() }
    Check (Test-Path -LiteralPath (Join-Path $legacyPortable 'Data/AIAssistant.db')) 'Legacy player data changed.'
    # Exercise the actual publish failure/finally path with a fake compiler and isolated paths.
    $fakeRepo=Join-Path $fixture 'publish-source'; $fakeScripts=Join-Path $fakeRepo 'scripts'
    New-Item -ItemType Directory -Path $fakeScripts -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'BuildStorage.ps1'),(Join-Path $PSScriptRoot 'Assert-PortableOutputClosed.ps1') -Destination $fakeScripts
    $fakePaths=[pscustomobject]@{Workspace=$fakeRepo;Root=(Join-Path $fixture 'publish-build');Staging=(Join-Path $fixture 'publish-build/staging');Portable=$portable;Evidence=(Join-Path $fixture 'publish-evidence')}
    $encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($fakePaths | ConvertTo-Json -Compress)))
    $injection='$paths=([Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('''+$encoded+''')) | ConvertFrom-Json)'
    $publishText=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'Publish-Portable.ps1')).Replace('$paths=Get-BuildStoragePaths',$injection)
    [IO.File]::WriteAllText((Join-Path $fakeScripts 'Publish-Portable.ps1'),$publishText)
    [IO.File]::WriteAllText((Join-Path $fakeScripts 'Build.ps1'),'# Fake build: no SDK, network, credentials or application invocation.')
    function dotnet {
        Write-FixtureFile (Join-Path $args[-1] 'failed-publish.dll') 1024
        $global:LASTEXITCODE=42
    }
    try {
        Reject { & (Join-Path $fakeScripts 'Publish-Portable.ps1') -OutputDirectory $portable -LocalOnly:(!$env:IntelligencePath) } 'Failed compiler did not fail publication.'
    } finally { Remove-Item Function:\dotnet; $global:LASTEXITCODE=0 }
    Check (@(Get-ChildItem -LiteralPath $fakePaths.Staging -Directory -ErrorAction SilentlyContinue).Count -eq 0) 'Failed publication retained its stage.'
    Check (@(Get-ChildItem -LiteralPath $fakePaths.Evidence -File -Filter 'publish-failure-*.txt').Count -eq 1) 'Original publication failure was not retained.'
    Check (Test-Path -LiteralPath (Join-Path $portable 'Data/character.db')) 'Failed publication changed player data.'
    if ($VerifySdkEviction) {
        $evictionRoot=Initialize-BuildStorage (Join-Path $fixture 'eviction-build') $workspace
        Write-FixtureFile (Join-Path $evictionRoot 'sdk/bin/project/generated.dll') 4096
        Write-FixtureFile (Join-Path $evictionRoot 'sdk/obj/project/generated.cache') 4096
        $null=Invoke-BuildStoragePolicy $evictionRoot $workspace -LimitBytes 2048 -AllowSdkCleanup
        Check (!(Test-Path -LiteralPath (Join-Path $evictionRoot 'sdk/bin'))) 'Inactive binary cache was not evicted.'
        Check (!(Test-Path -LiteralPath (Join-Path $evictionRoot 'sdk/obj'))) 'Inactive intermediate cache was not evicted.'
    }
    Write-Output "Build storage regression checks passed: $checks"
} finally {
    # The fixture has a fixed checked prefix, contains no remaining junctions, and is never the workspace.
    if (!$fixture.StartsWith([IO.Path]::GetFullPath([IO.Path]::GetTempPath()),[StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetFileName($fixture) -notmatch '^AzerothAICompanionStorageTests-[a-f0-9]{32}$') { throw 'Unexpected fixture cleanup path.' }
    Assert-NoStorageLinks $fixture
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
