[CmdletBinding()]
param([switch]$VerifyOnly,[string]$ClientKey,[string]$SourceDirectory,[switch]$RetainBundled)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$bundleRoot=Join-Path $root 'vendor/public-references'
if (!$VerifyOnly) {
    if (!$ClientKey) { throw 'Supply -ClientKey for explicit release preparation.' }
    $referenceArguments=@('--client',$ClientKey,'--output',$bundleRoot)
    if ($RetainBundled) { $referenceArguments+='--retain-bundled' }
    if ($SourceDirectory) { $referenceArguments+=@('--source',$SourceDirectory) }
    dotnet run --project (Join-Path $root 'scripts/ReferenceBundle/ReferenceBundle.csproj') -c Release -p:SkipReferenceBundleVerification=true -- @referenceArguments
    if ($LASTEXITCODE -ne 0) { throw 'Public reference preparation failed. Do not publish this release.' }
}
$manifestPath=Join-Path $bundleRoot 'manifest.json'
$archivePath=Join-Path $bundleRoot 'bundle.zip'
if (!(Test-Path -LiteralPath $manifestPath) -or !(Test-Path -LiteralPath $archivePath)) { throw 'Prepare the release public reference bundle before building or publishing.' }
$manifest=Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
$applicationVersion=([xml](Get-Content -Raw -LiteralPath (Join-Path $root 'src/AIAssistant.Bridge/AIAssistant.Bridge.csproj'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($manifest.applicationVersion -ne $applicationVersion) { throw "Prepare current public references for application $applicationVersion before publishing this release." }
if ($manifest.schema -ne 1 -or $manifest.targetClientKey -notmatch '^Forever/\d+\.\d+\.\d+/\d+$' -or
    (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash -ne $manifest.archiveSha256) { throw 'Release public reference bundle integrity failed.' }
$members=@($manifest.files.psobject.Properties.Name)
foreach ($required in @('PublicMapReferences/current.json','PublicReferenceAssets/WorldArtwork/current.json','PublicReferenceAssets/InstanceAtlas/current.json','PublicReferenceAssets/FlightCatalogue/current.json','PublicReferenceAssets/FishingCatalogue/current.json')) {
    if ($required -notin $members) { throw "Missing release public component: $required" }
}
$archive=[IO.Compression.ZipFile]::OpenRead($archivePath)
try {
    if ($archive.Entries.Count -ne $members.Count -or @($archive.Entries | Where-Object { $_.FullName -notin $members }).Count -gt 0) { throw 'Release public reference members do not match the manifest.' }
} finally { $archive.Dispose() }
Write-Output "Verified bundled release references for $($manifest.targetClientKey); all seven public components are available offline."
