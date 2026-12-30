param([Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$vendor = Join-Path $root 'vendor'
$revision = $env:AzerothFieldRevision
if ($revision -and $revision -cnotmatch '^[0-9a-f]{40}$') { throw 'Invalid field data revision.' }
if (!$revision -and (Test-Path (Join-Path $root '.git')) -and (Get-Command git -ErrorAction SilentlyContinue)) {
    $head = git -C $root rev-parse HEAD
    if ($head -match '^[0-9a-f]{40}$') { $revision = $head }
}
if (!$revision) { $revision = 'main' } # Source-only fixture builds without Git metadata.
function Get-GameFileIndex($directory, $prefix, $patterns) {
    foreach ($pattern in $patterns) {
        $items = @(Get-ChildItem -File -Path (Join-Path $vendor "$directory/$pattern") | Sort-Object Name)
        if (!$items.Count) { throw "Missing game data: $directory/$pattern" }
        foreach ($item in $items) {
            $name = $prefix + '.' + $item.Name
            [ordered]@{ Name=$name; Source="$directory/$($item.Name)"; Revision=$revision
                Length=$item.Length; Hash=(Get-FileHash -LiteralPath $item.FullName).Hash }
        }
    }
}
$entries = @(
    Get-GameFileIndex public-references PublicReferences @('bundle.zip','manifest.json')
    Get-GameFileIndex local-navigation LocalNavigation @('world-navigation.zip','manifest.json','frames.json','travel.json','approaches.json')
    Get-GameFileIndex travel Travel @('flight-points.json','transport-identities.json','navigation-reference.json','map-points.json','reviewed-map-points.json','fixed-transport-review.json')
    Get-GameFileIndex maps Maps @('*.jpg','catalog.json','hierarchy.json','battlegrounds.json','instance-catalog.json','instance-sources.json','instance-guides.json','instance-rooms.json','zone-levels.json','raid-entrances.json','raid-diagrams.json','native-instance-floors.json','native-raid-floors.json','native-spire-floors.json','flight-artwork.json','exploration-art.zip','cave-art.zip','dungeon-sections.zip','approach-art.zip','regional-terrain.zip')
    Get-GameFileIndex retail Retail @('references.zip','terrain.zip','cities.zip','skill-limits.json','phase-art.zip','minimap-frames.zip','talebound-art.zip')
    Get-GameFileIndex retail/instance-maps Retail.InstanceMaps @('*.jpg','*.json')
    Get-GameFileIndex retail/flight-maps Retail.FlightMaps @('*.jpg','*.json')
    Get-GameFileIndex retail/map-art Retail.MapArt @('*.zip')
    Get-GameFileIndex retail/revealed-maps Retail.RevealedMaps @('*.zip')
)
$content = $entries | ConvertTo-Json -Compress
if (!(Test-Path -LiteralPath $OutputFile) -or (Get-Content -LiteralPath $OutputFile -Raw) -cne $content) {
    Set-Content -LiteralPath $OutputFile -Value $content -Encoding utf8NoBOM -NoNewline
}
