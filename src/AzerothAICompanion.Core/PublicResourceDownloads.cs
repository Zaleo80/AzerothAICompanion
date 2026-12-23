using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

/// <summary>Conditional, bounded caching for the public map updater only; never used for provider traffic.</summary>
public sealed class PublicResourceDownloads(string directory,HttpMessageHandler transport):HttpMessageHandler
{
    private sealed record Entry(string Url,string Sha256,string? ETag,DateTimeOffset? LastModified,long RetrievedAt);
    private readonly HttpClient origin=new(transport);
    private readonly Dictionary<string,(Entry Entry,byte[] Bytes)> session=[];
    public static HttpClient CreateClient(string directory)=>new(new PublicResourceDownloads(directory,new HttpClientHandler{UseCookies=false}));
    private string Root=>Path.Combine(directory,"PublicResourceDownloads");
    internal static string? RevisionMarker(string? etag,DateTimeOffset? modified)=>etag is {Length:>0 and <=512}?"etag:"+etag:
        modified is {} date?"modified:"+date.ToUnixTimeSeconds():null;
    internal static string? CapturedRevision(string directory,PublicPoiSource source)
    {
        try
        {
            var key=PublicMapUpdates.Hash(Encoding.UTF8.GetBytes(source.Url));
            var path=Path.Combine(directory,"PublicResourceDownloads",key+".json");if(!File.Exists(path)||new FileInfo(path).Length>16384)return null;
            var entry=JsonSerializer.Deserialize<Entry>(File.ReadAllText(path),Protocol.Json);
            return entry?.Url==source.Url&&entry.Sha256==source.Sha256?RevisionMarker(entry.ETag,entry.LastModified):null;
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    internal static int Maximum(Uri uri)
    {
        if(uri.Scheme!="https"||uri.UserInfo.Length!=0)throw new InvalidDataException("Unsupported public resource address.");
        if(uri.Host=="api.github.com"&&uri.AbsolutePath=="/repos/cjber/shortest-path-forever/git/ref/heads/main")return 65536;
        if(uri.Host=="thesaltybobber.com"&&uri.AbsolutePath=="/data/catch-tables.json"&&uri.Query.Length==0)return 2*1024*1024;
        if(uri.Host=="api.github.com"&&uri.AbsolutePath=="/repos/cjber/shortest-path-forever/commits/main")return 1024*1024;
        if(uri.Host=="codeload.github.com"&&Regex.IsMatch(uri.AbsolutePath,@"^/cjber/shortest-path-forever/zip/[a-f0-9]{40}$",RegexOptions.CultureInvariant))return 160*1024*1024;
        if(uri.Host=="wago.tools"&&Regex.IsMatch(uri.AbsolutePath,@"^/db2/(Map|UiMap|UiMapAssignment|TaxiPathNode|AreaTrigger)/csv$",RegexOptions.CultureInvariant))return 8*1024*1024;
        if(uri.Host=="undying.app"&&(uri.AbsolutePath=="/zones"||Regex.IsMatch(uri.AbsolutePath,@"^/zones/[a-z0-9-]+$",RegexOptions.CultureInvariant)))return 8*1024*1024;
        if(uri.Host=="undying.app"&&Regex.IsMatch(uri.AbsolutePath,@"^/maps/[1-9]\d{0,7}\.webp$",RegexOptions.CultureInvariant))return 16*1024*1024;
        if(uri.Host=="efficient.games"&&(uri.AbsolutePath=="/wowf/world-map"||Regex.IsMatch(uri.AbsolutePath,@"^/game-maps/wow/[a-f0-9]{64}\.jpg$",RegexOptions.CultureInvariant)))return 16*1024*1024;
        if(uri.Host=="foreverwowmap.com"&&(uri.AbsolutePath is "/data/instances.js" or "/flight-paths/"))return 8*1024*1024;
        if(uri.Host=="foreverwowmap.com"&&Regex.IsMatch(uri.AbsolutePath,@"^/instances/[a-z0-9-]+\.webp$",RegexOptions.CultureInvariant))return 16*1024*1024;
        if(uri.Host=="foreverquestlog.com"&&(uri.AbsolutePath is "/flight-paths/" or "/data-sources/"||Regex.IsMatch(uri.AbsolutePath,@"^/flight-paths/[1-9]\d{0,8}/$",RegexOptions.CultureInvariant)))return 8*1024*1024;
        throw new InvalidDataException("Unsupported public resource address.");
    }
    private (Entry Entry,byte[] Bytes)? Read(string url,string key,int maximum)
    {
        try
        {
            var path=Path.Combine(Root,key+".json");if(!File.Exists(path)||new FileInfo(path).Length>16384)return null;
            var entry=JsonSerializer.Deserialize<Entry>(File.ReadAllText(path),Protocol.Json);
            if(entry is null||entry.Url!=url||!Regex.IsMatch(entry.Sha256??"","^[a-f0-9]{64}$",RegexOptions.CultureInvariant))return null;
            var body=Path.Combine(Root,entry.Sha256+".bin");if(!File.Exists(body)||new FileInfo(body).Length>maximum)return null;
            var bytes=File.ReadAllBytes(body);return PublicMapUpdates.Hash(bytes)==entry.Sha256?(entry,bytes):null;
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    private void Save(string key,Entry entry,byte[] bytes)
    {
        Directory.CreateDirectory(Root);var body=Path.Combine(Root,entry.Sha256+".bin");
        if(!File.Exists(body)||new FileInfo(body).Length!=bytes.Length||PublicMapUpdates.Hash(File.ReadAllBytes(body))!=entry.Sha256)
        {var temporary=body+"."+Guid.NewGuid().ToString("N")+".tmp";File.WriteAllBytes(temporary,bytes);File.Move(temporary,body,true);}
        var path=Path.Combine(Root,key+".json");var pending=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(pending,JsonSerializer.Serialize(entry,Protocol.Json));File.Move(pending,path,true);
    }
    private void Prune()
    {
        if(!Directory.Exists(Root))return;
        var entries=new DirectoryInfo(Root).EnumerateFiles("*.json").Where(file=>Regex.IsMatch(file.Name,"^[a-f0-9]{64}\\.json$",RegexOptions.CultureInvariant))
            .OrderByDescending(file=>file.LastWriteTimeUtc).ToList();var keep=new HashSet<string>();var archives=0;var retained=0;
        long retainedBytes=0;
        foreach(var file in entries)
        {
            var entry=JsonSerializer.Deserialize<Entry>(File.ReadAllText(file.FullName),Protocol.Json);
            if(entry is null||!Regex.IsMatch(entry.Sha256??"","^[a-f0-9]{64}$",RegexOptions.CultureInvariant)){File.Delete(file.FullName);continue;}
            var archive=Uri.TryCreate(entry.Url,UriKind.Absolute,out var uri)&&uri.Host=="codeload.github.com";
            var body=Path.Combine(Root,entry.Sha256+".bin");var size=File.Exists(body)?new FileInfo(body).Length:0;
            if(retained>=160||archive&&++archives>2||!keep.Contains(entry.Sha256!)&&retainedBytes+size>384L*1024*1024){File.Delete(file.FullName);continue;}
            if(!keep.Contains(entry.Sha256!))retainedBytes+=size;
            keep.Add(entry.Sha256!);retained++;
        }
        foreach(var file in new DirectoryInfo(Root).EnumerateFiles("*.bin"))
            if(Regex.IsMatch(file.Name,"^[a-f0-9]{64}\\.bin$",RegexOptions.CultureInvariant)&&!keep.Contains(Path.GetFileNameWithoutExtension(file.Name)))File.Delete(file.FullName);
    }
    private static HttpResponseMessage Reply(HttpRequestMessage request,(Entry Entry,byte[] Bytes) value)
    {
        var response=new HttpResponseMessage(HttpStatusCode.OK){RequestMessage=request,Content=new ByteArrayContent(value.Bytes)};
        if(EntityTagHeaderValue.TryParse(value.Entry.ETag,out var tag))response.Headers.ETag=tag;
        response.Content.Headers.LastModified=value.Entry.LastModified;return response;
    }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();var uri=request.RequestUri??throw new InvalidDataException("A public resource URL is required.");var maximum=Maximum(uri);
        if(request.Method!=HttpMethod.Get||request.Headers.Authorization is not null||request.Headers.Contains("Cookie"))throw new InvalidDataException("Only unauthenticated public resource reads are supported.");
        var url=uri.AbsoluteUri;if(session.TryGetValue(url,out var used))return Reply(request,used);
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();var cached=Read(url,key,maximum);
        if(cached is {} immutable&&uri.Host=="codeload.github.com"){session[url]=immutable;return Reply(request,immutable);}
        using var forwarded=new HttpRequestMessage(HttpMethod.Get,uri);
        foreach(var header in request.Headers)forwarded.Headers.TryAddWithoutValidation(header.Key,header.Value);
        if(cached is {} prior)
        {
            if(EntityTagHeaderValue.TryParse(prior.Entry.ETag,out var etag))forwarded.Headers.IfNoneMatch.Add(etag);
            if(prior.Entry.LastModified is {} modified)forwarded.Headers.IfModifiedSince=modified;
        }
        using var response=await origin.SendAsync(forwarded,HttpCompletionOption.ResponseHeadersRead,token);
        if(response.RequestMessage?.RequestUri is {} final)_=Maximum(final);
        if(response.StatusCode==HttpStatusCode.NotModified&&cached is {} unchanged){session[url]=unchanged;return Reply(request,unchanged);}
        response.EnsureSuccessStatusCode();if(response.Content.Headers.ContentLength>maximum)throw new InvalidDataException("Oversized public resource response.");
        await using var input=await response.Content.ReadAsStreamAsync(token);using var output=new MemoryStream();var buffer=new byte[65536];int count;
        while((count=await input.ReadAsync(buffer,token))>0){if(output.Length+count>maximum)throw new InvalidDataException("Public resource exceeds its size limit.");await output.WriteAsync(buffer.AsMemory(0,count),token);}
        var bytes=output.ToArray();var entry=new Entry(url,PublicMapUpdates.Hash(bytes),response.Headers.ETag?.ToString(),response.Content.Headers.LastModified,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Save(key,entry,bytes);var result=(entry,bytes);session[url]=result;return Reply(request,result);
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing){origin.Dispose();try{Prune();}catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException){}}
        base.Dispose(disposing);
    }
}

/// <summary>One attempt per app session, after a supported character becomes available.</summary>
public sealed class PublicResourceStartup
{
    private int started;
    private int retailStarted;
    public bool StartRetail(CharacterState state) => GameProduct.Retail(state)
        && GameProduct.RetailKey(SqliteKnowledgeStore.ClientKey(state))
        && Interlocked.CompareExchange(ref retailStarted,1,0)==0;
    public async Task<bool> RunWhenReadyAsync(CharacterState? state,Func<Task> check)
    {
        if(!PublicReferenceVersions.CanUse(state,LocalTerrain.Client)||state?.Sections.GetValueOrDefault("client")?.Data?["build"]?.ToString() is not {Length:>0} build
            ||!build.All(char.IsAsciiDigit)||Interlocked.CompareExchange(ref started,1,0)!=0)return false;
        await check();return true;
    }
}
