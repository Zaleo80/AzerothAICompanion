[CmdletBinding()]
param(
    [string]$Source = (Join-Path $env:LOCALAPPDATA 'AzerothAICompanion/ReleaseSource/RetailMapArt-12.1.7.71586'),
    [switch]$Collect,
    [switch]$Instance,
    [switch]$Native,
    [switch]$AlternateArt,
    [int[]]$MapId
)
$ErrorActionPreference = 'Stop'
$build = '12.1.7.71586'
$vendor = Join-Path $PSScriptRoot '../vendor/retail'
$target = Join-Path $vendor $(if ($Instance) { 'instance-maps' } else { 'flight-maps' })
if ($Native) {
    if ($Collect -or $Instance -or !$MapId) { throw 'Native rendering requires offline inputs and explicit IDs.' }
    $target = Join-Path $Source $(if ($AlternateArt) { 'alternate-art' } else { 'rendered' })
}
if ($AlternateArt -and !$Native) { throw 'Alternate artwork requires native tiles.' }
$null = New-Item -ItemType Directory -Force -Path $Source,$target
Add-Type -AssemblyName System.Drawing
Add-Type -Path (Join-Path $PSScriptRoot 'RetailMapTile.cs')
$http = [Net.Http.HttpClient]::new()
$http.MaxResponseContentBufferSize = 8MB
$http.Timeout = [TimeSpan]::FromSeconds(30)
function Get-FlightSource([string]$Name,[string]$Url) {
    $file = Join-Path $Source $Name
    if (!(Test-Path -LiteralPath $file)) {
        if (!$Collect) { throw "Missing source $Name. Use -Collect to prepare offline inputs." }
        if ($Url.StartsWith('https://wago.tools/')) { Start-Sleep -Milliseconds 2100 }
        $bytes = $http.GetByteArrayAsync($Url).GetAwaiter().GetResult()
        if ($bytes.Length -eq 0) { throw "Empty source $Name" }
        [IO.File]::WriteAllBytes($file,$bytes)
    }
    $item = Get-Item -LiteralPath $file
    if ($item.Length -gt 8MB -or $item.Attributes.HasFlag([IO.FileAttributes]::ReparsePoint)) { throw "Invalid source $Name" }
    [ordered]@{ url=$Url; sha256=(Get-FileHash -LiteralPath $file).Hash; retrievedAt=([DateTimeOffset]$item.LastWriteTimeUtc).ToUnixTimeSeconds() }
}
function Read-FlightTable([string]$Name) {
    $data = tar -xOf (Join-Path $vendor 'references.zip') "$Name.csv"
    if ($LASTEXITCODE) { throw "Cannot read $Name." }
    $data | ConvertFrom-Csv
}
$tables = foreach ($name in 'UiMapArt','UiMapArtTile','UiMapArtStyleLayer') {
    Get-FlightSource "$name.csv" "https://wago.tools/db2/$name/csv?build=$build"
}
$art = Import-Csv "$Source/UiMapArt.csv" | Group-Object ID -AsHashTable -AsString
$layers = Import-Csv "$Source/UiMapArtStyleLayer.csv" | Where-Object LayerIndex -eq 0 | Group-Object UiMapArtStyleID -AsHashTable -AsString
$tiles = Import-Csv "$Source/UiMapArtTile.csv" | Where-Object LayerIndex -eq 0 | Group-Object UiMapArtID -AsHashTable -AsString
$links = Read-FlightTable UiMapXMapArt | Group-Object UiMapID -AsHashTable -AsString
$assignments = Read-FlightTable UiMapAssignment
$areas = $assignments | Where-Object {
    $_.AreaID -ne 0 -and $_.UiMin_0 -eq 0 -and $_.UiMin_1 -eq 0 -and $_.UiMax_0 -eq 1 -and $_.UiMax_1 -eq 1
} | Group-Object UiMapID -AsHashTable -AsString
# Standalone outdoor frames used by the pinned taxi catalogue in addition to all world continents.
$regions = 830,882,885,1355,1970,2133,2200,2346,2351,2352,2371,2405,2413,2472,2509,2599,2600
$maps = Read-FlightTable UiMap | Where-Object { ($_.System -eq 0 -and $_.Type -eq 2) -or [int]$_.ID -in $regions }
if ($Instance) {
    if (!$MapId) { throw 'Specify explicit instance UiMap IDs.' }
    $journal = (Read-FlightTable JournalEncounterXMapLoc).UiMapID
    $maps = @(Read-FlightTable UiMap | Where-Object { $_.Type -eq 4 -and $_.ID -in $journal -and [int]$_.ID -in $MapId })
    if ($maps.Count -ne $MapId.Count) { throw 'Invalid or duplicate journal floor.' }
}
if ($Native) {
    $maps = @(Read-FlightTable UiMap | Where-Object { [int]$_.ID -in $MapId })
    if ($maps.Count -ne $MapId.Count) { throw 'Missing or duplicate native map.' }
}
$frames = foreach ($map in $maps) {
    $id = [int]$map.ID
    if ($MapId -and $id -notin $MapId) { continue }
    $link = $links["$id"]
    $base = @($link | Where-Object PhaseID -eq 0)
    if ($base.Count -ne 1 -or (!$Native -and $link.Count -ne 1)) { throw "Ambiguous art for $id." }
    if ($AlternateArt) {
        $variants = $link | Where-Object {$_.PhaseID -ne 0 -and $_.UiMapArtID -ne $base[0].UiMapArtID} |
            Group-Object UiMapArtID
        foreach ($variant in $variants) {
            @{ Map=$map; ArtId=$variant.Name; Stem="$id-$($variant.Name)" }
        }
    } else {
        @{ Map=$map; ArtId=$base[0].UiMapArtID; Stem="$id" }
    }
}
try {
    foreach ($frame in $frames) {
        $map = $frame.Map
        $id = [int]$map.ID
        $key = $frame.ArtId
        $file = Join-Path $target "$($frame.Stem).jpg"
        $record = [ordered]@{ mapId=$id; artId=[int]$key; build=$build; tables=$tables }
        if ($map.Type -eq 3 -and !$Native) {
            $area = @($areas["$id"].AreaID | Where-Object { $_ } | Sort-Object -Unique)
            if (!$area.Count) {
                $record.tables += Get-FlightSource 'AreaTable.csv' "https://wago.tools/db2/AreaTable/csv?build=$build"
                $game = @($assignments | Where-Object UiMapID -eq $id | Select-Object -ExpandProperty MapID -Unique)
                if ($game.Count -ne 1) { throw "Ambiguous game map for $id." }
                $area = @(Import-Csv "$Source/AreaTable.csv" | Where-Object {
                    $_.ContinentID -eq $game[0] -and $_.ParentAreaID -eq 0 -and $_.AreaName_lang -eq $map.Name_lang
                } | Select-Object -ExpandProperty ID)
            }
            if ($area.Count -ne 1) { throw "Ambiguous area for $id." }
            $name = "$($area[0])-0.jpg"
            $record.sources = @(Get-FlightSource $name "https://wow.zamimg.com/images/wow/maps/enus/original/$name")
            $image = [Drawing.Image]::FromFile("$Source/$name")
            try {
                if ($image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Jpeg.Guid -or $image.Width -lt 1000 -or
                    $image.Width -gt 1024 -or [Math]::Abs($image.Width*2-$image.Height*3) -gt 8) { throw "Invalid frame $id." }
            } finally { $image.Dispose() }
            Copy-Item -LiteralPath "$Source/$name" -Destination $file
        } else {
            $layer = $layers[$art[$key][0].UiMapArtStyleID][0]
            $width = [int]$layer.LayerWidth
            $height = [int]$layer.LayerHeight
            $size = [int]$layer.TileWidth
            if ("${width}x${height}x${size}" -notin '1002x668x256','3840x2560x256','3665x2440x256','512x512x512' -or $layer.TileHeight -ne $size) {
                throw "Unsupported base layer $id."
            }
            $image = [Drawing.Bitmap]::new($width,$height)
            $seen = @{}
            try {
                $record.sources = @(foreach ($tile in $tiles[$key]) {
                    $fdid = [int]$tile.FileDataID
                    $x = $size*[int]$tile.ColIndex
                    $y = $size*[int]$tile.RowIndex
                    if ($x -lt 0 -or $x -ge $width -or $y -lt 0 -or $y -ge $height -or $seen.ContainsKey("$x,$y")) {
                        throw "Invalid tile position for $id."
                    }
                    $seen["$x,$y"] = $true
                    $name = "$fdid.blp"
                    if ($Native) {
                        $name = "mainline/$name"
                        $receipt = Get-FlightSource $name "casc://wow/$build/$fdid"
                    } else {
                        $receipt = Get-FlightSource $name "https://wago.tools/api/casc/$($fdid)?version=$build"
                    }
                    $receipt.x = $x
                    $receipt.y = $y
                    $pixels = [RetailMapTile]::Decode([IO.File]::ReadAllBytes("$Source/$name"),$size,($Native -and $y+$size -ge $height))
                    # Preserve the published frame. Do not stretch a short bottom tile over absent rows.
                    $rows = [int]($pixels.Length / $size)
                    if ($rows -ne $size) { $receipt.tileHeight = $rows }
                    $receipt
                    $rect = [Drawing.Rectangle]::new($x,$y,[Math]::Min($size,$width-$x),[Math]::Min($rows,$height-$y))
                    $data = $image.LockBits($rect,'WriteOnly','Format32bppArgb')
                    try {
                        for ($row=0; $row -lt $rect.Height; $row++) {
                            [Runtime.InteropServices.Marshal]::Copy($pixels,$row*$size,[IntPtr]::Add($data.Scan0,$row*$data.Stride),$rect.Width)
                        }
                    } finally { $image.UnlockBits($data) }
                })
                if ($seen.Count -ne [Math]::Ceiling($width/$size)*[Math]::Ceiling($height/$size)) { throw "Incomplete frame $id." }
                $codec = [Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object MimeType -eq 'image/jpeg'
                $options = [Drawing.Imaging.EncoderParameters]::new(1)
                $quality = if ($Native) { 86 } else { 92 }
                $options.Param[0] = [Drawing.Imaging.EncoderParameter]::new([Drawing.Imaging.Encoder]::Quality,[long]$quality)
                try {
                    if ($Native -and $width -eq 3840) {
                        # Preserve the complete frame while bounding download size and decode memory.
                        $output = [Drawing.Bitmap]::new(1920,1280)
                        try {
                            $graphics = [Drawing.Graphics]::FromImage($output)
                            try {
                                $graphics.InterpolationMode = 'HighQualityBicubic'
                                $graphics.DrawImage($image,0,0,1920,1280)
                            } finally { $graphics.Dispose() }
                            $output.Save($file,$codec,$options)
                        } finally { $output.Dispose() }
                    } else { $image.Save($file,$codec,$options) }
                } finally { $options.Dispose() }
            } finally { $image.Dispose() }
        }
        $record.sha256 = (Get-FileHash -LiteralPath $file).Hash
        $record | ConvertTo-Json -Depth 6 -Compress | Set-Content -Encoding utf8NoBOM -LiteralPath "$target/$($frame.Stem).json"
        Write-Output "Verified $id $($map.Name_lang) ($($record.sources.Count) sources)"
    }
} finally { $http.Dispose() }
