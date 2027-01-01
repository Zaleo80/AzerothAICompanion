#Requires -Version 7
# Shared by the release jobs and offline tests. Only the upload step receives a CurseForge token.
function Assert-CollectorRelease([string]$Tag, [string]$Sha) {
    if ($Tag -cnotmatch '^v[0-9]+\.[0-9]+\.[0-9]+\z' -or $Sha -cnotmatch '^[0-9a-f]{40}\z' -or
        (git rev-parse HEAD) -cne $Sha) { throw 'Unexpected release checkout.' }
    $repo = 'repos/Zaleo80/AzerothAICompanion'
    $release = gh api "$repo/releases/tags/$Tag" | ConvertFrom-Json
    if ($LASTEXITCODE -or $release.tag_name -cne $Tag -or !$release.published_at -or
        $release.draft -ne $false -or $release.prerelease -ne $false) {
        throw 'A published stable GitHub release is required.'
    }
    # The Windows workflow creates a lightweight tag pointing at the tested commit.
    $ref = gh api "$repo/git/ref/tags/$Tag" | ConvertFrom-Json
    if ($LASTEXITCODE -or $ref.ref -cne "refs/tags/$Tag" -or $ref.object.type -cne 'commit' -or
        $ref.object.sha -cne $Sha) { throw 'Release tag no longer matches the tested commit.' }
}

function Test-CollectorUploaded([string]$Edition, [long]$RunId, [int]$Attempt) {
    if ($Attempt -eq 1) { return $false }
    # A matrix job may be rerun independently, even after it already succeeded.
    $endpoint = "repos/Zaleo80/AzerothAICompanion/actions/runs/$RunId/jobs?filter=all&per_page=100"
    $successful = gh api $endpoint --paginate --jq '.jobs[] | select(.conclusion == "success") | .name'
    if ($LASTEXITCODE) { throw 'Cannot verify earlier upload attempts.' }
    return $successful -ccontains "CurseForge $Edition"
}

function Get-CollectorTarget([string]$Tag, [string]$Edition, [string]$Directory) {
    if ($Tag -cnotmatch '^v[0-9]+\.[0-9]+\.[0-9]+\z') { throw 'Invalid version tag.' }
    # WoW gameVersionTypeID values used by BigWigsMods/packager (release.sh).
    switch -CaseSensitive ($Edition) {
        Forever { $type = 88568; $version = '1.60.1'; $flavor = 'camelot'; $channel = 'release' }
        Retail  { $type = 517; $version = '12.1.7'; $flavor = 'mainline'; $channel = 'beta' }
        default { throw 'Unsupported Collector edition.' }
    }
    $v = [version]$version
    [pscustomobject]@{
        TypeId = $type
        GameVersion = $version
        Flavor = $flavor
        Interface = $v.Major * 10000 + $v.Minor * 100 + $v.Build
        Channel = $channel
        Path = Join-Path $Directory "AzerothAICompanion_Collector-$Tag-$Edition.zip"
    }
}

function New-CollectorPackage([string]$Tag, [string]$Edition, [string]$Directory) {
    $target = Get-CollectorTarget $Tag $Edition $Directory
    $name = 'AzerothAICompanion_Collector'
    $root = Join-Path $PSScriptRoot '..'
    $source = Join-Path $root "addon/$name"
    $toc = Get-Content -LiteralPath "$source/$name.toc"
    $bootstrap = Get-Content -LiteralPath "$source/Bootstrap.lua"
    $version = $Tag.Substring(1)
    if (($toc -cmatch '^## Version:').Count -ne 1 -or $toc -cnotcontains "## Version: $version" -or
        $bootstrap -cnotcontains ('A.collectorVersion = "' + $version + '"') -or
        ($bootstrap -match 'installedByCompanion') -or
        ($toc -cmatch '^## Interface:').Count -ne 1 -or $toc -cnotcontains '## Interface: 16001' -or
        ($toc -cmatch '^## AllowLoadGameType:').Count -ne 1 -or $toc -cnotcontains '## AllowLoadGameType: camelot') {
        throw 'Unexpected standalone Collector version or manifest.'
    }
    $toc = $toc -creplace '^## Interface: .*$', "## Interface: $($target.Interface)"
    $toc = $toc -creplace '^## AllowLoadGameType: .*$', "## AllowLoadGameType: $($target.Flavor)"
    $files = @($toc | Where-Object { $_ -and !$_.StartsWith('#') })
    if ($files -cnotcontains 'Bootstrap.lua' -or $files -cnotcontains 'CollectorCore.lua' -or
        $files -cnotcontains 'RetailCollectors.lua' -or ($files -cnotmatch '^(Lib/)?[A-Za-z0-9_]+\.lua$') -or
        ($files | Sort-Object -Unique).Count -ne $files.Count) { throw 'Invalid Collector file list.' }

    # Include only the TOC payload and license, never a recursive copy of the development tree.
    $zip = [IO.Compression.ZipFile]::Open($target.Path, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $writer = [IO.StreamWriter]::new($zip.CreateEntry("$name/$name.toc").Open())
        try { $writer.WriteLine(($toc -join "`n")) } finally { $writer.Dispose() }
        foreach ($file in $files + 'LICENSE') {
            $path = if ($file -ceq 'LICENSE') { "$root/LICENSE" } else { "$source/$file" }
            $item = Get-Item -LiteralPath $path
            if ($item.LinkTarget -or !$item.Length) { throw 'Invalid Collector source file.' }
            $null = [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $item.FullName, "$name/$file")
        }
    } finally { $zip.Dispose() }
    & "$PSScriptRoot/Test-PublicationPrivacy.ps1" -Path $target.Path
}

function Publish-CollectorPackage([string]$Tag, [string]$Edition, [string]$Directory,
    [string]$Project = $env:CURSEFORGE_PROJECT_ID, [string]$Token = $env:CURSEFORGE_API_TOKEN) {
    $target = Get-CollectorTarget $Tag $Edition $Directory
    if ($Project -cnotmatch '^[1-9][0-9]*\z' -or !$Token) {
        throw 'Configure CURSEFORGE_PROJECT_ID and CURSEFORGE_API_TOKEN.'
    }
    $file = Get-Item -LiteralPath $target.Path
    $api = 'https://wow.curseforge.com/api'
    $options = @{
        Headers = @{ 'X-Api-Token' = $Token }
        MaximumRedirection = 0
        MaximumRetryCount = 0
        TimeoutSec = 90
        ErrorAction = 'Stop'
    }
    $versions = Invoke-RestMethod @options -Uri "$api/game/wow/versions"
    $match = @($versions | Where-Object {
        $_.gameVersionTypeID -eq $target.TypeId -and $_.name -ceq $target.GameVersion
    })
    if ($match.Count -ne 1 -or $match[0].id -notmatch '^[1-9][0-9]*$') {
        throw "Expected one CurseForge version for $Edition $($target.GameVersion)."
    }
    $metadata = @{
        displayName = "AzerothAICompanion Collector $Tag ($Edition)"
        releaseType = $target.Channel
        gameVersions = @([int]$match[0].id)
        changelogType = 'text'
        changelog = "Standalone Collector for WoW $Edition $($target.GameVersion). Updated the exported Collector version to match AzerothAICompanion $Tag. Use /ai for setup instructions.`n`nAzerothAICompanion works with your existing ChatGPT account, including Free and Go. With ChatGPT Plus or Pro, more capable models can help the companion plan further ahead and suggest a better order for quests, travel and other goals. Usage limits vary by plan."
    }
    $form = @{ metadata = ($metadata | ConvertTo-Json -Compress); file = $file }
    $result = Invoke-RestMethod @options -Method Post -Uri "$api/projects/$project/upload-file" -Form $form
    if ($result.id -notmatch '^[1-9][0-9]*$') { throw 'No upload receipt. Check CurseForge before rerunning.' }
    return $result.id
}
