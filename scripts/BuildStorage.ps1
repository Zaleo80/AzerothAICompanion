# Shared development-only storage policy. No player installation is ever swept.
function Save-ReleaseSource([string]$Source,[string]$Evidence) {
    New-Item -ItemType Directory -Path $Evidence -Force | Out-Null
    $hash=(Get-FileHash -LiteralPath $Source -Algorithm SHA256).Hash.ToLowerInvariant()
    $destination=Join-Path $Evidence (([IO.Path]::GetFileNameWithoutExtension($Source))+'-'+$hash+'.zip')
    if (!(Test-Path -LiteralPath $destination)) { Copy-Item -LiteralPath $Source -Destination $destination }
}

function Save-PreviousPortablePackage([string]$OutputDirectory,[string]$Workspace,[string]$Evidence) {
    $previous=Join-Path $OutputDirectory 'previous'
    $marker=Join-Path $previous 'managed-release.json'
    $packagePattern='^((?:AzerothAICompanion|AIAssistant)\.exe(\.sha256)?|(?:AzerothAICompanion|AIAssistant)-[\w.-]+-source\.zip|LICENSE|THIRD-PARTY-NOTICES\.md)$'
    Assert-NoStorageLinks $previous
    if (Test-Path -LiteralPath $previous) {
        if (!(Test-Path -LiteralPath $marker)) { throw 'Refusing to overwrite an unmanaged previous release directory.' }
        $record=Get-Content -Raw -LiteralPath $marker | ConvertFrom-Json
        if ($record.schema -ne 1 -or $record.workspace -ne $Workspace) { throw 'Previous release belongs to another workspace.' }
        Assert-PortableOutputClosed -Executable (Join-Path $previous 'AzerothAICompanion.exe')
        Assert-PortableOutputClosed -Executable (Join-Path $previous 'AIAssistant.exe')
        foreach ($name in $record.files) {
            if ($name -notmatch $packagePattern) { throw 'Invalid previous package manifest.' }
            $old=Join-Path $previous $name
            Assert-NoStorageLinks $old
            if (Test-Path -LiteralPath $old) {
                if ($name -like '*-source.zip') { Save-ReleaseSource $old $Evidence }
                Remove-Item -LiteralPath $old -Force
            }
        }
    }
    if ((Test-Path -LiteralPath (Join-Path $OutputDirectory 'AzerothAICompanion.exe')) -or
        (Test-Path -LiteralPath (Join-Path $OutputDirectory 'AIAssistant.exe'))) {
        New-Item -ItemType Directory -Path $previous -Force | Out-Null
        $package=@(Get-ChildItem -LiteralPath $OutputDirectory -File | Where-Object Name -Match $packagePattern)
        foreach ($file in $package) {
            Assert-NoStorageLinks $file.FullName
            if ($file.Name -like '*-source.zip') { Save-ReleaseSource $file.FullName $Evidence }
            Copy-Item -LiteralPath $file.FullName -Destination $previous -Force
        }
        @{schema=1;workspace=$Workspace;files=@($package.Name)} | ConvertTo-Json | Set-Content -LiteralPath $marker
    }
}

function Test-PathWithin([string]$Path, [string]$Parent) {
    $full = [IO.Path]::GetFullPath($Path).TrimEnd('\','/')
    $boundary = [IO.Path]::GetFullPath($Parent).TrimEnd('\','/')
    return $full.StartsWith($boundary + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
}

function Assert-NoStorageLinks([string]$Path) {
    $cursor = [IO.Path]::GetFullPath($Path)
    while ($cursor) {
        if (Test-Path -LiteralPath $cursor) {
            $item = Get-Item -LiteralPath $cursor -Force
            if ($item.LinkType -in @('Junction','SymbolicLink') -or $item.Target) { throw "Linked storage path is not allowed: $cursor" }
        }
        $cursor = [IO.Path]::GetDirectoryName($cursor)
    }
}

function Initialize-BuildStorage([string]$BuildRoot, [string]$Workspace) {
    $BuildRoot = [IO.Path]::GetFullPath($BuildRoot).TrimEnd('\','/')
    $Workspace = [IO.Path]::GetFullPath($Workspace).TrimEnd('\','/')
    if ($BuildRoot -eq [IO.Path]::GetPathRoot($BuildRoot).TrimEnd('\','/') -or $BuildRoot -eq $Workspace -or
        (Test-PathWithin $BuildRoot $Workspace) -or (Test-PathWithin $Workspace $BuildRoot)) { throw 'Build storage must be a dedicated directory outside the source checkout.' }
    foreach ($cloud in @($env:OneDrive,$env:OneDriveCommercial,$env:OneDriveConsumer)) {
        if ($cloud -and ($BuildRoot -eq $cloud.TrimEnd('\','/') -or (Test-PathWithin $BuildRoot $cloud))) { throw 'Temporary build storage must be outside OneDrive.' }
    }
    Assert-NoStorageLinks $BuildRoot
    New-Item -ItemType Directory -Path $BuildRoot -Force | Out-Null
    $marker = Join-Path $BuildRoot 'managed-storage.json'
    $identity=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($BuildRoot.ToLowerInvariant())))
    $mutex=[Threading.Mutex]::new($false,('Local\AzerothAICompanionStorageInit-'+$identity))
    $acquired=$false
    try {
        try { $acquired=$mutex.WaitOne(10000) } catch [Threading.AbandonedMutexException] { $acquired=$true }
        if (!$acquired) { throw 'Build storage initialization is busy.' }
        if (Test-Path -LiteralPath $marker) {
            $saved = Get-Content -Raw -LiteralPath $marker | ConvertFrom-Json
            if ($saved.schema -ne 1 -or $saved.workspace -ne $Workspace) { throw 'Build storage belongs to another workspace.' }
        } else {
            if (@(Get-ChildItem -LiteralPath $BuildRoot -Force).Count) { throw 'Refusing to adopt a nonempty unmanaged storage directory.' }
            [IO.File]::WriteAllText($marker,(@{schema=1;workspace=$Workspace} | ConvertTo-Json -Compress))
        }
    } finally {
        if ($acquired) { $mutex.ReleaseMutex() }
        $mutex.Dispose()
    }
    return $BuildRoot
}

function Get-BuildStoragePaths {
    $workspace = Split-Path $PSScriptRoot -Parent
    $output = & dotnet msbuild (Join-Path $workspace 'src/AzerothAICompanion.Core/AzerothAICompanion.Core.csproj') -nologo -getProperty:AzerothAICompanionBuildRoot,AzerothAICompanionWorkspaceId
    if ($LASTEXITCODE -ne 0) { throw 'Unable to evaluate build storage with the pinned .NET SDK.' }
    $properties = ($output | Out-String | ConvertFrom-Json).Properties
    $root = Initialize-BuildStorage $properties.AzerothAICompanionBuildRoot $workspace
    $local = [Environment]::GetFolderPath('LocalApplicationData')
    return [pscustomobject]@{
        Workspace=$workspace; Root=$root; Sdk=(Join-Path $root 'sdk'); Staging=(Join-Path $root 'staging')
        Portable=(Join-Path $local "AzerothAICompanion/Portable/$($properties.AzerothAICompanionWorkspaceId)")
        Evidence=(Join-Path $local "AzerothAICompanion/BuildEvidence/$($properties.AzerothAICompanionWorkspaceId)")
    }
}

function Get-StorageFiles([string]$Root) {
    if (!(Test-Path -LiteralPath $Root)) { return @() }
    Assert-NoStorageLinks $Root
    $entries = @(Get-ChildItem -LiteralPath $Root -Recurse -Force -ErrorAction Stop)
    foreach ($entry in $entries) {
        if ($entry.LinkType -in @('Junction','SymbolicLink') -or $entry.Target) { throw "Linked entry in managed storage: $($entry.FullName)" }
    }
    return @($entries | Where-Object { !$_.PSIsContainer })
}

function Remove-ManagedBuildTree([string]$Path, [string]$BuildRoot, [switch]$SmokeStage) {
    $Path = [IO.Path]::GetFullPath($Path)
    $BuildRoot = [IO.Path]::GetFullPath($BuildRoot)
    if (!(Test-PathWithin $Path $BuildRoot) -or !(Test-Path -LiteralPath (Join-Path $BuildRoot 'managed-storage.json'))) { throw 'Deletion target is outside marked build storage.' }
    $relative = [IO.Path]::GetRelativePath($BuildRoot,$Path)
    if ($relative -notmatch '^(sdk[\\/](bin|obj|publish|package)([\\/]|$)|staging[\\/]publish-[a-f0-9]{32}$|results([\\/]|$))') { throw "Unrecognized disposable build path: $Path" }
    $files = @(Get-StorageFiles $Path)
    if (!$files.Count -and !(Test-Path -LiteralPath $Path)) { return }
    if (!$SmokeStage -and @($files | Where-Object FullName -Match '[\\/]Data[\\/]').Count) { throw "Preserving Data inside build output: $Path" }
    if ($SmokeStage -and !(Test-Path -LiteralPath (Join-Path $Path 'managed-stage.json'))) { throw 'Unmarked smoke stage cannot be removed.' }
    foreach ($process in @(Get-CimInstance Win32_Process | Where-Object ExecutablePath)) {
        if ((Test-PathWithin $process.ExecutablePath $Path) -or $process.ExecutablePath -eq $Path) { throw "Build output is running: $Path" }
    }
    $probes = [Collections.Generic.List[IO.FileStream]]::new()
    try {
        foreach ($file in $files) {
            # Retain probes until the whole candidate is verified. Windows blocks deletion of active executables.
            try {
                $probes.Add([IO.File]::Open($file.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None))
            } catch [IO.IOException] {
                # ERROR_SHARING_VIOLATION can persist after the smoke process exits.
                # Leave the whole marked stage intact and counted against the budget.
                if (!$SmokeStage -or ($_.Exception.GetBaseException().HResult -band 0xffff) -ne 32) { throw }
                Write-Warning "Preserved busy smoke stage for later cleanup: $Path"
                return
            }
        }
    } finally { foreach ($probe in $probes) { $probe.Dispose() } }
    # The absolute boundary and complete link/process checks above precede every recursive removal.
    Remove-Item -LiteralPath $Path -Recurse -Force -ErrorAction Stop
}

function Invoke-BuildStoragePolicy([string]$BuildRoot,[string]$Workspace,[long]$LimitBytes=21474836480,[long]$ReserveBytes=0,[switch]$AllowSdkCleanup) {
    if ($LimitBytes -le 0 -or $ReserveBytes -lt 0 -or $ReserveBytes -ge $LimitBytes) { throw 'Invalid build storage budget.' }
    $BuildRoot = Initialize-BuildStorage $BuildRoot $Workspace
    $lockPath = Join-Path $BuildRoot '.cleanup.lock'
    $lock = $null
    for ($attempt=0; $attempt -lt 100 -and !$lock; $attempt++) {
        try { $lock=[IO.File]::Open($lockPath,[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None) }
        catch [IO.IOException] { Start-Sleep -Milliseconds 100 }
    }
    if (!$lock) { throw 'Build storage is being maintained by another operation.' }
    try {
        $size = [long](Get-StorageFiles $BuildRoot | Measure-Object Length -Sum).Sum
        $desired = $LimitBytes-$ReserveBytes
        foreach ($stage in @(Get-ChildItem -LiteralPath (Join-Path $BuildRoot 'staging') -Directory -ErrorAction SilentlyContinue | Sort-Object LastWriteTime)) {
            if ($stage.Name -match '^publish-[a-f0-9]{32}$' -and (Test-Path -LiteralPath (Join-Path $stage.FullName 'managed-stage.json')) -and
                ($size -gt $desired -or $stage.LastWriteTime -lt (Get-Date).AddDays(-1))) {
                try { Remove-ManagedBuildTree $stage.FullName $BuildRoot -SmokeStage }
                catch { Write-Verbose "Preserved busy or protected stage: $($_.Exception.Message)" }
            }
        }
        $size = [long](Get-StorageFiles $BuildRoot | Measure-Object Length -Sum).Sum
        if ($size -gt $desired -and $AllowSdkCleanup) {
            $sdkProcesses=@(Get-CimInstance Win32_Process | Where-Object { $_.Name -match '^(dotnet|MSBuild|testhost|vstest\.console)\.exe$' })
            $foreground=@($sdkProcesses | Where-Object { $_.CommandLine -notmatch '(?i)[/-]nodemode:' })
            if ($sdkProcesses.Count -and !$foreground.Count) {
                # Gracefully retire idle MSBuild workers; never kill active builds to reclaim their files.
                $info=[Diagnostics.ProcessStartInfo]::new('dotnet')
                $info.UseShellExecute=$false; $info.CreateNoWindow=$true
                foreach ($argument in @('build-server','shutdown','--msbuild')) { $info.ArgumentList.Add($argument) }
                $shutdown=[Diagnostics.Process]::Start($info)
                try { if (!$shutdown.WaitForExit(15000)) { $shutdown.Kill(); $shutdown.WaitForExit() } } finally { $shutdown.Dispose() }
            }
            # No SDK cache eviction while any compiler/test runner could be using it.
            if (!(Get-Process -Name dotnet,MSBuild,testhost,vstest.console -ErrorAction SilentlyContinue)) {
                foreach ($kind in @('bin','obj','publish','package')) {
                    $candidate=Join-Path $BuildRoot "sdk/$kind"
                    if (Test-Path -LiteralPath $candidate) {
                        try { Remove-ManagedBuildTree $candidate $BuildRoot }
                        catch { Write-Verbose "Preserved busy or protected SDK output: $($_.Exception.Message)" }
                    }
                }
            }
        }
        $size = [long](Get-StorageFiles $BuildRoot | Measure-Object Length -Sum).Sum
        if ($size -gt $desired) { throw ('Temporary build storage uses {0:N2} GiB; limit {1:N2} GiB with {2:N2} GiB reserved. Close development/test processes and run scripts/Build.ps1; protected data is never deleted to make room.' -f ($size/1GB),($LimitBytes/1GB),($ReserveBytes/1GB)) }
        return $size
    } finally { $lock.Dispose() }
}
