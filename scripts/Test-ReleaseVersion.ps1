#Requires -Version 7
$ErrorActionPreference = 'Stop'
$root = [IO.Directory]::CreateTempSubdirectory('release-versions-').FullName
try {
    $project = Join-Path $root 'src/AzerothAICompanion.Bridge/AzerothAICompanion.Bridge.csproj'
    $manifest = Join-Path $root 'vendor/public-references/manifest.json'
    New-Item -ItemType Directory -Force (Split-Path $project), (Split-Path $manifest) | Out-Null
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
        try { $actual = & "$PSScriptRoot/Set-ReleaseVersion.ps1" -Root $root -Labels $case.Labels }
        catch {
            if ($case.Expected -or $_.Exception.Message -ne 'Choose only one release label.') { throw }
            if ([IO.File]::ReadAllText($project) -ne $xml -or [IO.File]::ReadAllText($manifest) -ne $json) { throw 'Conflict changed files.' }
            continue
        }
        if (!$case.Expected -or $actual -ne $case.Expected -or
            [IO.File]::ReadAllText($project) -ne $xml.Replace('0.9.4', $actual) -or
            [IO.File]::ReadAllText($manifest) -ne $json.Replace('"0.9.4"', '"' + $actual + '"')) { throw 'Incorrect release version.' }
    }
    'Release version checks passed.'
} finally {
    [IO.File]::Delete($project)
    [IO.File]::Delete($manifest)
    foreach ($dir in 'src/AzerothAICompanion.Bridge','src','vendor/public-references','vendor') {
        $path = Join-Path $root $dir
        if ([IO.Directory]::Exists($path)) { [IO.Directory]::Delete($path) }
    }
    [IO.Directory]::Delete($root)
}
