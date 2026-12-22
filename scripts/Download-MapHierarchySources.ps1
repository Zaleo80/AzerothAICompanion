param([Parameter(Mandatory=$true)][string]$SourceDirectory)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Path $SourceDirectory -Force | Out-Null
$build = '1.60.1.71139'
foreach ($table in @('UiMap','UiMapAssignment')) {
    Invoke-WebRequest "https://wago.tools/db2/$table/csv?build=$build" -OutFile (Join-Path $SourceDirectory "$table.csv")
}
$pageFile = Join-Path $SourceDirectory 'world-map'
Invoke-WebRequest 'https://efficient.games/wowf/world-map' -OutFile $pageFile
$page = Get-Content -Raw -LiteralPath $pageFile
$extracted = [regex]::Match($page, '<script type="application/json" id="world-map-maps">(.*?)</script>').Groups[1].Value | ConvertFrom-Json
$uiMaps = Import-Csv (Join-Path $SourceDirectory 'UiMap.csv')
$catalog = Get-Content -Raw -LiteralPath (Join-Path (Split-Path $PSScriptRoot -Parent) 'vendor/maps/catalog.json') | ConvertFrom-Json
$missing = $uiMaps | Where-Object { $_.System -eq '0' -and $_.Type -in @('1','2','3') -and [int]$_.ID -notin $catalog.id }
foreach ($map in $extracted | Where-Object { $_.i -in $missing.ID }) {
    Invoke-WebRequest ('https://efficient.games/game-maps/wow/' + $map.f) -OutFile (Join-Path $SourceDirectory $map.f)
}
Write-Output "Downloaded build-pinned map hierarchy sources to $SourceDirectory."
