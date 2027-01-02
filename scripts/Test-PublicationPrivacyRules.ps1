# Run with PowerShell 7. Use only synthetic identities and temporary files.
$ErrorActionPreference='Stop'
$scan=Join-Path $PSScriptRoot 'Test-PublicationPrivacy.ps1'
$root=[IO.Directory]::CreateTempSubdirectory('publication-check-').FullName
$list=Join-Path $root 'terms.txt'
$sample=Join-Path $root 'sample.txt'
function Assert-Blocked([string]$File) {
    try { & $scan -Path $File -PrivateList $list }
    catch {
        if ($_.Exception.Message -notlike 'Publication blocked*' -or $_.Exception.Message -match 'Samplehero') { throw }
        return
    }
    throw 'A synthetic privacy violation was accepted.'
}
try {
    'Samplehero' | Set-Content $list
    foreach ($name in 'AzerothAICompanion_Collector.lua','AzerothAICompanion.lua','AIAssistant.lua') {
        $export = Join-Path $root $name
        'fixture' | Set-Content $export
        Assert-Blocked $export
    }
    'Public text and user@example.org' | Set-Content $sample
    & $scan -Path $sample -PrivateList $list
    foreach ($value in @(
        (' ' * 131070 + 'sAMPLEhero'),
        ('Teststraat' + ' 123'),
        ('tester' + '@private.invalid'),
        ('C:' + '\Users\Example\file'),
        ('Player-' + '1234-ABC12345')
    )) {
        Set-Content $sample $value
        Assert-Blocked $sample
    }
    $named=Join-Path $root 'Samplehero.txt'
    'Public text' | Set-Content $named
    Assert-Blocked $named
    $db=Join-Path $root 'export.db'
    'Public text' | Set-Content $db
    Assert-Blocked $db
    [IO.File]::WriteAllBytes($sample,[Text.Encoding]::Unicode.GetBytes('Samplehero'))
    Assert-Blocked $sample
    $inner=Join-Path $root 'inner.zip'
    $outer=Join-Path $root 'outer.zip'
    Compress-Archive -LiteralPath $sample -DestinationPath $inner
    Compress-Archive -LiteralPath $inner -DestinationPath $outer
    Assert-Blocked $outer
    # Check the reason so invalid synthetic PE bytes cannot make these tests pass.
    foreach ($value in @('D:\build\work\symbols', 'github.com/sample-owner', 'xSamplehero42',
                         ('tester' + '@private.invalid'), 'worker.pdb')) {
        foreach ($encoding in [Text.Encoding]::UTF8,[Text.Encoding]::Unicode) {
            [IO.File]::WriteAllBytes($sample,([byte[]]@(0) + $encoding.GetBytes($value)))
            try { & $scan -IntelligencePath $sample -PrivateList $list }
            catch {
                if ($_.Exception.Message -ne 'Publication blocked by private content in the native worker.') { throw }
                continue
            }
            throw 'A synthetic native worker disclosure was accepted.'
        }
    }
    # A runtime identifier copied into a different image grants no exemption.
    'Variable' | Set-Content $list
    [IO.File]::WriteAllText($sample,(' ' * 1354006 + 'RhNewVariableSizeObject'))
    try { & $scan -IntelligencePath $sample -PrivateList $list }
    catch {
        if ($_.Exception.Message -ne 'Publication blocked by private content in the native worker.') { throw }
        $copyBlocked=$true
    }
    if (!$copyBlocked) { throw 'A copied runtime identifier was accepted.' }
    'Samplehero' | Set-Content $list
    try { & $scan -IntelligencePath $sample -PrivateList (Join-Path $root 'missing.txt') }
    catch {
        if ($_.Exception.Message -ne 'Private publication list missing or empty.') { throw }
        $missingBlocked=$true
    }
    if (!$missingBlocked) { throw 'A native worker was accepted without private terms.' }
    $image=[byte[]]::new(512)
    # DOS header, PE signature and PE32+ optional header with 16 data directories.
    $image[0]=77; $image[1]=90; $image[60]=64
    $image[64]=80; $image[65]=69; $image[68]=100; $image[69]=134
    $image[84]=240; $image[88]=11; $image[89]=2; $image[196]=16
    [IO.File]::WriteAllBytes($sample,$image)
    & $scan -IntelligencePath $sample -PrivateList $list
    # One section at RVA 4096 and file offset 384, holding a CodeView entry.
    $image[70]=1; $image[336]=128; $image[341]=16
    $image[344]=128; $image[348]=128; $image[349]=1
    $image[249]=16; $image[252]=28; $image[396]=2
    [IO.File]::WriteAllBytes($sample,$image)
    try { & $scan -IntelligencePath $sample -PrivateList $list }
    catch {
        if ($_.Exception.Message -ne 'Publication blocked by managed or debug metadata in the native worker.') { throw }
        $debugBlocked=$true
    }
    if (!$debugBlocked) { throw 'A debug directory was accepted.' }
    Write-Output 'Publication privacy tests passed.'
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}
