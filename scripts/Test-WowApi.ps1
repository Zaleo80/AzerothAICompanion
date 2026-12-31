#requires -Version 7.0
[CmdletBinding()]
param([ValidateSet('Forever','Retail')][string[]]$Edition = @('Forever','Retail'))
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'BuildStorage.ps1')
$paths = Get-BuildStoragePaths
$null = Invoke-BuildStoragePolicy $paths.Root $paths.Workspace -ReserveBytes 512MB
$cache = Join-Path $paths.Root 'wow-api'
Assert-NoStorageLinks $cache
$null = New-Item -ItemType Directory -Path $cache -Force
$run = Join-Path $cache ([guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $run

function Get-CheckedArchive([string]$Url, [string]$Digest, [string]$Folder) {
    $archive = Join-Path $cache ($Url.Split('/')[-1])
    Assert-NoStorageLinks $archive
    if (!(Test-Path -LiteralPath $archive)) {
        $download = Join-Path $run "$Folder.zip"
        Invoke-WebRequest -Uri $Url -OutFile $download
        if ((Get-FileHash -LiteralPath $download).Hash -ne $Digest) { throw "Invalid download for $Folder." }
        Move-Item -LiteralPath $download -Destination $archive
    }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $Digest) { throw "Invalid cached archive at $archive." }
    return $archive
}

function Invoke-CollectorCheck([string]$Label, [string[]]$Libraries, [string[]]$Ignore) {
    Write-Output "Checking $Label"
    $config = Join-Path $run "$Label.json"
    @{
        'runtime.version' = 'Lua 5.1'
        'workspace.library' = $Libraries + @("$PSScriptRoot/WowApi/Shared")
        'workspace.maxPreload' = 10000
        'workspace.ignoreDir' = $Ignore
        'diagnostics.globals' = @('AzerothAICompanionDB', 'AzerothAICompanionExport')
    } | ConvertTo-Json | Set-Content -LiteralPath $config

    $log = Join-Path $run "$Label-log"
    & "$run/luals/bin/lua-language-server.exe" --check="$source" --checklevel=Warning --check_format=json --configpath="$config" --logpath="$log"
    $exitCode = $LASTEXITCODE
    $report = Get-Content -LiteralPath "$log/check.json" -Raw | ConvertFrom-Json -AsHashtable
    foreach ($file in $report.Keys) {
        foreach ($issue in $report[$file]) {
            Write-Output ("{0}:{1}:{2} [{3}] {4}" -f (Split-Path $file -Leaf), ($issue.range.start.line+1), ($issue.range.start.character+1), $issue.code, $issue.message)
        }
    }
    if ($exitCode -ne 0 -or $report.Count) { throw "$Label collector WoW API check failed." }
}

. "$PSScriptRoot/WowApi/Build-Library.ps1"
$profiles = @{
    Forever = @{
        Build = '1.60.1.71619'
        Revision = '2b3f09328bec9bc7ccc08aa3a15090d0307d86ac'
        Digest = '004EE72D9581E5F9E15724639DD522486BF3B4136D778FEDBFC14C3BDA103D9C'
        Exclude = @('RetailCollectors.lua')
    }
    Retail = @{
        Build = '12.1.7.71586'
        Revision = '1b7e7107d1f403ecbffa334516e711861f8eb15e'
        Digest = 'AD6D4EEB5CAE8EFBA54E423935B518970D030260EDB9DD9AA282D273B059FD1F'
        Exclude = @()
    }
}
try {
    $archive = Get-CheckedArchive 'https://github.com/Ketho/vscode-wow-api/releases/download/0.22.3/wow-api-0.22.3.vsix' '23291e63941bdf1aec292401eeba6e384842916f56a71b4d799a4dc7bf823fdc' 'ketho'
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, "$run/ketho")
    $archive = Get-CheckedArchive 'https://github.com/LuaLS/lua-language-server/releases/download/3.19.4/lua-language-server-3.19.4-win32-x64.zip' '2e4c5e5bf7c0efc88af194c16e5defe2bda684ed9c26bdcdfeb8408ca889e95c' 'luals'
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, "$run/luals")
    $source = (Resolve-Path "$PSScriptRoot/../addon/AzerothAICompanion_Collector").Path
    foreach ($game in ($Edition | Select-Object -Unique)) {
        $profile = $profiles[$game]
        $label = "$game-$($profile.Build)"
        $url = "https://codeload.github.com/Gethe/wow-ui-source/zip/$($profile.Revision)"
        $archive = Get-CheckedArchive $url $profile.Digest $label
        $meta = (New-Item -ItemType Directory -Path "$run/$label").FullName
        $ignore = @('Lib/LibDeflate.lua') + $profile.Exclude
        $files = Get-ChildItem -LiteralPath $source -Filter '*.lua' -File -Recurse | Where-Object {
            [IO.Path]::GetRelativePath($source, $_.FullName).Replace('\','/') -notin $ignore
        }
        if ($game -eq 'Retail' -and 'RetailCollectors.lua' -notin $files.Name) { throw 'Missing Retail adapter.' }
        $code = (Get-Content -LiteralPath $files.FullName -Raw) -join "`n"
        New-ApiLibrary $archive $profile.Revision $code "$meta/api.lua"
        Invoke-CollectorCheck $label @("$run/ketho/extension/Annotations/Core/Lua", "$PSScriptRoot/WowApi/Contracts", $meta) $ignore
        if ($game -eq 'Retail') {
            Invoke-CollectorCheck 'Retail-Ketho' @("$run/ketho/extension/Annotations", "$PSScriptRoot/WowApi/Ketho") $ignore
        }
    }
} finally {
    if ((Test-PathWithin $run $cache) -and (Test-Path -LiteralPath $run)) {
        Assert-NoStorageLinks $run
        Remove-Item -LiteralPath $run -Recurse -Force
    }
}
