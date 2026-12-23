[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if ($env:IntelligencePath -or $env:IntelligenceSha256) {
    if (!$env:IntelligencePath -or ![IO.Path]::IsPathFullyQualified($env:IntelligencePath) -or
        $env:IntelligenceSha256 -notmatch '^[A-Fa-f0-9]{64}$' -or
        (Get-FileHash -LiteralPath $env:IntelligencePath -Algorithm SHA256).Hash -ne $env:IntelligenceSha256) {
        throw 'Supply an absolute intelligence binary path and the matching SHA-256 from the trusted build.'
    }
    & (Join-Path $PSScriptRoot 'Test-PublicationPrivacy.ps1') -IntelligencePath $env:IntelligencePath
    Write-Output "Verified Intelligence.exe privacy and digest $env:IntelligenceSha256"
}
& (Join-Path $PSScriptRoot 'Prepare-LibDeflate.ps1')
& (Join-Path $PSScriptRoot 'Prepare-LocalNavigation.ps1')
$destination = Join-Path $root 'vendor/codex'
New-Item -ItemType Directory -Path $destination -Force | Out-Null
$version = 'rust-v0.172.0'
$components = @{
    'codex-app-server-x86_64-pc-windows-msvc.exe' = '46B576DAC430379B4BE40C5EF568120F3AC487B0D471BA9625E789FE5A49E39F'
    'codex-code-mode-host-x86_64-pc-windows-msvc.exe' = '183D5BB378B5D230D044265882E697FEC199D0EB6BFEBB585FB8C95718B78055'
}
foreach ($entry in $components.GetEnumerator()) {
    $binary = Join-Path $destination $entry.Key
    if (!(Test-Path -LiteralPath $binary) -or (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash -ne $entry.Value) {
        $archive = Join-Path $destination ($entry.Key + '.zip')
        Invoke-WebRequest -Uri ("https://github.com/openai/codex/releases/download/$version/" + $entry.Key + '.zip') -OutFile $archive
        Expand-Archive -LiteralPath $archive -DestinationPath $destination -Force
    }
    if ((Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash -ne $entry.Value) {
        throw ('Official helper checksum does not match its pinned release: ' + $entry.Key)
    }
}
foreach ($name in @('LICENSE','NOTICE')) {
    Invoke-WebRequest -Uri "https://raw.githubusercontent.com/openai/codex/$version/$name" -OutFile (Join-Path $destination "$name.txt")
}
Write-Output "Verified official Codex app-server and tool-runtime $version; no credentials were accessed."
& (Join-Path $PSScriptRoot 'Prepare-EmojiAssets.ps1')
& (Join-Path $PSScriptRoot 'Prepare-PublicReferenceBundle.ps1') -VerifyOnly
