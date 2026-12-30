param([Parameter(Mandatory=$true)][string]$SourceDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
New-Item -ItemType Directory -Force -Path $SourceDirectory | Out-Null
$sources = [Collections.Generic.List[object]]::new()
function Read-PublicPage([string]$Url) {
    $file = Join-Path $SourceDirectory (([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($Url)))) + '.html')
    if (!(Test-Path -LiteralPath $file)) { Invoke-WebRequest $Url -OutFile $file }
    $script:sources.Add(@{url=$Url;sha256=(Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant()})
    Get-Content -Raw -Encoding utf8 -LiteralPath $file
}
function Plain([string]$Text) { [Net.WebUtility]::HtmlDecode(($Text -replace '<[^>]+>', '').Trim()) }
function Key([string]$Name) { (($Name.ToLowerInvariant() -replace '^the\s+', '') -replace '[^a-z0-9]', '') }
$guides = [Collections.Generic.List[object]]::new()
foreach ($section in @('dungeons','raids')) {
    $index = Read-PublicPage "https://undying.app/$section"
    $paths = [regex]::Matches($index, "href=`"(/$section/[a-z0-9-]+)`"") | ForEach-Object {$_.Groups[1].Value} | Sort-Object -Unique
    foreach ($path in $paths) {
        $url = 'https://undying.app' + $path
        try { $page = Read-PublicPage $url }
        catch {
            if ($_.Exception.Response.StatusCode -eq [Net.HttpStatusCode]::NotFound) { continue }
            throw
        }
        $name = Plain ([regex]::Match($page, '<h1[^>]*>(.*?)</h1>', 'Singleline').Groups[1].Value)
        if (!$name) { continue }
        $guides.Add(@{name=$name;key=(Key $name);url=$url;tactics=($page -match 'How to beat');kind=($section -eq 'raids' ? 'Raid' : 'Dungeon')})
    }
}
# Discover the published Forever raid overview URLs rather than constructing assumed guide slugs.
$raidIndex = Read-PublicPage 'https://endgametools.com/en/wow-forever/raids'
$raidPaths = [regex]::Matches($raidIndex, 'href="(/en/wow-forever/raids/[a-z0-9-]+)"') |
    ForEach-Object {$_.Groups[1].Value} | Sort-Object -Unique
foreach ($path in $raidPaths) {
    $url = 'https://endgametools.com' + $path
    $page = Read-PublicPage $url
    $name = Plain ([regex]::Match($page, '<h1[^>]*>(.*?)</h1>', 'Singleline').Groups[1].Value)
    $name = $name -replace ': bosses,.*$', ''
    if ($name) { $guides.Add(@{name=$name;key=(Key $name);url=$url;tactics=$false;kind='Raid'}) }
}
$maps = Get-Content -Raw -Encoding utf8 (Join-Path $root 'vendor/maps/instance-catalog.json') | ConvertFrom-Json
$diagramFile = Join-Path $root 'vendor/maps/raid-diagrams.json'
$diagramSlugs = @()
if (Test-Path -LiteralPath $diagramFile) {
    $diagrams = Get-Content -Raw -Encoding utf8 -LiteralPath $diagramFile | ConvertFrom-Json
    $diagramSlugs = @($diagrams.maps.instance.slug | Sort-Object -Unique)
    $maps = @($maps) + @($diagrams.maps)
    $journalIndex = Read-PublicPage 'https://foreverjournal.pro/raids'
    $journalPaths = [regex]::Matches($journalIndex, 'href="(/raid/[a-z0-9-]+)"') |
        ForEach-Object {$_.Groups[1].Value} | Sort-Object -Unique
    foreach ($path in $journalPaths) {
        $url = 'https://foreverjournal.pro' + $path
        $page = Read-PublicPage $url
        $name = Plain ([regex]::Match($page, '<h1[^>]*>(.*?)</h1>', 'Singleline').Groups[1].Value)
        if ($name) { $guides.Add(@{name=$name;key=(Key $name);url=$url;tactics=$false;kind='Raid'}) }
    }
}
$table = Invoke-WebRequest 'https://wago.tools/db2/Map/csv?build=1.60.1.71139'
$physical = @{}
foreach ($row in $table.Content | ConvertFrom-Csv) { $physical[[int]$row.ID] = $row.MapName_lang }
$sources.Add(@{url='https://wago.tools/db2/Map/csv?build=1.60.1.71139';sha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($table.Content))).ToLowerInvariant()})
$entries = foreach ($group in $maps | Group-Object {$_.instance.slug}) {
    $instance = $group.Group[0].instance
    $aliases = @($instance.name, $physical[[int]$instance.gameMapId]) | Where-Object {$_} | Sort-Object -Unique
    $candidates = @($guides | Where-Object { $guide=$_; $guide.kind -eq $instance.kind -and
        @($aliases | Where-Object { (Key $_) -eq $guide.key -or (Key $_).Contains($guide.key) }).Count -gt 0 })
    $guide = $candidates | Sort-Object @{Expression={$_.key.Length};Descending=$true},
        @{Expression={$instance.slug -in $diagramSlugs -and $_.url -like 'https://foreverjournal.pro/*'};Descending=$true},
        @{Expression={$_.url -like 'https://undying.app/*'};Descending=$true} | Select-Object -First 1
    if (!$guide) { throw ('No verified overview link for ' + $instance.name) }
    @{slug=$instance.slug;entranceNames=@($aliases);guide=@{title=($guide.tactics ? 'Dungeon guide and boss tactics' : ($instance.kind + ' guide and boss overview'));url=$guide.url}}
}
$manifest = @{clientKey='Forever/1.60.1/71139';observedOn='2026-12-05';sources=@($sources);entries=@($entries)}
$manifest | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 (Join-Path $root 'vendor/maps/instance-guides.json')
Write-Output ('Prepared ' + @($entries).Count + ' verified instance guide links; no tactics text was copied.')
