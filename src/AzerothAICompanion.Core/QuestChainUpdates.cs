using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

// Publisher archives are inert public data. Never extract files or run an addon.
public sealed class QuestChainUpdates(string directory)
{
    internal const string RetailFeed = "https://api.github.com/repos/wheelbarrel00/EverythingQuests/releases/latest";
    internal const string ForeverFeed = "https://api.cfwidget.com/1885474";
    const string Github = "https://github.com/wheelbarrel00/EverythingQuests";
    const string Curse = "https://www.curseforge.com/wow/addons/forever-quest-chains";
    const int MaxBytes = 20 * 1024 * 1024;
    internal sealed record Release(bool Retail, string Version, int Size, string Digest, int FileId, long RetrievedAt = 0)
    {
        internal string Url => Retail ? $"{Github}/releases/download/v{Version}/EverythingQuests-v{Version}.zip"
            : $"https://edge.forgecdn.net/files/{FileId/1000}/{FileId%1000:D3}/ForeverQuestChains-{Version}.zip";
        internal string Source => Retail ? Url : $"{Curse}/files/{FileId}";
        internal bool Valid()
        {
            if (Size is <= 0 or > MaxBytes || Version == null || Digest == null ||
                !Regex.IsMatch(Version, @"\A[0-9]{1,4}\.[0-9]{1,4}\.[0-9]{1,4}\z") ||
                !System.Version.TryParse(Version, out var version) || version.ToString() != Version) return false;
            if (Retail)
                return FileId == 0 && version >= new Version(2,39,0) && Regex.IsMatch(Digest, @"\A[A-F0-9]{64}\z")
                    && (Version != "2.39.0" || Size == RetailQuestChains.Size && Digest == RetailQuestChains.Digest);
            return FileId >= 10585054 && version >= new Version(1,1,0)
                && (Version == "1.1.0" ? FileId == 10585054 && Digest == ForeverQuestChains.Digest && Size == 584432
                    : FileId > 10585054 && (Digest == "" || Regex.IsMatch(Digest, @"\A[A-F0-9]{64}\z")));
        }
    }

    private readonly Dictionary<string,Release> pending = [];
    private readonly Dictionary<string,string> messages = [];
    public static bool Supports(string? key) => key != null && (RetailQuestChains.Compatible(key) || ForeverQuestChains.Compatible(key));
    public static string Name(string key) => GameProduct.RetailKey(key) ? "Everything Quests" : "Forever Quest Chains";
    public static string Publisher(string key) => GameProduct.RetailKey(key) ? Github + "/releases" : Curse;
    public string Status(string key) => messages.GetValueOrDefault(key, Supports(key) ? "Not checked" : "Unsupported client");
    public bool Available(string key) => pending.ContainsKey(key);
    public async Task<bool> CheckAsync(string key, CancellationToken token)
    {
        using var http = PublicRevisionChecks.CreateClient();
        return await CheckAsync(http,key,token);
    }

    public async Task FetchAsync(string key, Func<bool> sameClient, CancellationToken token)
    {
        using var http = PublicRevisionChecks.CreateClient();
        http.Timeout = TimeSpan.FromMinutes(2);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(http.Timeout);
        await FetchAsync(http,key,sameClient,timeout.Token);
    }
    static string Root(string directory, bool retail) => Path.Combine(directory,"QuestChains",retail ? "Retail" : "Forever");

    internal static Release Parse(bool retail, byte[] bytes)
    {
        var json = JsonNode.Parse(bytes) ?? throw new InvalidDataException("Empty quest revision.");
        Release result;
        if (retail)
        {
            var tag = json["tag_name"]!.GetValue<string>();
            if (!tag.StartsWith('v') || json["draft"]!.GetValue<bool>() || json["prerelease"]!.GetValue<bool>())
                throw new InvalidDataException("Expected a stable GitHub release.");
            var file = json["assets"]!.AsArray().Single(a => a?["name"]?.ToString() == $"EverythingQuests-{tag}.zip")!;
            var digest = file["digest"]!.GetValue<string>();
            result = new(true,tag[1..],file["size"]!.GetValue<int>(),digest.StartsWith("sha256:",StringComparison.Ordinal)
                ? digest[7..].ToUpperInvariant() : "",0);
            if (file["browser_download_url"]?.ToString() != result.Url) throw new InvalidDataException("Unexpected release address.");
        }
        else
        {
            var file = json["download"]!;
            var match = Regex.Match(file["name"]!.GetValue<string>(),@"\AForeverQuestChains-([0-9.]+)\.zip\z");
            var id = file["id"]!.GetValue<int>();
            result = new(false,match.Groups[1].Value,file["filesize"]!.GetValue<int>(),id == 10585054 ? ForeverQuestChains.Digest : "",id);
            if (json["id"]?.ToString() != "1885474" || file["type"]?.ToString() != "release" ||
                file["url"]?.ToString() != result.Source || file["versions"]!.AsArray().All(v => v?.ToString() != "1.60.1"))
                throw new InvalidDataException("Incompatible CurseForge release.");
        }
        return result.Valid() ? result : throw new InvalidDataException("Unverified quest revision.");
    }

    static async Task<byte[]> Get(HttpClient http, string url, int limit, string? redirectHost, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,url);
        request.Headers.UserAgent.ParseAdd("AzerothAICompanion-PublicReferences/1.0");
        using var response = await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
        if (response.RequestMessage?.RequestUri is {} actual && actual.AbsoluteUri != url)
            throw new InvalidDataException("Unexpected redirect.");
        if (redirectHost != null && response.StatusCode is HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect or HttpStatusCode.MovedPermanently
            && response.Headers.Location is {IsAbsoluteUri:true,Scheme:"https",IsDefaultPort:true,UserInfo:""} uri && uri.Host == redirectHost)
            return await Get(http,uri.AbsoluteUri,limit,null,token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > limit)
            throw new InvalidDataException($"Quest source returned HTTP {(int)response.StatusCode} or exceeded the size limit.");
        using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        return await Bounded(stream,limit,token).ConfigureAwait(false);
    }

    static async Task<byte[]> Bounded(Stream input, int limit, CancellationToken token)
    {
        using var output = new MemoryStream();
        var buffer = new byte[32768];
        int read;
        while ((read = await input.ReadAsync(buffer,token).ConfigureAwait(false)) > 0)
        {
            if (output.Length + read > limit) throw new InvalidDataException("Oversized quest data.");
            output.Write(buffer,0,read);
        }
        return output.ToArray();
    }

    internal static string Text(ZipArchiveEntry entry, int limit)
    {
        if (entry.Length > limit) throw new InvalidDataException("Oversized quest table.");
        using var input = entry.Open();
        var buffer = new byte[(int)entry.Length];
        input.ReadExactly(buffer);
        if (input.ReadByte() != -1) throw new InvalidDataException("Quest table size mismatch.");
        return new UTF8Encoding(false,true).GetString(buffer).ReplaceLineEndings("\n");
    }

    internal static void Validate(Release release, byte[] bytes)
    {
        if (!release.Valid() || bytes.Length != release.Size || Convert.ToHexString(SHA256.HashData(bytes)) != release.Digest)
            throw new InvalidDataException("Quest archive integrity check failed.");
        using var zip = new ZipArchive(new MemoryStream(bytes),ZipArchiveMode.Read);
        if (zip.Entries.Count > 5000 || zip.Entries.DistinctBy(e => e.FullName).Count() != zip.Entries.Count)
            throw new InvalidDataException("Ambiguous quest archive.");
        var name = release.Retail ? "EverythingQuests" : "ForeverQuestChains";
        var toc = Text(zip.GetEntry($"{name}/{name}.toc") ?? throw new InvalidDataException("Missing quest manifest."),65536);
        if (!toc.Split('\n').Any(line => line.Trim() == "## Version: " + release.Version)
            || !toc.Split('\n').Any(line => line.StartsWith("## Interface:", StringComparison.Ordinal)
                && line[13..].Split(',',StringSplitOptions.TrimEntries).Contains(release.Retail ? "120107" : "16001")))
            throw new InvalidDataException("Incompatible quest manifest.");
        if (release.Retail)
        {
            if (RetailQuestChains.FromArchive(zip,[]).Count < 500) throw new InvalidDataException("Incomplete Midnight diagrams.");
        }
        else foreach (var side in new[] {"Alliance","Horde"})
        {
            var entry = zip.GetEntry($"ForeverQuestChains_Data_{side}/Data.lua") ?? throw new InvalidDataException("Missing faction data.");
            var data = Text(entry,800000);
            var quests = data.IndexOf("  quests = {\n",StringComparison.Ordinal);
            var end = quests < 0 ? -1 : data.IndexOf("\n  },",quests,StringComparison.Ordinal);
            if (end < 0 || Regex.Count(data[quests..end],@"(?m)^    \[[1-9][0-9]{0,8}\] = \{") < 3000 ||
                !data.Contains("  schema = 1,") || !data.Contains($"  faction = \"{side}\",") ||
                !data.Contains("  zones = {") || !data.Contains("  chains = {") ||
                ForeverQuestChains.Select(data,side,0,0,60,[]).Count == 0)
                throw new InvalidDataException("Incomplete faction data.");
        }
    }

    internal static (Release Revision, byte[] Bytes)? Load(string directory, bool retail, string slot)
    {
        try
        {
            var root = Root(directory,retail);
            var file = new FileInfo(Path.Combine(root,slot + ".json"));
            if (!file.Exists || file.Length > 4096 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            var revision = JsonSerializer.Deserialize<Release>(File.ReadAllText(file.FullName),Protocol.Json);
            if (revision == null || revision.Retail != retail || !revision.Valid() || revision.Digest.Length != 64 || revision.RetrievedAt <= 0
                || revision.RetrievedAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds()+300) return null;
            var archive = new FileInfo(Path.Combine(root,revision.Digest + ".zip"));
            if (!archive.Exists || archive.Length != revision.Size || archive.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            var bytes = File.ReadAllBytes(archive.FullName);
            if (Convert.ToHexString(SHA256.HashData(bytes)) == revision.Digest) return (revision, bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return null;
    }

    static Release? Installed(string directory, bool retail)
    {
        var cached = Load(directory,retail,"current") ?? Load(directory,retail,"previous");
        if (cached != null) return cached.Value.Revision;
        var file = new FileInfo(Path.Combine(directory,retail ? RetailQuestChains.FileName : ForeverQuestChains.FileName));
        if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length > MaxBytes) return null;
        using var stream = file.OpenRead();
        var hash = Convert.ToHexString(SHA256.HashData(stream));
        return hash == (retail ? RetailQuestChains.Digest : ForeverQuestChains.Digest)
            ? new(retail,retail ? "2.39.0" : "1.1.0",(int)file.Length,hash,retail ? 0 : 10585054) : null;
    }

    public async Task<bool> CheckAsync(HttpClient http, string key, CancellationToken token)
    {
        pending.Remove(key);
        if (!Supports(key)) return false;
        var retail = GameProduct.RetailKey(key);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var bytes = await Get(http,retail ? RetailFeed : ForeverFeed,256*1024,null,timeout.Token);
            var remote = Parse(retail,bytes);
            var local = await Task.Run(() => Installed(directory,retail),token);
            if (local != null && local.Version == remote.Version &&
                (remote.Size != local.Size || remote.FileId != local.FileId || remote.Digest.Length > 0 && remote.Digest != local.Digest))
                throw new InvalidDataException("Publisher changed an existing quest release. Saved data retained.");
            var newer = local == null || Version.Parse(remote.Version) > Version.Parse(local.Version);
            if (newer) pending[key] = remote;
            messages[key] = $"Installed {local?.Version ?? "none"} · {(newer ? "Update available " + remote.Version : "Current")} · {DateTime.Now:g}";
            return newer;
        }
        catch (Exception e) when (e is not OperationCanceledException || !token.IsCancellationRequested)
        {
            messages[key] = "Check failed. " + e.Message;
            return false;
        }
    }

    public async Task FetchAsync(HttpClient http, string key, Func<bool> sameClient, CancellationToken token)
    {
        if (!pending.Remove(key,out var release) || !sameClient()) return;
        try
        {
            var bytes = await Get(http,release.Url,release.Size,release.Retail ? "release-assets.githubusercontent.com" : "mediafilez.forgecdn.net",token);
            if (release.Digest == "") release = release with { Digest = Convert.ToHexString(SHA256.HashData(bytes)) };
            await Task.Run(() => Validate(release,bytes),token);
            token.ThrowIfCancellationRequested();
            if (!sameClient()) return;
            release = release with { RetrievedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds() };
            Save(release,bytes,token);
            messages[key] = $"Installed {release.Version} · {DateTime.Now:g} · SHA-256 {release.Digest}";
        }
        catch (Exception e)
        {
            messages[key] = "Saved data retained. " + e.Message;
            throw;
        }
    }

    void Save(Release release, byte[] bytes, CancellationToken token)
    {
        var root = Root(directory,release.Retail);
        Directory.CreateDirectory(root);
        var current = Path.Combine(root,"current.json");
        var previous = Path.Combine(root,"previous.json");
        var old = Load(directory,release.Retail,"current")?.Revision;
        var backup = Load(directory,release.Retail,"previous")?.Revision;
        if ((old ?? backup) is {} installed && Version.Parse(installed.Version) >= Version.Parse(release.Version)) return;
        var temp = Path.Combine(root,Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp,bytes);
            token.ThrowIfCancellationRequested();
            File.Move(temp,Path.Combine(root,release.Digest + ".zip"),true);
            File.WriteAllText(temp,JsonSerializer.Serialize(release,Protocol.Json));
            if (old != null) File.Replace(temp,current,previous);
            else File.Move(temp,current,true);
        }
        finally { File.Delete(temp); }
        if (old != null && backup != null && backup.Digest != old.Digest && backup.Digest != release.Digest)
            try { File.Delete(Path.Combine(root,backup.Digest + ".zip")); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
