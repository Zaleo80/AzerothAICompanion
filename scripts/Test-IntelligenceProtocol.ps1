[CmdletBinding()]
param([string]$Executable, [string]$ExpectedSha256)
$ErrorActionPreference='Stop'
if (!$Executable) {
    $project=Join-Path $PSScriptRoot 'IntelligenceReference/IntelligenceReference.csproj'
    dotnet build $project -c Release
    if ($LASTEXITCODE) { throw 'Reference worker build failed.' }
    $target=dotnet msbuild $project -nologo -p:Configuration=Release -getProperty:TargetPath
    if ($LASTEXITCODE) { throw 'Reference output unavailable.' }
    $Executable=[IO.Path]::ChangeExtension($target,'.exe')
} elseif (!$ExpectedSha256 -or (Get-FileHash -LiteralPath $Executable -Algorithm SHA256).Hash -ne $ExpectedSha256) {
    throw 'Expected a trusted worker digest.'
}

function Invoke-SyntheticFrame([string]$Frame,[switch]$Reject) {
    $info=[Diagnostics.ProcessStartInfo]::new($Executable)
    $info.UseShellExecute=$false
    $info.CreateNoWindow=$true
    $info.RedirectStandardInput=$true
    $info.RedirectStandardOutput=$true
    $info.RedirectStandardError=$true
    $worker=[Diagnostics.Process]::Start($info)
    try {
        $stdout=$worker.StandardOutput.ReadToEndAsync()
        $worker.StandardInput.Write($Frame + [char]10)
        $worker.StandardInput.Close()
        if (!$worker.WaitForExit(15000)) { throw 'Worker timed out.' }
        $reply=$stdout.GetAwaiter().GetResult()
        if ($Reject) {
            if (!$worker.ExitCode -or $reply) { throw 'Worker accepted a malformed request.' }
            return
        }
        if ($worker.ExitCode -or $reply -cnotmatch '\A[^\r\n]+\n\z' -or
            [Text.Encoding]::UTF8.GetByteCount($reply) -gt 524289) { throw 'Invalid worker response.' }
        return $reply | ConvertFrom-Json
    } finally {
        if (!$worker.HasExited) { $worker.Kill($true) }
        $worker.Dispose()
    }
}

$spec=@{Version=1;Id=[guid]::NewGuid();Task='chat';Paths=$true;Native=$false;Maps=$true;
    Sender=$false;Retail=$false;Repair=$false;Routine=$false;Steps=5;Delta=$false}
$tools=@{chat='lookup,strategy,session';advice='lookup,strategy';setup='goals';
    navigation='lookup';bank='lookup';bankChat='lookup'}
foreach ($task in $tools.Keys) {
    $spec.Task=$task
    $spec.Id=[guid]::NewGuid()
    $plan=Invoke-SyntheticFrame ($spec | ConvertTo-Json -Compress)
    if ($plan.Version -ne 1 -or $plan.Id -ne $spec.Id -or $plan.Task -cne $task -or
        ($plan.Tools -join ',') -cne $tools[$task] -or $plan.Instructions -notmatch 'EULA' -or
        $plan.Instructions -notmatch 'cheating' -or $plan.Instructions -notmatch 'exploiting bugs') {
        throw "Unexpected $task capability or missing game policy."
    }
}
$spec.Task='advice'
$spec.Delta=$true
$plan=Invoke-SyntheticFrame ($spec | ConvertTo-Json -Compress)
if ($plan.Instructions -or !$plan.Step -or !$plan.Journey) { throw 'Invalid advice delta.' }
$spec.Delta=$false
$spec.Task='rank'
$spec.Steps=1
$spec.Paths=$false
$spec.Maps=$false
$spec.Alternatives=@(@(@{Weight=2500;Value=7000}),@(@{Weight=5000;Value=9000}))
$plan=Invoke-SyntheticFrame ($spec | ConvertTo-Json -Depth 6 -Compress)
if (($plan.Order | Sort-Object) -join ',' -ne '0,1' -or $plan.Tools.Count) { throw 'Invalid ranking.' }
$spec.Version=2
Invoke-SyntheticFrame ($spec | ConvertTo-Json -Depth 6 -Compress) -Reject
Invoke-SyntheticFrame '{}' -Reject
Invoke-SyntheticFrame "null`nnull" -Reject
Write-Output 'Synthetic protocol checks passed.'
