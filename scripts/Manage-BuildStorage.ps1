[CmdletBinding()]
param([Parameter(Mandatory)][string]$BuildRoot,[Parameter(Mandatory)][string]$Workspace,
      [long]$LimitBytes=21474836480,[long]$ReserveBytes=0,[switch]$AllowSdkCleanup,
      [string]$OutputPaths,[string]$ProjectDirectory)
$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'BuildStorage.ps1')
if ($OutputPaths) {
    foreach ($path in $OutputPaths.Split('|',[StringSplitOptions]::RemoveEmptyEntries)) {
        $absolute=[IO.Path]::GetFullPath($path,$ProjectDirectory)
        if (!(Test-PathWithin $absolute $BuildRoot)) { throw "Build output must stay inside managed storage: $absolute. Remove legacy output overrides." }
    }
}
$null=Invoke-BuildStoragePolicy -BuildRoot $BuildRoot -Workspace $Workspace -LimitBytes $LimitBytes -ReserveBytes $ReserveBytes -AllowSdkCleanup:$AllowSdkCleanup
