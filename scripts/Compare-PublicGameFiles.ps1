#requires -Version 7.0
# Compare the build index with anonymous, immutable GitHub downloads.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][object[]]$Files,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Revision
)
$ErrorActionPreference = 'Stop'
if (!$Files.Count -or $Files.Where({ $_.Revision -cne $Revision }).Count) {
    throw 'All game references must be pinned to the expected commit.'
}
$handler = [Net.Http.HttpClientHandler]::new()
$handler.AllowAutoRedirect = $false
$handler.UseCookies = $false
$client = [Net.Http.HttpClient]::new($handler)
$client.DefaultRequestHeaders.UserAgent.ParseAdd('AzerothAICompanion-References/1.0')
try {
    $results = $files | ForEach-Object -ThrottleLimit 4 -Parallel {
        $item = $_
        $http = $using:client
        $base = if ($item.Source -eq 'public-references/bundle.zip') {
            'https://media.githubusercontent.com/media'
        } else { 'https://raw.githubusercontent.com' }
        $url = "$base/Zaleo80/AzerothAICompanion/$($item.Revision)/vendor/$($item.Source)"
        $timeout = [Threading.CancellationTokenSource]::new([TimeSpan]::FromMinutes(3))
        try {
            $response = $http.GetAsync($url, [Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
            try {
                $local = $response.StatusCode -eq 404
                if (!$local) {
                    [void]$response.EnsureSuccessStatusCode()
                    $length = $response.Content.Headers.ContentLength
                    if ($null -ne $length -and $length -ne $item.Length) {
                        [pscustomobject]@{ Item=$item; Local=$true }
                        return
                    }
                    $stream = $response.Content.ReadAsStream()
                    $digest = [Security.Cryptography.SHA256]::HashDataAsync($stream, $timeout.Token).GetAwaiter().GetResult()
                    $local = [Convert]::ToHexString($digest) -ne $item.Hash
                }
                [pscustomobject]@{ Item=$item; Local=$local }
            } finally { $response.Dispose() }
        } catch { throw "Cannot verify public reference $($item.Name): $_" }
        finally { $timeout.Dispose() }
    }
    if (@($results).Count -ne $files.Count) { throw 'Incomplete public reference verification.' }
    $results | Where-Object Local | ForEach-Object Item
} finally { $client.Dispose() }
