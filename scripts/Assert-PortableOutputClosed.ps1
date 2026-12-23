function Assert-PortableOutputClosed {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Executable)
    $target = [IO.Path]::GetFullPath($Executable)
    if (!(Test-Path -LiteralPath $target)) { return }
    foreach ($process in @(Get-Process -Name AzerothAICompanion,AIAssistant -ErrorAction SilentlyContinue)) {
        if ($process.Path -and [string]::Equals([IO.Path]::GetFullPath($process.Path), $target, [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Close the AzerothAICompanion window before updating this executable. Open single-file bundles must never be renamed or replaced.'
        }
    }
    try {
        $probe = [IO.File]::Open($target, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
        $probe.Dispose()
    } catch {
        throw 'The portable executable is in use. Close AzerothAICompanion before updating it.'
    }
}
