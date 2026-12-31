#requires -Version 7.0
# Local field builds can include public inputs that have no matching GitHub revision yet.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('Forever','Retail')][string]$Product,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$ComparePublic
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'BuildStorage.ps1')
$vendor = Join-Path $PSScriptRoot '../vendor'
$cache = Join-Path $OutputDirectory "Data/References/$Product"
Assert-NoStorageLinks $cache
$index = [IO.Path]::GetTempFileName()
try {
    & (Join-Path $PSScriptRoot 'Index-GameFiles.ps1') -OutputFile $index
    $files = Get-Content -LiteralPath $index -Raw | ConvertFrom-Json
} finally { [IO.File]::Delete($index) }

$files = $files.Where({ ($_.Name -like 'Retail.*') -eq ($Product -eq 'Retail') })
if ($ComparePublic) {
    if ($env:AzerothFieldRevision -cnotmatch '^[0-9a-f]{40}$') { throw 'Missing field revision.' }
    $files = @(& (Join-Path $PSScriptRoot 'Compare-PublicGameFiles.ps1') -Files $files -Revision $env:AzerothFieldRevision)
    Write-Output "Staging $($files.Count) unpublished $Product inputs. Matching files remain first-use downloads."
}
[void][IO.Directory]::CreateDirectory($cache)
foreach ($file in $files) {
    $target = Join-Path $cache $file.Hash
    Assert-NoStorageLinks $target
    if (Test-Path -LiteralPath $target) {
        if ((Get-FileHash -LiteralPath $target).Hash -ne $file.Hash) {
            throw "Existing field reference failed verification: $($file.Name)"
        }
        continue
    }
    $part = "$target.$([Guid]::NewGuid()).part"
    try {
        $source = Join-Path $vendor $file.Source
        Assert-NoStorageLinks $source
        [IO.File]::Copy($source, $part)
        if ((Get-Item -LiteralPath $part).Length -ne $file.Length -or
            (Get-FileHash -LiteralPath $part).Hash -ne $file.Hash) {
            throw "Field reference changed during staging: $($file.Name)"
        }
        [IO.File]::Move($part, $target)
    } finally { [IO.File]::Delete($part) }
}
