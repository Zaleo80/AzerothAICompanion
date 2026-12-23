#Requires -Version 7.4
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Destination)

$ErrorActionPreference = 'Stop'
# Fetch metadata and a single, bounded private artifact. Do not fetch logs or private source.
$repository = 'Zaleo80/AzerothAICompanion-Intelligence'
$endpoint = "repos/$repository/actions"
$result = gh api "$endpoint/workflows/tagged-release.yml/runs?branch=main&event=push&per_page=1" | ConvertFrom-Json
if ($LASTEXITCODE) { throw 'Cannot read the private workflow. Check Actions read access.' }
$run = $result.workflow_runs | Select-Object -First 1
if (!$run -or $run.head_repository.full_name -ne $repository -or $run.head_branch -cne 'main' -or
    $run.event -ne 'push' -or $run.head_sha -cnotmatch '^[a-f0-9]{40}$' -or
    $run.status -ne 'completed' -or $run.conclusion -ne 'success') {
    throw 'The latest private main build must finish successfully. No older artifact will be used.'
}
$artifacts = gh api "$endpoint/runs/$($run.id)/artifacts" | ConvertFrom-Json
if ($LASTEXITCODE) { throw 'Cannot list private build artifacts.' }
$matchesFound = @($artifacts.artifacts | Where-Object name -CEQ 'worker-main')
if ($matchesFound.Count -ne 1) { throw 'Expected exactly one worker from this run.' }
$artifact = $matchesFound[0]
if ($artifact.expired -or $artifact.size_in_bytes -gt 32MB -or $artifact.digest -notmatch '^sha256:[a-f0-9]{64}$') {
    throw 'Worker artifact expired or invalid. Rebuild the private main branch.'
}
$archive = "$Destination.zip"
if ((Test-Path -LiteralPath $archive) -or (Test-Path -LiteralPath $Destination)) { throw 'Expected an empty staging location.' }
try {
    gh api "$endpoint/artifacts/$($artifact.id)/zip" > $archive
    if ($LASTEXITCODE -or (Get-Item $archive).Length -ne $artifact.size_in_bytes -or
        "sha256:$((Get-FileHash $archive).Hash)" -ne $artifact.digest) { throw 'Worker archive verification failed.' }
    $zip = [IO.Compression.ZipFile]::OpenRead($archive)
    try {
        $entry = $zip.GetEntry('Intelligence.exe')
        if ($zip.Entries.Count -ne 1 -or !$entry -or $entry.Length -le 0 -or $entry.Length -gt 32MB) {
            throw 'Unexpected worker package contents.'
        }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $Destination, $false)
    } finally { $zip.Dispose() }
} finally { [IO.File]::Delete($archive) }
(Get-FileHash $Destination).Hash
