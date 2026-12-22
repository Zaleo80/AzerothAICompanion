param([Parameter(Mandatory=$true)][string]$SourceDirectory)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force -Path $SourceDirectory | Out-Null
Invoke-WebRequest 'https://wago.tools/db2/Map/csv?build=1.60.1.71139' -OutFile (Join-Path $SourceDirectory 'Map.csv')
Invoke-WebRequest 'https://foreverwowmap.com/data/instances.js' -OutFile (Join-Path $SourceDirectory 'instances.js')
$index = Invoke-WebRequest 'https://foreverjournal.pro/'
$paths = [regex]::Matches($index.Content, 'href="(/dungeon/[^"#?]+)"') |
    ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
if (!$paths) { throw 'No journal source pages found.' }
foreach ($path in $paths) {
    $slug = $path.Split('/')[-1]
    $file = Join-Path $SourceDirectory ('journal-' + $slug + '.html')
    Invoke-WebRequest ('https://foreverjournal.pro' + $path) -OutFile $file
    $artPaths = [regex]::Matches((Get-Content -Raw -LiteralPath $file), '/journal/maps/[a-z0-9-]+\.webp') |
        ForEach-Object { $_.Value } | Sort-Object -Unique
    foreach ($art in $artPaths) {
        $target = Join-Path $SourceDirectory $art.Split('/')[-1]
        if (!(Test-Path -LiteralPath $target)) {
            try { Invoke-WebRequest ('https://foreverjournal.pro' + $art) -OutFile $target }
            catch { Write-Warning "Instance map artwork unavailable; preparation records the gap: $art" }
        }
    }
}
$atlas = ((Get-Content -Raw (Join-Path $SourceDirectory 'instances.js')) -replace '^window\.ATLAS_INSTANCES = ', '').Trim().TrimEnd(';') | ConvertFrom-Json
foreach ($instance in $atlas.instances | Where-Object { $_.kind -eq 'raid' -or $_.id -eq 'blackrock-spire' }) {
    Invoke-WebRequest ('https://foreverwowmap.com/' + $instance.image) -OutFile (Join-Path $SourceDirectory $instance.image.Split('/')[-1])
}
Write-Output 'Downloaded attributed instance reference snapshots; run Prepare-InstanceMaps.py with this directory.'
