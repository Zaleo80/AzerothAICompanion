[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$destination = Join-Path $root 'vendor/emoji'
New-Item -ItemType Directory -Path $destination -Force | Out-Null
$version = '17.0.3'
$archiveUrl = "https://github.com/jdecked/twemoji/archive/refs/tags/v$version.zip"
$archiveHash = 'D8A269885D95C78123CC0981C8C76A4C55466CDCB6C7C939434323533E6CD754'
$archivePath = Join-Path ([IO.Path]::GetTempPath()) "azerothaicompanion-twemoji-v$version.zip"
function Get-VerifiedFile($url, $path, $hash) {
    if (!(Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash) {
        Invoke-WebRequest -Uri $url -OutFile $path
    }
    if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $hash) { throw "Emoji source checksum mismatch: $url" }
}
Get-VerifiedFile $archiveUrl $archivePath $archiveHash
$unicodeUrl = 'https://www.unicode.org/Public/17.0.0/emoji/emoji-test.txt'
Get-VerifiedFile $unicodeUrl (Join-Path $destination 'emoji-test.txt') '1D8A944F88D7952F7EF7C5167FEF3C67995BCAE24543949710231B03A201ACDA'
Get-VerifiedFile 'https://www.unicode.org/license.txt' (Join-Path $destination 'UNICODE-LICENSE.txt') 'E7A93B009565CFCE55919A381437AC4DB883E9DA2126FA28B91D12732BC53D96'

$source = [IO.Compression.ZipFile]::OpenRead($archivePath)
try {
    $pictures = @($source.Entries | Where-Object { $_.FullName -match '/assets/72x72/[^/]+\.png$' } | Sort-Object FullName)
    $byCode = @{}
    foreach ($picture in $pictures) { $byCode[($picture.Name -replace '-fe0f','' -replace '\.png$','')] = $picture.Name }
    $catalog = foreach ($line in Get-Content -LiteralPath (Join-Path $destination 'emoji-test.txt')) {
        if ($line -notmatch '^([0-9A-F ]+)\s*;\s*(fully-qualified|minimally-qualified|unqualified|component)\s*#\s*\S+\s+E[0-9.]+\s+(.+)$') { continue }
        $codes = $Matches[1].Trim().Split(' ', [StringSplitOptions]::RemoveEmptyEntries)
        $description = $Matches[3]
        $key = ($codes | Where-Object { $_ -ne 'FE0F' } | ForEach-Object { $_.TrimStart('0').ToLowerInvariant() }) -join '-'
        if (!$byCode.ContainsKey($key)) { throw "Missing Twemoji artwork for $key ($description)" }
        $text = ($codes | ForEach-Object { [char]::ConvertFromUtf32([Convert]::ToInt32($_,16)) }) -join ''
        [ordered]@{ text = $text; asset = $byCode[$key]; description = $description }
    }
    $catalog | ConvertTo-Json -Depth 3 -Compress | Set-Content -LiteralPath (Join-Path $destination 'catalog.json') -Encoding utf8NoBOM
    foreach ($name in @('LICENSE','LICENSE-GRAPHICS')) {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($source.GetEntry("twemoji-$version/$name"), (Join-Path $destination "$name.txt"), $true)
    }
    $outputPath = Join-Path $destination "twemoji-$version.zip"
    # Recreate only this generated file, with deterministic entry names and timestamps.
    if (Test-Path -LiteralPath $outputPath) { Remove-Item -LiteralPath $outputPath }
    $output = [IO.Compression.ZipFile]::Open($outputPath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($picture in $pictures) {
            $entry = $output.CreateEntry($picture.Name, [IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = [DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
            $inputStream = $picture.Open(); $outputStream = $entry.Open()
            try { $inputStream.CopyTo($outputStream) } finally { $inputStream.Dispose(); $outputStream.Dispose() }
        }
    } finally { $output.Dispose() }
    [ordered]@{
        twemojiVersion = $version; unicodeVersion = '17.0'; source = $archiveUrl; sourceSha256 = $archiveHash
        unicodeSource = $unicodeUrl; sequences = @($catalog).Count; images = $pictures.Count
        assetsSha256 = (Get-FileHash -LiteralPath $outputPath -Algorithm SHA256).Hash
        catalogSha256 = (Get-FileHash -LiteralPath (Join-Path $destination 'catalog.json') -Algorithm SHA256).Hash
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $destination 'sources.json') -Encoding utf8NoBOM
    Write-Output "Verified and bundled Twemoji $version / Unicode 17.0: $(@($catalog).Count) emoji sequences."
} finally { $source.Dispose() }
