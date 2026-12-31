#Requires -Version 7
[CmdletBinding()]
param([string[]]$Labels = @(), [string]$Root = (Split-Path $PSScriptRoot -Parent))

$ErrorActionPreference = 'Stop'
$project = Join-Path $Root 'src/AzerothAICompanion.Bridge/AzerothAICompanion.Bridge.csproj'
$manifest = Join-Path $Root 'vendor/public-references/manifest.json'
$xml = Get-Content -Raw -LiteralPath $project
$json = Get-Content -Raw -LiteralPath $manifest
$previous = ([xml]$xml).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if ($previous -cnotmatch '^\d+\.\d+\.\d+$' -or ($json | ConvertFrom-Json).applicationVersion -cne $previous) {
    throw 'The host and validated bundle must start at the same three-part version.'
}
$version = [version]$previous
$choices = @($Labels | Where-Object { $_ -in 'release:major','release:minor','release:patch' } | Sort-Object -Unique)
if ($choices.Count -gt 1) { throw 'Choose only one release label.' }
$next = if ($choices -contains 'release:major') {
    "$($version.Major + 1).0.0"
} elseif ($choices -contains 'release:minor') {
    "$($version.Major).$($version.Minor + 1).0"
} else {
    "$($version.Major).$($version.Minor).$($version.Build + 1)"
}
if (($next.Split('.') | Where-Object { [int]$_ -gt 65534 })) { throw 'Version exceeds assembly limits.' }
$oldVersion = "<Version>$previous</Version>"
$oldField = '"applicationVersion": "' + $previous + '"'
if (!$xml.Contains($oldVersion) -or !$json.Contains($oldField)) { throw 'Unexpected version fields.' }
$collector = Join-Path $Root 'addon/AzerothAICompanion_Collector'
$toc = Join-Path $collector 'AzerothAICompanion_Collector.toc'
$lua = Join-Path $collector 'Bootstrap.lua'
$tocText = [IO.File]::ReadAllText($toc)
$luaText = [IO.File]::ReadAllText($lua)
$tocVersion = "## Version: $previous"
$luaVersion = 'A.collectorVersion = "' + $previous + '"'
foreach ($field in @(
    @{ Text = $tocText; Pattern = '(?m)^## Version:[^\r\n]*'; Expected = $tocVersion }
    @{ Text = $luaText; Pattern = '(?m)^A\.collectorVersion\s*=[^\r\n]*'; Expected = $luaVersion }
)) {
    $lines = [regex]::Matches($field.Text, $field.Pattern)
    if ($lines.Count -ne 1 -or $lines[0].Value -cne $field.Expected) {
        throw 'Collector versions must match the host before promotion.'
    }
}
# Preserve the validated archive, preparation date and original source evidence byte for byte.
[IO.File]::WriteAllText($project, $xml.Replace($oldVersion, "<Version>$next</Version>"))
[IO.File]::WriteAllText($manifest, $json.Replace($oldField, '"applicationVersion": "' + $next + '"'))
[IO.File]::WriteAllText($toc, $tocText.Replace($tocVersion, "## Version: $next"))
[IO.File]::WriteAllText($lua, $luaText.Replace($luaVersion, 'A.collectorVersion = "' + $next + '"'))
$next
