#requires -Version 7.0
[CmdletBinding()]
param([switch]$ProtocolOnly)
$ErrorActionPreference = 'Stop'
if (!$IsWindows -or [Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture -ne 'X64') {
    throw 'Use an x64 PowerShell 7 session on Windows for the WinForms build and tests.'
}
if ($env:IntelligencePath -or $env:IntelligenceSha256) {
    throw 'Start a shell without IntelligencePath and IntelligenceSha256. Contributor checks use only public source.'
}

Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $required = (Get-Content -Raw global.json | ConvertFrom-Json).sdk.version
    $sdk = if (Get-Command dotnet -ErrorAction SilentlyContinue) { dotnet --version 2>$null }
    if (!$sdk -or $LASTEXITCODE -ne 0 -or $sdk -notmatch '^10\.0\.\d+$') {
        throw "Install the .NET 10 x64 SDK specified in global.json ($required) and check PATH with dotnet --list-sdks."
    }
    Write-Output "Using .NET SDK $sdk for source-only validation."
    if (!$ProtocolOnly) {
        $bundle = Get-Item -LiteralPath 'vendor/public-references/bundle.zip' -ErrorAction SilentlyContinue
        if (!$bundle -or $bundle.Length -lt 1024) {
            throw 'Missing public references or Git LFS pointer. Run git lfs pull in a clone or extract the release corresponding-source ZIP.'
        }
        & (Join-Path $PSScriptRoot 'Test-CurseForge.ps1')
        & (Join-Path $PSScriptRoot 'Test-WowApi.ps1')
        & (Join-Path $PSScriptRoot 'Build.ps1')
    }
    & (Join-Path $PSScriptRoot 'Test-IntelligenceProtocol.ps1')
} finally {
    Pop-Location
}
