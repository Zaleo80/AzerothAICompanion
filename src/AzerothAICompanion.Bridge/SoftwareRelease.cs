using System.Security.Cryptography;
using System.Text.Json;

namespace AzerothAICompanion.Bridge;

internal sealed record SoftwareRelease(Version Version, long Size, string Digest)
{
    internal const string FileName = "AzerothAICompanion.exe";
    private const string Repository = "Zaleo80/AzerothAICompanion";
    private const long Maximum = 2L * 1024 * 1024 * 1024;
    internal static Version Current => new(typeof(Program).Assembly.GetName().Version!.ToString(3));
    internal string Url => $"https://github.com/{Repository}/releases/download/v{Version}/{FileName}";

    internal static async Task<SoftwareRelease?> CheckAsync(HttpClient client)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        using var response = await client.GetAsync($"https://api.github.com/repos/{Repository}/releases/latest", limit.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false));
        return Select(json.RootElement, Current);
    }

    internal static SoftwareRelease? Select(JsonElement release, Version current)
    {
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        var tag = release.GetProperty("tag_name").GetString();
        if (tag is not ['v', ..] || !Version.TryParse(tag[1..], out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != "v" + version || version <= current) return null;
        var assets = release.GetProperty("assets").EnumerateArray()
            .Where(a => a.GetProperty("name").GetString() == FileName).ToArray();
        if (assets.Length != 1) return null;
        var asset = assets[0];
        var digest = asset.GetProperty("digest").GetString();
        if (digest is not { Length: 71 } || !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
            !digest.Skip(7).All(Uri.IsHexDigit) || asset.GetProperty("state").GetString() != "uploaded") return null;
        var result = new SoftwareRelease(version, asset.GetProperty("size").GetInt64(), digest[7..]);
        return result.Size is > 0 and <= Maximum && asset.GetProperty("browser_download_url").GetString() == result.Url
            ? result : null;
    }

    internal async Task DownloadAsync(HttpClient client, string path, IProgress<int> progress, CancellationToken token)
    {
        using var response = await client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != "https" ||
            response.Content.Headers.ContentLength is long length && length != Size)
            throw new InvalidDataException("Unexpected release download.");
        await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 131072, true);
        await CopyVerifiedAsync(input, output, progress, token).ConfigureAwait(false);
    }

    internal async Task CopyVerifiedAsync(Stream input, Stream output, IProgress<int> progress, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[131072];
        long received = 0;
        int previous = -1;
        while (await input.ReadAsync(buffer, token).ConfigureAwait(false) is var count && count > 0)
        {
            received += count;
            if (received > Size) throw new InvalidDataException("Download exceeds the release size.");
            hash.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
            int percent = (int)(100 * received / Size);
            if (percent != previous) progress.Report(previous = percent);
        }
        if (received != Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(Digest, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The download failed the GitHub size or SHA-256 check.");
    }
}
