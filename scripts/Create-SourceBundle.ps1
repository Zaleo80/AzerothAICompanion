[CmdletBinding()]
param([Parameter(Mandatory)][string]$OutputPath)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$pin='06c540a994c72d355e9caf27f7054fb67c7e37fa'
$source=Join-Path $root 'artifacts/spf-source-06c540a/source.zip'
if(!(Test-Path -LiteralPath $source)) {throw 'Prepare the pinned Shortest Path Forever source archive before distributing.'}
if((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne 'AE2666CD939426D79E203F2CB95FBDBBA221B4F26A9D6A8889A8D02559A08B68'){throw 'Upstream corresponding source checksum mismatch.'}
$OutputPath=[IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Path (Split-Path $OutputPath -Parent) -Force | Out-Null
$pending=$OutputPath + ".pending.zip"
$file=[IO.File]::Open($pending,[IO.FileMode]::CreateNew)
try {
    $zip=[IO.Compression.ZipArchive]::new($file,[IO.Compression.ZipArchiveMode]::Create)
    function Add-SourceMember([string]$Path,[string]$Name,[IO.Compression.CompressionLevel]$Compression) {
        $member=$zip.CreateEntry($Name,$Compression)
        # Set stable wrapper metadata before opening the member for writing.
        $member.LastWriteTime=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
        $input=[IO.File]::OpenRead($Path)
        try { $output=$member.Open(); try { $input.CopyTo($output) } finally { $output.Dispose() } }
        finally { $input.Dispose() }
    }
    try {
        $files=@('AzerothAICompanion.sln','Directory.Build.props','Directory.Build.targets','global.json','README.md','LICENSE','THIRD-PARTY-NOTICES.md','.editorconfig','.gitattributes','.gitignore','AGENTS.md','CLAUDE.md','CONTRIBUTING.md') | ForEach-Object {Get-Item -LiteralPath (Join-Path $root $_)}
        foreach($directory in @('src','tests','scripts','addon','docs','vendor')) {
            $files+=Get-ChildItem -LiteralPath (Join-Path $root $directory) -File -Recurse |
                Where-Object { $_.FullName.Substring($root.Length) -notmatch '[\\/](bin[^\\/]*|obj|__pycache__|TestResults|Data|artifacts|node_modules)[\\/]' -and $_.Extension -notin @('.exe','.dll','.pdb','.db','.sqlite','.log','.user','.pyc') -and ($_.FullName -notmatch '[\\/]vendor[\\/]codex[\\/]' -or $_.Name -in @('LICENSE.txt','NOTICE.txt')) }
        }
        foreach($entry in ($files | Sort-Object FullName)) {
            $relative=[IO.Path]::GetRelativePath($root,$entry.FullName).Replace('\','/')
            Add-SourceMember $entry.FullName $relative ([IO.Compression.CompressionLevel]::Optimal)
        }
        # Nested upstream bytes and their original source metadata remain unchanged.
        Add-SourceMember $source "upstream/shortest-path-forever-$pin.zip" ([IO.Compression.CompressionLevel]::NoCompression)
    } finally {$zip.Dispose();$file.Dispose()}
    & (Join-Path $PSScriptRoot 'Test-PublicationPrivacy.ps1') -Path $pending
    [IO.File]::Move($pending,$OutputPath)
} finally {
    $file.Dispose()
    if (Test-Path -LiteralPath $pending) { Remove-Item -LiteralPath $pending }
}
Write-Output "Created GPL corresponding-source bundle: $OutputPath"
