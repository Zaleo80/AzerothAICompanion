#Requires -Version 7
# No network, player data, real tokens or Git checkout required.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/CurseForge.ps1"
$root = Join-Path $PSScriptRoot '..'
$version = ([xml](Get-Content "$root/src/AzerothAICompanion.Bridge/AzerothAICompanion.Bridge.csproj" -Raw)).Project.PropertyGroup.Version |
    Where-Object { $_ } | Select-Object -First 1
$tag = "v$version"
$sha = 'a' * 40
$release = @{ tag_name = $tag; published_at = '2026-01-01T00:00:00Z'; draft = $false; prerelease = $false }
$ref = @{ ref = "refs/tags/$tag"; object = @{ type = 'commit'; sha = $sha } }
function git($command, $revision) {
    if ($command -ne 'rev-parse' -or $revision -ne 'HEAD') { throw 'Unexpected Git request.' }
    $sha
}
function gh($command, $endpoint) {
    if ($command -ne 'api') { throw 'Unexpected GitHub command.' }
    $script:LASTEXITCODE = 0
    switch ($endpoint) {
        "repos/Zaleo80/AzerothAICompanion/releases/tags/$tag" { $release | ConvertTo-Json }
        "repos/Zaleo80/AzerothAICompanion/git/ref/tags/$tag" { $ref | ConvertTo-Json }
        'repos/Zaleo80/AzerothAICompanion/actions/runs/42/jobs?filter=all&per_page=100' { 'CurseForge Retail' }
        default { throw 'Unexpected GitHub request.' }
    }
}
function Assert-Rejection([scriptblock]$Action, [string]$Expected) {
    try { & $Action } catch {
        if (!$_.Exception.Message.StartsWith($Expected)) { throw }
        return
    }
    throw "Expected rejection: $Expected"
}
Assert-CollectorRelease $tag $sha
if ((Test-CollectorUploaded Retail 42 1) -or (Test-CollectorUploaded Forever 42 2) -or
    !(Test-CollectorUploaded Retail 42 2)) { throw 'Incorrect matrix retry decision.' }
foreach ($invalid in 'main','v1.2','v1.2.3-beta','v1.2.3/path') {
    Assert-Rejection { Assert-CollectorRelease $invalid $sha } 'Unexpected release checkout'
}
foreach ($field in 'draft','prerelease') {
    $release[$field] = $true
    Assert-Rejection { Assert-CollectorRelease $tag $sha } 'A published stable'
    $release[$field] = $false
}
$ref.object.sha = 'b' * 40
Assert-Rejection { Assert-CollectorRelease $tag $sha } 'Release tag no longer'

$requests = [Collections.Generic.List[object]]::new()
function Invoke-RestMethod($Uri, $Headers, $Method, $Form, $MaximumRedirection, $MaximumRetryCount, $TimeoutSec, $ErrorAction) {
    if ($Headers['X-Api-Token'] -cne 'fixture' -or $MaximumRedirection -ne 0 -or $MaximumRetryCount -ne 0) {
        throw 'Invalid request options.'
    }
    if ($Uri -ceq 'https://wow.curseforge.com/api/game/wow/versions' -and !$Method) { return $catalog }
    if ($Uri -cne 'https://wow.curseforge.com/api/projects/123/upload-file' -or $Method -ne 'Post' -or
        $Form.file.FullName -cne $archive) { throw 'Unexpected upload request.' }
    $requests.Add(($Form.metadata | ConvertFrom-Json))
    return $receipt
}
$receipt = @{ id = 456 }
$temp = [IO.Directory]::CreateTempSubdirectory('collector-check-')
try {
    $dir = $temp.FullName
    Assert-Rejection { New-CollectorPackage 'v99999.0.0' Forever $dir } 'Unexpected standalone'
    Assert-Rejection { New-CollectorPackage $tag Classic $dir } 'Unsupported Collector'
    $product = Get-Content "$root/src/AzerothAICompanion.Core/GameProduct.cs" -Raw
    foreach ($case in @(
        @{ Edition='Forever'; Interface=16001; Flavor='camelot'; Version='1.60.1'; Type=88568; Channel='release' }
        @{ Edition='Retail'; Interface=120107; Flavor='mainline'; Version='12.1.7'; Type=517; Channel='beta' }
    )) {
        $edition = $case.Edition
        if ($edition -eq 'Retail' -and (!$product.Contains("RetailInterface = $($case.Interface);") -or
            !$product.Contains('RetailVersion = "' + $case.Version + '";'))) { throw 'Retail client mismatch.' }
        New-CollectorPackage $tag $edition $dir
        $name = 'AzerothAICompanion_Collector'
        $archive = Join-Path $dir "$name-$tag-$edition.zip"
        $zip = [IO.Compression.ZipFile]::OpenRead($archive)
        try {
            $reader = [IO.StreamReader]::new($zip.GetEntry("$name/$name.toc").Open())
            try { $toc = $reader.ReadToEnd() -split '\r?\n' } finally { $reader.Dispose() }
            $expected = @("$name/LICENSE","$name/$name.toc") + @($toc -cmatch '\.lua$' | ForEach-Object { "$name/$_" })
            if ($toc -cnotcontains "## Version: $version" -or $toc -cnotcontains "## Interface: $($case.Interface)" -or
                $toc -cnotcontains "## AllowLoadGameType: $($case.Flavor)" -or
                (Compare-Object $expected $zip.Entries.FullName -CaseSensitive)) { throw 'Incorrect archive contents.' }
        } finally { $zip.Dispose() }

        $other = @{ gameVersionTypeID=1; name=$case.Version; id=32 }
        $old = @{ gameVersionTypeID=$case.Type; name='0.0.1'; id=33 }
        $valid = @{ gameVersionTypeID=$case.Type; name=$case.Version; id=34 }
        $catalog = @($other, $old)
        $requests.Clear()
        Assert-Rejection { Publish-CollectorPackage $tag $edition $dir '123' 'fixture' } 'Expected one CurseForge'
        $catalog = @($valid, $valid)
        Assert-Rejection { Publish-CollectorPackage $tag $edition $dir '123' 'fixture' } 'Expected one CurseForge'
        $catalog = @($other, $old, $valid)
        Assert-Rejection { Publish-CollectorPackage $tag $edition $dir '123' '' } 'Configure CURSEFORGE'
        $id = Publish-CollectorPackage $tag $edition $dir '123' 'fixture'
        $meta = $requests[0]
        if ($id -ne 456 -or $requests.Count -ne 1 -or $meta.gameVersions.Count -ne 1 -or
            $meta.gameVersions[0] -ne 34 -or $meta.releaseType -cne $case.Channel -or
            !$meta.displayName.Contains($tag) -or !$meta.changelog.Contains($case.Version)) { throw 'Invalid upload metadata.' }
        $receipt = @{}
        Assert-Rejection { Publish-CollectorPackage $tag $edition $dir '123' 'fixture' } 'No upload receipt'
        $receipt = @{ id = 456 }
    }
} finally {
    $temp.Delete($true)
}
Write-Output 'Collector release gates, standalone ZIPs and synthetic CurseForge uploads passed.'
