[CmdletBinding()]
param(
    [string[]]$Path,
    [string]$IntelligencePath,
    [switch]$PrePush,
    [string]$AssemblyDirectory,
    [string]$PrivateList = (Join-Path $env:LOCALAPPDATA 'AzerothAICompanion/publication-private.txt')
)
$ErrorActionPreference='Stop'
if (!$PSBoundParameters.ContainsKey('PrivateList') -and !(Test-Path -LiteralPath $PrivateList)) {
    $PrivateList = Join-Path $env:LOCALAPPDATA 'AIAssist/publication-private.txt'
}
$terms = @()
if (Test-Path -LiteralPath $PrivateList) {
    $terms = @(Get-Content -LiteralPath $PrivateList -Encoding utf8 | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}
if (($PrePush -or $IntelligencePath) -and !$terms.Count) { throw 'Private publication list missing or empty.' }
if (!$terms.Count) { Write-Warning 'Only general publication rules are active. No private list was found.' }

# Match whole names, including within filenames, but allow longer public handles.
$patterns = foreach ($term in $terms) {
    if ($term.Length -gt 256) { throw 'Private list entries must be at most 256 characters.' }
    $literal = [regex]::Escape($term)
    "(?<![\p{L}\d])$literal(?![\p{L}\d])"
    # Also inspect UTF-16LE literals embedded in binary files.
    [regex]::Escape([Text.Encoding]::Latin1.GetString([Text.Encoding]::Unicode.GetBytes($term))) + '(?![a-z0-9]\x00)'
}
$options = [Text.RegularExpressions.RegexOptions]'IgnoreCase,CultureInvariant,Compiled'
$private = if ($patterns) { [regex]::new(($patterns -join '|'),$options) }
$general = [regex]::new((
    '[a-z]:[\\/]+Users[\\/]+[^\\/\s]+' +
    '|/home/[\w.-]+/|(?<![\w.])/Users/[\w.-]+/' +
    '|\bPlayer-(?!101-AAABBBCC\b|0000-00000001\b)\d{1,6}-[a-f0-9]{8,16}\b' +
    '|\b[\w.+-]{1,64}@(?!example\.(com|org|net)\b|users\.noreply\.github\.com\b)[\w.-]+\.[a-z]{2,}\b' +
    '|\b\p{L}{2,}(?:straat|laan|plein|weg|gracht|kade|dreef)\s+\d{1,5}[a-z]?\b'
),$options)

function Assert-PublicName([string]$Name) {
    if (($private -and $private.IsMatch($Name)) -or $general.IsMatch($Name) -or
        ($Name -match '(^|[\\/])Data([\\/]|$)' -and $Name -notmatch '^shortest-path-forever-[0-9a-f]{40}/Data/(\w+\.lua)?$') -or
        $Name -match '(^|[\\/])(\.git|SavedVariables|codex-auth|__pycache__|\.env(\..*)?|Settings\.json|publication-private\.txt|(?:AzerothAICompanion(?:_Collector)?|AIAssistant)\.lua)([\\/]|$)|\.(db|sqlite3?|log|pyc|pdb|user|pem|pfx)(-wal|-shm)?$') {
        throw 'Publication blocked by a private filename or directory.'
    }
}

function Assert-PublicStream([IO.Stream]$Stream,[string]$Name,[int]$Depth=0,[bool]$Upstream=$false) {
    Assert-PublicName $Name
    $Upstream = $Upstream -or $Name -match '^(vendor|upstream)/'
    if ($Name -match '\.zip$') {
        if ($Depth -ge 5) { throw 'Too many nested archives.' }
        $zip=[IO.Compression.ZipArchive]::new($Stream,[IO.Compression.ZipArchiveMode]::Read,$true)
        try {
            foreach ($entry in $zip.Entries) {
                if ($entry.Length -gt 512MB) { throw 'Archive member exceeds privacy scan limit.' }
                $member=$entry.Open()
                try { Assert-PublicStream $member $entry.FullName ($Depth+1) $Upstream }
                finally { $member.Dispose() }
            }
        } finally { $zip.Dispose() }
        return
    }
    # Keep upstream attribution intact. Personal terms still apply to every file.
    $checkGeneral = $Name -notmatch '^(vendor|upstream)/|(^|/)(LICENSE|NOTICE|OFL|THIRD.PARTY)|\.(exe|ttf|ico|png|jpg|webp)$' -and !$Upstream
    $reader=[IO.StreamReader]::new($Stream,[Text.Encoding]::UTF8,$true,8192,$true)
    try {
        $tail=''
        while (($length=$reader.ReadBlock($buffer,0,$buffer.Length)) -gt 0) {
            $chunk=$tail+[string]::new($buffer,0,$length)
            if (($private -and $private.IsMatch($chunk)) -or ($checkGeneral -and $general.IsMatch($chunk))) {
                throw "Publication blocked by private content in $Name."
            }
            $tail=$chunk.Substring([Math]::Max(0,$chunk.Length-1024))
        }
    } finally { $reader.Dispose() }
}

function Assert-PublicItem([IO.FileSystemInfo]$Item,[string]$Name) {
    Assert-PublicName $Name
    if ($Item.LinkTarget) { throw 'Cannot scan linked publication items.' }
    if ($Item.PSIsContainer) {
        foreach ($child in (Get-ChildItem -LiteralPath $Item.FullName -Force)) {
            Assert-PublicItem $child "$Name/$($child.Name)"
        }
    } else {
        $stream=$Item.OpenRead()
        try { Assert-PublicStream $stream $Name }
        finally { $stream.Dispose() }
    }
}

if ($IntelligencePath) {
    $nativeTerms=$terms
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot '../.git')) {
        # Public attribution is allowed in the host, but keep the owner out of the worker.
        $origin=git -C $PSScriptRoot config --default '' --get remote.origin.url
        if ($origin -match 'github\.com[:/]([a-z0-9-]+)/') { $nativeTerms += $Matches[1] }
        $author=git -C $PSScriptRoot config --default '' --get user.email
        if ($author -match '^(\d+)\+([^@]+)@users\.noreply\.github\.com$') { $nativeTerms += $Matches[1],$Matches[2] }
    }
    # Inspect the uncompressed worker before it becomes a managed resource.
    $item=Get-Item -LiteralPath $IntelligencePath -Force
    if ($item.LinkTarget -or $item.PSIsContainer -or $item.Length -gt 32MB) {
        throw 'Invalid native worker input for publication.'
    }
    $bytes=[IO.File]::ReadAllBytes($item.FullName)
    # Reviewed .NET runtime identifiers in the published 0.10.1 image only.
    # Offsets refer to the UTF-8 decoded string, never to either wide view.
    $runtimeSymbols=@{}
    if ([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)) -eq
        '21F465178B0CA619BE49BDFDCED47C87E6433CF8E7BA3DEA7C1E0CE8BC3F79DD') {
        $runtimeSymbols=@{
            1339774='InitializeOpenStaticThunk'
            1354006='RhNewVariableSizeObject'
            1377840='GetSizeofEEType'
            1515176='IsSizeOptimized'
            1884918='SIZEOF'
        }
    }
    # Native runtime symbol names can contain @ and long dotted identifiers.
    $identity=[regex]::new((
        'github(?:usercontent)?\.com|[a-z]:[\\/][^\\/\s\0]+[\\/]|/(users|home)/|\.pdb\b' +
        '|[\w.+-]{1,64}@(?:[a-z0-9-]{1,63}\.){1,8}[a-z]{2,12}(?![\w.])'
    ), $options)
    # Wide strings can begin at either byte alignment in a PE image.
    foreach ($offset in -1,0,1) {
        $text=if ($offset -lt 0) { [Text.Encoding]::UTF8.GetString($bytes) }
              else { [Text.Encoding]::Unicode.GetString($bytes,$offset,$bytes.Length-$offset) }
        if ($identity.IsMatch($text)) {
            throw 'Publication blocked by private content in the native worker.'
        }
        # Native length prefixes and adjacent strings need not be word boundaries.
        foreach ($term in $nativeTerms) {
            $start=0
            while (($hit=$text.IndexOf($term,$start,[StringComparison]::OrdinalIgnoreCase)) -ge 0) {
                $reviewed=$false
                if ($offset -eq -1) {
                    foreach ($index in $runtimeSymbols.Keys) {
                        $symbol=$runtimeSymbols[$index]
                        if ($hit -gt $index -and $hit+$term.Length -lt $index+$symbol.Length -and
                            $text.Substring($index,$symbol.Length) -ceq $symbol) {
                            $reviewed=$true
                            break
                        }
                    }
                }
                if (!$reviewed) { throw 'Publication blocked by private content in the native worker.' }
                $start=$hit+1
            }
        }
    }
    $pe=[Reflection.PortableExecutable.PEReader]::new([IO.MemoryStream]::new($bytes))
    try {
        # MSVC also uses this directory for COFF groups (13) and extended
        # DLL characteristics (20). Neither is a symbol record.
        $entries=$pe.ReadDebugDirectory()
        if (!$pe.PEHeaders.PEHeader -or $pe.HasMetadata -or
            $pe.PEHeaders.PEHeader.DebugTableDirectory.Size -ne 28*$entries.Length -or
            ($entries | Where-Object { [int]$_.Type -notin 13,20 })) {
            throw 'Publication blocked by managed or debug metadata in the native worker.'
        }
    } finally { $pe.Dispose() }
}
$buffer=[char[]]::new(131072)
foreach ($file in $Path) {
    $item=Get-Item -LiteralPath $file -Force
    Assert-PublicItem $item $item.Name
}
# The single-file bundle compresses both assemblies and their embedded portable PDBs.
if ($AssemblyDirectory) {
    foreach ($assembly in 'AzerothAICompanion.dll','AzerothAICompanion.Core.dll') {
        $pe=[Reflection.PortableExecutable.PEReader]::new([IO.File]::OpenRead((Join-Path $AssemblyDirectory $assembly)))
        try {
            $entries=@($pe.ReadDebugDirectory() | Where-Object Type -eq EmbeddedPortablePdb)
            if ($entries.Count -ne 1) { throw 'Expected one embedded debug directory.' }
            $provider=$pe.ReadEmbeddedPortablePdbDebugDirectoryData($entries[0])
            try {
                $metadata=$provider.GetMetadataReader()
                foreach ($handle in $metadata.Documents) {
                    $document=$metadata.GetString($metadata.GetDocument($handle).Name)
                    if ($document -notmatch '^/_/(src|build)/' -or ($private -and $private.IsMatch($document))) {
                        throw 'Publication blocked by an unmapped or private debug path.'
                    }
                }
            } finally { $provider.Dispose() }
        } finally { $pe.Dispose() }
    }
}
if (!$Path -and !$PrePush -and !$AssemblyDirectory -and !$IntelligencePath) { throw 'Specify publication files or directories with -Path.' }

# Inspect committed objects, including intermediate revisions hidden by later edits.
if ($PrePush) {
    $seen = @{}
    foreach ($update in ([Console]::In.ReadToEnd() -split "\r?\n")) {
        if (!$update) { continue }
        $ref,$tip,$destination,$base = $update.Split(' ')
        if ($tip -match '^0+$') { continue }
        Assert-PublicName $destination
        if ($tip -notmatch '^[0-9a-f]{40}$' -or $base -notmatch '^[0-9a-f]{40}$') { throw 'Invalid push input.' }
        $range = if ($base -match '^0+$') { $tip } else { "$base..$tip" }
        $commits = @(git rev-list $range)
        if ($LASTEXITCODE) { throw 'Unable to enumerate outgoing history.' }
        foreach ($revision in @($tip)+$commits) {
            if ($seen[$revision]) { continue }
            $seen[$revision]=$true
            $metadata = git cat-file -p $revision | Out-String
            if ($LASTEXITCODE -or $private.IsMatch($metadata) -or $general.IsMatch($metadata)) {
                throw 'Publication blocked by commit or tag metadata.'
            }
            if ($revision -notin $commits) { continue }
            $changes = git -c core.quotePath=false diff-tree --root -m -r --no-renames --no-commit-id --no-abbrev --diff-filter=AMT $revision
            if ($LASTEXITCODE) { throw 'Unable to enumerate outgoing files.' }
            foreach ($change in $changes) {
                if ($change -notmatch '^:\d+ 100\d+ [a-f0-9]+ ([a-f0-9]+) [AMT]\t([^"].*)$') {
                    throw 'Unsupported outgoing file type or filename.'
                }
                $blob=$Matches[1]
                $name=$Matches[2]
                Assert-PublicName $name
                $info=[Diagnostics.ProcessStartInfo]::new('git')
                $info.RedirectStandardOutput=$true
                foreach ($arg in @('cat-file','--filters',"--path=$name",$blob)) { $info.ArgumentList.Add($arg) }
                $process=[Diagnostics.Process]::Start($info)
                try {
                    Assert-PublicStream $process.StandardOutput.BaseStream $name
                    $process.WaitForExit()
                    if ($process.ExitCode) { throw 'Unable to scan outgoing object.' }
                } finally {
                    $process.StandardOutput.Dispose()
                    $process.Dispose()
                }
            }
        }
    }
}
