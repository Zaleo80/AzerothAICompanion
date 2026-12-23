#requires -Version 7.0
# Exercise the public download script with synthetic bytes and no network or private engine.
$ErrorActionPreference = 'Stop'
$previousLocal = $env:LOCALAPPDATA
$fixture = [IO.Directory]::CreateTempSubdirectory('aac-download-').FullName
$checkout = Join-Path $fixture 'checkout'
$scripts = Join-Path $checkout 'scripts'
$bridge = Join-Path $checkout 'src/AzerothAICompanion.Bridge'
$calls = [Collections.Generic.List[string]]::new()
function Invoke-WebRequest($Uri, $OutFile, $TimeoutSec, $MaximumRetryCount) {
    $calls.Add($Uri)
    [IO.File]::WriteAllText($OutFile, $payload)
    if ($payload -eq 'interrupted') { throw 'Synthetic failure' }
}
function Assert-Rejection([string]$Expected) {
    try { & "$scripts/Get-Intelligence.ps1" }
    catch {
        if ($_.Exception.Message -notlike "$Expected*") { throw }
        return
    }
    throw "Expected rejection for $Expected"
}
try {
    $env:LOCALAPPDATA = Join-Path $fixture 'local'
    $null = [IO.Directory]::CreateDirectory($bridge)
    $null = [IO.Directory]::CreateDirectory($scripts)
    foreach ($file in 'Get-Intelligence.ps1','BuildStorage.ps1') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $scripts
    }
    Set-Content "$bridge/AzerothAICompanion.Bridge.csproj" '<Project><PropertyGroup><Version>1.2.3</Version></PropertyGroup></Project>'
    $pin = Join-Path $scripts 'Intelligence.sha256'
    Assert-Rejection '*Intelligence.sha256*'
    Set-Content $pin 'invalid'
    Assert-Rejection 'Invalid release version'
    if ($calls.Count) { throw 'Invalid pin reached network.' }
    [IO.File]::WriteAllText($pin, 'synthetic')
    $hash = (Get-FileHash $pin -Algorithm SHA256).Hash
    Set-Content $pin $hash
    $payload = 'interrupted'
    Assert-Rejection 'Could not download'
    $payload = 'wrong'
    Assert-Rejection 'Intelligence verification failed'
    if (Get-ChildItem $env:LOCALAPPDATA -Recurse -File) { throw 'Rejected download left files behind.' }
    $payload = 'synthetic'
    $worker = & "$scripts/Get-Intelligence.ps1"
    $cached = & "$scripts/Get-Intelligence.ps1"
    $target = Join-Path $env:LOCALAPPDATA "AzerothAICompanion/Contributor/v1.2.3/$hash/Intelligence.exe"
    if ($worker.IntelligencePath -ne $target -or $cached.IntelligencePath -ne $target -or
        $worker.IntelligenceSha256 -ne $hash -or $calls.Count -ne 3 -or
        $calls[2] -cne 'https://github.com/Zaleo80/AzerothAICompanion/releases/download/v1.2.3/AzerothAICompanion-Intelligence.exe') {
        throw 'Unexpected release, cache or download count.'
    }
    Set-Content $target 'changed'
    Assert-Rejection 'Intelligence verification failed'
    if ($calls.Count -ne 3) { throw 'Unexpected automatic retry.' }
    Write-Output 'Synthetic Intelligence download checks passed.'
} finally {
    $env:LOCALAPPDATA = $previousLocal
    if ([IO.Path]::GetDirectoryName($fixture) -eq [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetTempPath()) -and
        [IO.Path]::GetFileName($fixture) -like 'aac-download-*') {
        Remove-Item -LiteralPath $fixture -Recurse -Force
    }
}
