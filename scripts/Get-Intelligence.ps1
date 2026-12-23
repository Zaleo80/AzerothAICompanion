#requires -Version 7.0
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'The optional Intelligence worker requires Windows x64.'
}
. (Join-Path $PSScriptRoot 'BuildStorage.ps1')
$root = Split-Path $PSScriptRoot -Parent
$project = Join-Path $root 'src/AzerothAICompanion.Bridge/AzerothAICompanion.Bridge.csproj'
$version = ([xml](Get-Content -Raw -LiteralPath $project)).Project.PropertyGroup.Version |
    Where-Object { $_ } | Select-Object -First 1
$digest = (Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'Intelligence.sha256')).Trim()
if ($version -notmatch '^[0-9]+\.[0-9]+\.[0-9]+$' -or $digest -notmatch '^[a-fA-F0-9]{64}$') {
    throw 'Invalid release version or Intelligence SHA-256 pin in this checkout.'
}
$tag = "v$version"
$uri = "https://github.com/Zaleo80/AzerothAICompanion/releases/download/$tag/AzerothAICompanion-Intelligence.exe"
$cache = Join-Path $env:LOCALAPPDATA "AzerothAICompanion/Contributor/$tag/$digest"
if (Test-PathWithin $cache $root) { throw 'The worker cache must be outside the checkout.' }
Assert-NoStorageLinks $cache
$null = [IO.Directory]::CreateDirectory($cache)
$target = Join-Path $cache 'Intelligence.exe'

function Assert-WorkerDigest([string]$Path) {
    Assert-NoStorageLinks $Path
    $item = Get-Item -LiteralPath $Path -Force
    if ($item.PSIsContainer -or $item.Length -gt 32MB -or
        (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -ne $digest) {
        throw "Intelligence verification failed for $tag. Check the trusted checkout and release pin."
    }
}

if (!(Test-Path -LiteralPath $target)) {
    $pending = Join-Path $cache ([guid]::NewGuid().ToString('N') + '.partial')
    try {
        try {
            Invoke-WebRequest -Uri $uri -OutFile $pending -TimeoutSec 120 -MaximumRetryCount 0
        } catch {
            throw "Could not download $uri. Check release availability and connectivity. Source-only checks remain available. $($_.Exception.Message)"
        }
        Assert-WorkerDigest $pending
        # Same directory, no overwrite, even if a concurrent download won the race.
        [IO.File]::Move($pending, $target)
    } finally {
        if (Test-Path -LiteralPath $pending) { Remove-Item -LiteralPath $pending -Force }
    }
}
Assert-WorkerDigest $target
[pscustomobject]@{ Release = $tag; IntelligencePath = $target; IntelligenceSha256 = $digest }
