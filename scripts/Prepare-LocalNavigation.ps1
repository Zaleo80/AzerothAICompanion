[CmdletBinding()]
param([switch]$VerifyOnly)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$data=Join-Path $root 'vendor/local-navigation'
$pin='06c540a994c72d355e9caf27f7054fb67c7e37fa'
$sourceHash='AE2666CD939426D79E203F2CB95FBDBBA221B4F26A9D6A8889A8D02559A08B68'
$cache=Join-Path $root 'artifacts/spf-source-06c540a'
$archive=Join-Path $cache 'source.zip'
if(!$VerifyOnly) {
    New-Item -ItemType Directory -Path $cache -Force | Out-Null
    if(!(Test-Path -LiteralPath $archive)) {Invoke-WebRequest -Uri "https://codeload.github.com/cjber/shortest-path-forever/zip/$pin" -OutFile $archive}
    if((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sourceHash){throw 'Shortest Path Forever source checksum mismatch.'}
}
if(!(Test-Path -LiteralPath (Join-Path $data 'manifest.json'))) {
    if($VerifyOnly){throw 'Run scripts/Prepare-BundledAssets.ps1 to prepare local navigation.'}
    $cache=Join-Path $root 'artifacts/spf-source-06c540a'
    New-Item -ItemType Directory -Path $cache -Force | Out-Null
    $archive=Join-Path $cache 'source.zip'
    if(!(Test-Path -LiteralPath $archive)) {Invoke-WebRequest -Uri "https://codeload.github.com/cjber/shortest-path-forever/zip/$pin" -OutFile $archive}
    if((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $sourceHash){throw 'Shortest Path Forever source checksum mismatch.'}
    Expand-Archive -LiteralPath $archive -DestinationPath $cache -Force
    $source=Join-Path $cache "shortest-path-forever-$pin"
    python (Join-Path $PSScriptRoot 'Prepare-LocalNavigation.py') $source
    if($LASTEXITCODE -ne 0){throw 'Navigation conversion failed (Python is a development-only prerequisite).'}
    python (Join-Path $PSScriptRoot 'Prepare-LocalTravel.py') $source
    if($LASTEXITCODE -ne 0){throw 'Navigation coordinate/transport conversion failed.'}
}
$manifest=Get-Content -Raw -LiteralPath (Join-Path $data 'manifest.json') | ConvertFrom-Json
if($manifest.schema -ne 1 -or $manifest.clientKey -ne 'Forever/1.60.1/71139' -or $manifest.sourceCommit -ne $pin -or $manifest.sourceArchiveSha256 -ne $sourceHash.ToLowerInvariant()) {throw 'Local navigation provenance/build mismatch.'}
if((Get-FileHash -LiteralPath (Join-Path $root 'vendor/travel/fixed-transport-review.json') -Algorithm SHA256).Hash -ne $manifest.transportReviewSha256){throw 'Fixed transport applicability review mismatch; regenerate travel data.'}
foreach($name in @('world-navigation.zip','frames.json','travel.json','LICENSE','THIRD_PARTY.md')) {
    $expected=$manifest.files.$name
    if(!$expected -or (Get-FileHash -LiteralPath (Join-Path $data $name) -Algorithm SHA256).Hash -ne $expected){throw "Local navigation asset failed integrity check: $name"}
}
Write-Output 'Verified pinned GPL local navigation, map frames and transport endpoints for Forever build 71139.'
foreach($review in (Get-Content -Raw -LiteralPath (Join-Path $root 'vendor/travel/reviewed-map-points.json') | ConvertFrom-Json)) {
    foreach($entry in $review.verifiedFiles.PSObject.Properties) {
        if((Get-FileHash -LiteralPath (Join-Path $root $entry.Name) -Algorithm SHA256).Hash -ne $entry.Value){throw "Reviewed transport source changed: $($entry.Name)"}
    }
}
Write-Output 'Verified reviewed transport landmarks and map frames. Original terrain provenance is retained; ADR 0068 permits continued use across client updates.'
