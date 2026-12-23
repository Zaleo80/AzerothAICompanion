param([Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$vendor = Join-Path $root 'vendor'
$revision = 'main'
if ((Test-Path (Join-Path $root '.git')) -and (Get-Command git -ErrorAction SilentlyContinue)) {
    $head = git -C $root rev-parse HEAD
    if ($head -match '^[0-9a-f]{40}$') { $revision = $head }
}
function Get-GameFileIndex($directory, $prefix, $patterns) {
    foreach ($pattern in $patterns) {
        $items = @(Get-ChildItem -File -Path (Join-Path $vendor "$directory/$pattern") | Sort-Object Name)
        if (!$items.Count) { throw "Missing game data: $directory/$pattern" }
        foreach ($item in $items) {
            $name = $prefix + '.' + $item.Name
            $ref = $revision
            if ($revision -ne 'main' -and !$tracked.Contains("vendor/$directory/$($item.Name)")) { $ref = 'main' }
            [ordered]@{ Name=$name; Source="$directory/$($item.Name)"; Revision=$ref
                Length=$item.Length; Hash=(Get-FileHash -LiteralPath $item.FullName).Hash }
        }
    }
}
$tracked = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
if ($revision -ne 'main') {
    git -C $root ls-tree -r --name-only HEAD vendor | ForEach-Object { [void]$tracked.Add($_) }
}
$entries = @(
    Get-GameFileIndex public-references PublicReferences @('bundle.zip','manifest.json')
    Get-GameFileIndex local-navigation LocalNavigation @('world-navigation.zip','manifest.json','frames.json','travel.json')
    Get-GameFileIndex travel Travel @('flight-points.json','transport-identities.json','navigation-reference.json','map-points.json','reviewed-map-points.json','fixed-transport-review.json')
    Get-GameFileIndex maps Maps @('*.jpg','catalog.json','hierarchy.json','instance-catalog.json','instance-sources.json','instance-guides.json','instance-rooms.json','zone-levels.json')
    Get-GameFileIndex retail Retail @('references.zip','terrain.zip')
    Get-GameFileIndex retail/instance-maps Retail.InstanceMaps @('*.jpg','*.json')
    Get-GameFileIndex retail/flight-maps Retail.FlightMaps @('*.jpg','*.json')
)
$content = $entries | ConvertTo-Json -Compress
if (!(Test-Path -LiteralPath $OutputFile) -or (Get-Content -LiteralPath $OutputFile -Raw) -cne $content) {
    Set-Content -LiteralPath $OutputFile -Value $content -Encoding utf8NoBOM -NoNewline
}
