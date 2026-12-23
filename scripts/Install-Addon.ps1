[CmdletBinding()]
param([Parameter(Mandatory)][string]$GameDirectory,[string]$Executable)
$ErrorActionPreference = 'Stop'
if (!$Executable) {
    . (Join-Path $PSScriptRoot 'BuildStorage.ps1')
    $Executable=Join-Path (Get-BuildStoragePaths).Portable 'AzerothAICompanion.exe'
}
if (!(Test-Path -LiteralPath $Executable)) { throw 'Publish AzerothAICompanion.exe first, or install from its Settings window.' }
# Invoking this command explicitly consents to the backed-up addon update.
$process = Start-Process -FilePath $Executable -ArgumentList @('--install-addon', ('"' + $GameDirectory + '"')) -WindowStyle Hidden -Wait -PassThru
if ($process.ExitCode -ne 0) { throw 'Addon installation failed. Use the application Settings window for details.' }
