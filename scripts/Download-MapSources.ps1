param([Parameter(Mandatory=$true)][string]$SourceDirectory)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Path $SourceDirectory -Force | Out-Null
$index = Invoke-WebRequest -Uri 'https://undying.app/zones'
[IO.File]::WriteAllText((Join-Path $SourceDirectory 'index.html'), $index.Content)
$slugs = [regex]::Matches($index.Content, 'href="/zones/([a-z0-9-]+)"') | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique
foreach ($slug in $slugs) {
    $page = Invoke-WebRequest -Uri ('https://undying.app/zones/' + $slug)
    [IO.File]::WriteAllText((Join-Path $SourceDirectory ($slug + '.html')), $page.Content)
    $match = [regex]::Match($page.Content, '/maps/(\d+)\.webp')
    if ($match.Success) {
        $file = $match.Groups[1].Value + '.webp'
        Invoke-WebRequest -Uri ('https://undying.app/maps/' + $file) -OutFile (Join-Path $SourceDirectory $file)
    }
}
Write-Output ('Downloaded public reference source pages: ' + $slugs.Count)
$root = Split-Path $PSScriptRoot -Parent
$overrides = Get-Content -Raw -LiteralPath (Join-Path $root 'vendor/maps/artwork-overrides.json') | ConvertFrom-Json
foreach ($artwork in $overrides.maps) {
    $file = ([Uri]$artwork.imageSource).Segments[-1]
    Invoke-WebRequest -Uri $artwork.imageSource -OutFile (Join-Path $SourceDirectory $file)
}
foreach ($mapId in @(1453,1454,1455,1456,1457,1458,1450)) {
    $file = $mapId.ToString() + '.webp'
    Invoke-WebRequest -Uri ('https://undying.app/maps/' + $file) -OutFile (Join-Path $SourceDirectory $file)
}
