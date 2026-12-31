# Convert only Blizzard's generated function declarations to LuaLS metadata.
# Treat the archive as data. Never load or execute client UI code.
function Get-ApiTypes([string]$Body, [string]$Section) {
    $block = [regex]::Match($Body, "(?ms)^\t{3}$Section =\s*\{(.*?)^\t{3}\},").Groups[1].Value
    foreach ($row in [regex]::Matches($block, '(?m)^\t{4}\{ Name = "\w+", Type = "(\w+)".*$')) {
        $type = switch -CaseSensitive ($row.Groups[1].Value) {
            'number' { 'number' }
            'luaIndex' { 'integer' }
            'bool' { 'boolean' }
            'cstring' { 'string' }
            'string' { 'string' }
            'UnitToken' { 'string' }
            'table' { 'table' }
            default { 'any' }
        }
        if ($row.Value -match 'Nilable = true|Default = ') { $type += '?' }
        $type
    }
}

function New-ApiLibrary([string]$Archive, [string]$Revision, [string]$Source, [string]$Destination) {
    $symbols = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach ($token in [regex]::Matches($Source, '\b[A-Za-z_]\w*')) { $null = $symbols.Add($token.Value) }
    $lines = [Collections.Generic.List[string]]::new()
    $lines.Add('---@meta')
    $addons = "wow-ui-source-$Revision/Interface/AddOns/"
    $prefix = $addons + 'Blizzard_APIDocumentationGenerated/'
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        foreach ($entry in $zip.Entries) {
            if (!$entry.FullName.StartsWith($prefix) -or !$entry.Name.EndsWith('Documentation.lua')) { continue }
            $reader = [IO.StreamReader]::new($entry.Open())
            try { $doc = $reader.ReadToEnd() } finally { $reader.Dispose() }
            if ($doc -notmatch '(?m)^\tType = "System",') { continue }
            $ns = [regex]::Match($doc, '(?m)^\tNamespace = "(\w+)"').Groups[1].Value
            if ($ns -and !$symbols.Contains($ns)) { continue }
            $qualified = if ($ns) { "$ns." } else { '' }
            $declared = $false
            foreach ($fn in [regex]::Matches($doc, '(?ms)^\t{3}Name = "(\w+)",\s+Type = "Function",(.*?)^\t{2}\},')) {
                $name = $fn.Groups[1].Value
                if (!$symbols.Contains($name)) { continue }
                if ($ns -and !$declared) {
                    $lines.Add("---@class (exact) $ns")
                    $lines.Add("$ns = {}")
                    $declared = $true
                }
                $parameters = @(Get-ApiTypes $fn.Value Arguments)
                $names = for ($i=0; $i -lt $parameters.Count; $i++) {
                    $lines.Add("---@param arg$i $($parameters[$i])")
                    "arg$i"
                }
                $returns = @(Get-ApiTypes $fn.Value Returns)
                if ($returns.Count) { $lines.Add("---@return $($returns -join ', ')") }
                $lines.Add("function $qualified$name($($names -join ', ')) end")
            }
        }
        # This optional function appears in Blizzard's own UI but not in the
        # generated System table. Require evidence in the selected build.
        $professions = $zip.GetEntry($addons + 'Blizzard_ProfessionsTemplates/Blizzard_Professions.lua')
        if ($professions -and $symbols.Contains('GetFilteredRecipeIDs')) {
            $reader = [IO.StreamReader]::new($professions.Open())
            try { $ui = $reader.ReadToEnd() } finally { $reader.Dispose() }
            if ($ui.Contains('ipairs(C_TradeSkillUI.GetFilteredRecipeIDs())')) {
                $lines.Add('---@return number[]')
                $lines.Add('function C_TradeSkillUI.GetFilteredRecipeIDs() end')
            }
        }
    } finally { $zip.Dispose() }
    if (!$lines.Contains('function GetBuildInfo() end') -or !$lines.Contains('function C_Map.GetBestMapForUnit(arg0) end')) {
        throw 'Missing or mismatched Blizzard API declarations.'
    }
    $lines | Set-Content -LiteralPath $Destination
}
