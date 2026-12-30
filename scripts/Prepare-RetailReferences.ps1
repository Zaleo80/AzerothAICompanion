[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$build='12.1.7.71586'
$commit='ac3786e076f24b30cb0216fbc79935124c3a2fc2'
$directory=Join-Path $PSScriptRoot '../vendor/retail'
$null=New-Item -ItemType Directory -Force -Path $directory
$target=Join-Path $directory 'references.zip'
$http=[Net.Http.HttpClient]::new([Net.Http.HttpClientHandler]@{AllowAutoRedirect=$false;UseCookies=$false})
$http.MaxResponseContentBufferSize=8388608
$http.Timeout=[TimeSpan]::FromSeconds(25)
$sources=[ordered]@{}
foreach($table in 'UiMap','UiMapAssignment','UiMapXMapArt','TaxiNodes','TaxiPath','JournalInstance','JournalEncounter','JournalEncounterXMapLoc','UiMapGroupMember','Map','AreaPOI','AreaTable','UiMapArt','UiMapArtStyleLayer','WorldMapOverlay','SkillLine','ContentTuning','UiMapLink'){
    $sources["$table.csv"]="https://wago.tools/db2/$table/csv?build=$build"
}
$root="https://raw.githubusercontent.com/tr0tsky0/Mapzeroth/$commit"
$sources['LICENSE']="$root/LICENSE"
foreach($file in 'Edges','NodeNames_enUS','Nodes_Argus','Nodes_BfA','Nodes_BrokenIsles','Nodes_Draenor','Nodes_DragonIsles','Nodes_EK','Nodes_IsolatedMaps','Nodes_Kalimdor','Nodes_KhazAlgar','Nodes_Northrend','Nodes_Outlands','Nodes_Pandaria','Nodes_Shadowlands','Nodes_Zandalar'){
    $sources["$file.lua"]="$root/Data/Modern/$file.lua"
}
$memory=[IO.MemoryStream]::new()
$zip=[IO.Compression.ZipArchive]::new($memory,'Create',$true)
function Add-RetailEntry([string]$Name,[byte[]]$Bytes){
    $entry=$zip.CreateEntry($Name,'Optimal')
    $stream=$entry.Open()
    try { $stream.Write($Bytes,0,$Bytes.Length) } finally { $stream.Dispose() }
}
try {
    $receipts=foreach($key in $sources.Keys){
        $bytes=$http.GetByteArrayAsync($sources[$key]).GetAwaiter().GetResult()
        if($bytes.Length -lt 100 -or $bytes[0] -eq 60){throw "Unexpected Retail source $key"}
        Add-RetailEntry $key $bytes
        [ordered]@{file=$key;url=$sources[$key];sha256=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes));retrievedAt=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()}
    }
    Add-RetailEntry 'manifest.json' ([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $receipts -Depth 4)))
} finally { $zip.Dispose(); $http.Dispose() }
if($memory.Length -gt 16777216){throw 'Retail reference bundle too large'}
[IO.File]::WriteAllBytes("$target.tmp",$memory.ToArray())
[IO.File]::Move("$target.tmp",$target,$true)
Get-FileHash $target
