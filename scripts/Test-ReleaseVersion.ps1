#Requires -Version 7
$ErrorActionPreference = 'Stop'
$root = [IO.Directory]::CreateTempSubdirectory('release-versions-').FullName
try {
    $project = Join-Path $root 'src/AzerothAICompanion.Bridge/AzerothAICompanion.Bridge.csproj'
    $manifest = Join-Path $root 'vendor/public-references/manifest.json'
    $collector = Join-Path $root 'addon/AzerothAICompanion_Collector'
    $toc = Join-Path $collector 'AzerothAICompanion_Collector.toc'
    $lua = Join-Path $collector 'Bootstrap.lua'
    New-Item -ItemType Directory -Force (Split-Path $project), (Split-Path $manifest), $collector | Out-Null
    foreach ($case in @(
        @{ Labels = @(); Expected = '0.9.5' }
        @{ Labels = @('bug','release:patch'); Expected = '0.9.5' }
        @{ Labels = @('release:minor'); Expected = '0.10.0' }
        @{ Labels = @('release:major'); Expected = '1.0.0' }
        @{ Labels = @('release:minor','release:major'); Expected = $null }
    )) {
        $xml = '<Project><PropertyGroup><Version>0.9.4</Version></PropertyGroup></Project>'
        $json = '{"applicationVersion": "0.9.4", "metadata": "keep 0.9.4"}'
        [IO.File]::WriteAllText($project, $xml)
        [IO.File]::WriteAllText($manifest, $json)
        $tocText = "## Interface: 16001`r`n## Version: 0.9.4`r`nBootstrap.lua"
        $luaText = 'A.collectorVersion = "0.9.4"' + "`nlocal defaultRate = 2"
        [IO.File]::WriteAllText($toc, $tocText)
        [IO.File]::WriteAllText($lua, $luaText)
        try { $actual = & "$PSScriptRoot/Set-ReleaseVersion.ps1" -Root $root -Labels $case.Labels }
        catch {
            if ($case.Expected -or $_.Exception.Message -ne 'Choose only one release label.') { throw }
            if ([IO.File]::ReadAllText($project) -ne $xml -or [IO.File]::ReadAllText($manifest) -ne $json) { throw 'Conflict changed files.' }
            continue
        }
        if (!$case.Expected -or $actual -ne $case.Expected -or
            [IO.File]::ReadAllText($project) -ne $xml.Replace('0.9.4', $actual) -or
            [IO.File]::ReadAllText($toc) -cne $tocText.Replace('0.9.4', $actual) -or
            [IO.File]::ReadAllText($lua) -cne $luaText.Replace('0.9.4', $actual) -or
            [IO.File]::ReadAllText($manifest) -ne $json.Replace('"0.9.4"', '"' + $actual + '"')) { throw 'Incorrect release version.' }
    }
    foreach ($path in $toc, $lua) {
        $original = [IO.File]::ReadAllText($path)
        [IO.File]::WriteAllText($path, $original.Replace('0.9.4', '0.9.3'))
        try {
            & "$PSScriptRoot/Set-ReleaseVersion.ps1" -Root $root
            throw 'Mismatched Collector was accepted.'
        } catch {
            if ($_.Exception.Message -ne 'Collector versions must match the host before promotion.') { throw }
        }
        if ([IO.File]::ReadAllText($project) -ne $xml -or [IO.File]::ReadAllText($manifest) -ne $json) {
            throw 'Collector mismatch changed the release.'
        }
        [IO.File]::WriteAllText($path, $original)
    }
    'Release version checks passed.'
} finally {
    [IO.File]::Delete($project)
    [IO.File]::Delete($manifest)
    [IO.File]::Delete($toc)
    [IO.File]::Delete($lua)
    foreach ($dir in 'src/AzerothAICompanion.Bridge','src','vendor/public-references','vendor','addon/AzerothAICompanion_Collector','addon') {
        $path = Join-Path $root $dir
        if ([IO.Directory]::Exists($path)) { [IO.Directory]::Delete($path) }
    }
    [IO.Directory]::Delete($root)
}
