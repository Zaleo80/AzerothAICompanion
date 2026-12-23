[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$pin='afc3b78d12fb3bcfa6b21e5332031ad3d7572e19'
$expected='880E396FBAAC7DCF99D33FC706A7F129147F2910F8414A143F8DEA57E327C06B'
$vendor=Join-Path $root 'vendor/libdeflate'
$source=Join-Path $vendor 'LibDeflate.lua'
New-Item -ItemType Directory -Path $vendor -Force | Out-Null
if(!(Test-Path -LiteralPath $source)) {
    Invoke-WebRequest -Uri "https://raw.githubusercontent.com/SafeteeWoW/LibDeflate/$pin/LibDeflate.lua" -OutFile $source
}
if((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne $expected) {throw 'Pinned LibDeflate source checksum mismatch.'}
if(!(Test-Path -LiteralPath (Join-Path $vendor 'LICENSE.txt'))) {
    Invoke-WebRequest -Uri "https://raw.githubusercontent.com/SafeteeWoW/LibDeflate/$pin/LICENSE.txt" -OutFile (Join-Path $vendor 'LICENSE.txt')
}
$lines=[Collections.Generic.List[string]]::new()
$lines.Add('-- Modified private copy for AzerothAICompanion. Upstream license and source are retained below.')
$lines.Add("-- Pinned upstream commit: $pin")
$lines.Add('-- Local changes: private library instance and cooperative compression-loop checkpoints.')
$lines.Add('local _, Assistant = ...')
$lines.Add('local function checkpoint() if Assistant and Assistant.workActive then Assistant.WorkCheckpoint() end end')
$lines.Add('local function privateLibrary()')
$lines.Add('local LibStub = nil -- Never replace or reuse another addon library instance.')
$compressing=$true
$loopPending=$false
$checkpoints=0
foreach($line in ([IO.File]::ReadAllText($source) -split '\r?\n')) {
    if($line -match '^local function CreateReader\(') {$compressing=$false}
    $lines.Add($line)
    if($compressing) {
        if($line -match '^\s*(for|while)\b') {$loopPending=$true}
        if($loopPending -and $line -match '\bdo\s*(--.*)?$') {
            $indent=[regex]::Match($line,'^\s*').Value
            $lines.Add($indent+'  checkpoint()')
            $checkpoints++
            $loopPending=$false
        } elseif($loopPending -and $line -match '\bdo\b.*\bend\s*$') {$loopPending=$false}
    }
}
$lines.Add('end')
$lines.Add('Assistant.Deflate = privateLibrary()')
$target=Join-Path $root 'addon/AzerothAICompanion_Collector/Lib/LibDeflate.lua'
[IO.File]::WriteAllText($target,($lines -join "`n"),[Text.UTF8Encoding]::new($false))
Write-Output "Verified pinned LibDeflate; generated private addon compressor with $checkpoints cooperative checkpoints."
