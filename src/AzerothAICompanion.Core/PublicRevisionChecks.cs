using System.Text;
using System.Text.Json;

namespace AzerothAICompanion.Core;

/// <summary>Revision metadata only. Never fetches catalogues, images, archives or reference tables.</summary>
public sealed class PublicRevisionChecks(HttpClient http,string directory,string? bundledDirectory=null)
{
    private sealed record Observation(PublicResourceComponent Component,string ClientKey,string InstalledRevision,
        Dictionary<string,string?> Markers,bool UpdateAvailable,Dictionary<string,string?>? FirstSeen=null,Dictionary<string,string?>? Collected=null);
    private readonly Dictionary<string,string?> observed=[];
    private string PathName=>Path.Combine(directory,"PublicRevisionObservations.json");
    public static HttpClient CreateClient()=>new(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false,MaxResponseHeadersLength=16})
        {Timeout=TimeSpan.FromSeconds(8)};
    private List<Observation> Read()
    {
        try
        {
            if(!File.Exists(PathName)||new FileInfo(PathName).Length>1024*1024)return [];
            return (JsonSerializer.Deserialize<List<Observation>>(File.ReadAllText(PathName),Protocol.Json)??[])
                .Where(row=>row is not null&&Enum.IsDefined(row.Component)&&row.ClientKey is {Length:<=100}&&row.InstalledRevision is {Length:<=200}
                    &&Valid(row.Markers)&&(row.FirstSeen is null||Valid(row.FirstSeen))&&(row.Collected is null||Valid(row.Collected))).Take(24).ToList();
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException){return [];}
    }
    private static bool Valid(Dictionary<string,string?> markers)=>markers is {Count:<=80}
        &&markers.All(pair=>pair.Key.Length<=2000&&pair.Value is null or {Length:<=600});
    internal static bool Changed(string? prior,string? current)
    {
        if(prior is null||current is null)return false;
        if(prior.StartsWith("etag:",StringComparison.Ordinal)&&current.StartsWith("etag:",StringComparison.Ordinal))
            return System.Net.Http.Headers.EntityTagHeaderValue.TryParse(prior[5..],out var oldTag)
                &&System.Net.Http.Headers.EntityTagHeaderValue.TryParse(current[5..],out var newTag)
                &&oldTag.Tag!="*"&&newTag.Tag!="*"&&oldTag.Tag!=newTag.Tag;
        return prior.StartsWith("modified:",StringComparison.Ordinal)&&current.StartsWith("modified:",StringComparison.Ordinal)
            &&long.TryParse(prior.AsSpan(9),out var before)&&long.TryParse(current.AsSpan(9),out var after)&&after>before;
    }
    private void Save(Observation value)
    {
        try
        {
            var rows=Read().Where(row=>row.Component!=value.Component||row.ClientKey!=value.ClientKey).Prepend(value).Take(24).ToList();
            Directory.CreateDirectory(directory);var temporary=PathName+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temporary,JsonSerializer.Serialize(rows,Protocol.Json));File.Move(temporary,PathName,true);
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException){} // Availability persistence cannot invalidate working references.
    }
    private async Task<string?> Head(string url,CancellationToken token)
    {
        if(observed.TryGetValue(url,out var known))return known;
        _=PublicResourceDownloads.Maximum(new Uri(url));
        using var request=new HttpRequestMessage(HttpMethod.Head,url);
        request.Headers.UserAgent.ParseAdd("AzerothAICompanion-PublicRevisions/1.0");
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);
        if(response.StatusCode is System.Net.HttpStatusCode.MethodNotAllowed or System.Net.HttpStatusCode.NotImplemented)return observed[url]=null;
        response.EnsureSuccessStatusCode();
        if(response.RequestMessage?.RequestUri is {} final&&final.AbsoluteUri!=url)throw new InvalidDataException("Revision redirects are not followed.");
        // Do not open or read response content, even if a server attaches a body to HEAD.
        return observed[url]=PublicResourceDownloads.RevisionMarker(response.Headers.ETag?.ToString(),response.Content.Headers.LastModified);
    }
    private async Task<string> TerrainCommit(CancellationToken token)
    {
        const string url="https://api.github.com/repos/cjber/shortest-path-forever/git/ref/heads/main";
        using var request=new HttpRequestMessage(HttpMethod.Get,url);request.Headers.UserAgent.ParseAdd("AzerothAICompanion-PublicRevisions/1.0");
        using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token);response.EnsureSuccessStatusCode();
        if(response.RequestMessage?.RequestUri is {} final&&final.AbsoluteUri!=url)throw new InvalidDataException("Revision redirects are not followed.");
        if(response.Content.Headers.ContentLength>65536)throw new InvalidDataException("Oversized revision metadata.");
        await using var input=await response.Content.ReadAsStreamAsync(token);using var memory=new MemoryStream();var buffer=new byte[4096];int read;
        while((read=await input.ReadAsync(buffer,token))>0){if(memory.Length+read>65536)throw new InvalidDataException("Oversized revision metadata.");memory.Write(buffer,0,read);}
        using var json=JsonDocument.Parse(memory.ToArray());var sha=json.RootElement.GetProperty("object").GetProperty("sha").GetString()??"";
        if(sha.Length!=40||!sha.All(char.IsAsciiHexDigit))throw new InvalidDataException("Invalid terrain source revision.");return sha.ToLowerInvariant();
    }
    private static List<string> Urls(PublicResourceComponent component,CharacterState state,IReadOnlyList<PublicPoiPage> pages)=>component switch
    {
        PublicResourceComponent.MapTables=>new[]{"UiMap","UiMapAssignment","TaxiPathNode","AreaTrigger"}
            .Select(table=>$"https://wago.tools/db2/{table}/csv?build={state.Sections["client"].Data!["version"]}.{state.Sections["client"].Data!["build"]}").ToList(),
        PublicResourceComponent.ZonePois=>["https://undying.app/zones"],
        PublicResourceComponent.WorldArtwork=>new[]{"https://undying.app/zones"}.Concat(
            (PublicReferenceAssets.Current(component)?.Manifest.Sources??[]).Where(source=>new Uri(source.Url).Host=="efficient.games"
                &&new Uri(source.Url).AbsolutePath=="/wowf/world-map").Select(source=>source.Url).Take(1)).Distinct().ToList(),
        PublicResourceComponent.InstanceAtlas=>["https://foreverwowmap.com/data/instances.js"],
        PublicResourceComponent.FlightCatalogue=>["https://foreverquestlog.com/flight-paths/","https://foreverwowmap.com/flight-paths/"],
        PublicResourceComponent.FishingCatalogue=>[FishingReferences.SourceUrl],
        _=>[]
    };
    public async Task<PublicComponentCheck> CheckAsync(CharacterState state,PublicResourceComponent component,IReadOnlyList<PublicPoiPage> pages,
        IProgress<string>? progress=null,CancellationToken token=default)
    {
        var client=SqliteKnowledgeStore.ClientKey(state)??throw new InvalidOperationException("Select a character with game build information.");
        if(!Enum.IsDefined(component)||!PublicReferenceVersions.CanUse(state,LocalTerrain.Client))throw new InvalidDataException("Unsupported public revision context.");
        var info=PublicComponentUpdates.Describe(component,state);progress?.Report("Checking revision · "+info.Name);
        var installed=info.InstalledRevision;var markers=new Dictionary<string,string?>();PublicComponentState status;string detail;
        var firstSeen=new Dictionary<string,string?>();
        Dictionary<string,string?>? collected=null;
        if(component==PublicResourceComponent.TerrainTransport)
        {
            var commit=await TerrainCommit(token);markers["terrain-commit"]=commit;status=commit==PublicComponentUpdates.Revision(component)?PublicComponentState.Current:PublicComponentState.UpdateAvailable;
            detail=status==PublicComponentState.Current?"Source commit unchanged; no content fetched.":"A different public source commit is available.";
        }
        else
        {
            var urls=Urls(component,state,pages);if(urls.Count==0)throw new InvalidDataException("No public revision sources are configured.");
            var sources=PublicReferenceAssets.Supports(component)?PublicReferenceAssets.Current(component)?.Manifest.Sources??[]:PublicComponentUpdates.Sources(component);
            var baseline=new Dictionary<string,string?>();
            foreach(var url in urls)
            {
                markers[url]=await Head(url,token);
                var source=sources.FirstOrDefault(source=>source.Url==url);baseline[url]=source is null?null:PublicResourceDownloads.CapturedRevision(directory,source)
                    ??(bundledDirectory is null?null:PublicResourceDownloads.CapturedRevision(bundledDirectory,source));
            }
            var previous=Read().FirstOrDefault(row=>row.Component==component&&row.ClientKey==client&&row.InstalledRevision==installed);
            var verified=markers.All(pair=>pair.Value is not null&&pair.Value==baseline.GetValueOrDefault(pair.Key));
            // Keep the original comparable observation across launches. A past alert alone
            // cannot prove a change when headers disappear or the publisher rolls back.
            foreach(var (url,marker) in markers)
                firstSeen[url]=(previous?.FirstSeen??previous?.Markers)?.GetValueOrDefault(url)??marker;
            // HEAD and GET may expose different validators for the same bytes. Once a
            // fetch validated the content, do not offer that same HEAD revision again.
            collected=previous?.Collected;
            var changed=markers.Any(pair=>Changed(baseline[pair.Key]??firstSeen[pair.Key],pair.Value)
                &&pair.Value!=collected?.GetValueOrDefault(pair.Key));
            // These probes point at HTML indexes. A site rebuild can change their
            // validators without changing a single location, flight or image.
            var indexOnly=component is PublicResourceComponent.FlightCatalogue or PublicResourceComponent.ZonePois or PublicResourceComponent.WorldArtwork;
            status=changed&&!indexOnly?PublicComponentState.UpdateAvailable:component==PublicResourceComponent.FishingCatalogue&&FishingReferences.Current is null
                ?PublicComponentState.FetchAvailable:verified?PublicComponentState.Current:PublicComponentState.Unverified;
            detail=status switch
            {
                PublicComponentState.UpdateAvailable=>"Publisher revision changed. Select Fetch update to update this resource manually.",
                PublicComponentState.FetchAvailable=>"A public fishing catalogue is available but has not been collected. Fetch is optional.",
                PublicComponentState.Current=>"Publisher metadata matches the collected source; content was not downloaded or revalidated.",
                PublicComponentState.Unverified when changed&&indexOnly=>"The publisher page changed. A data update is unconfirmed. Choose Fetch data to check the content.",
                _=>"No comparable publisher revision is available. Saved data is retained; an explicit fetch can validate current content."
            };
        }
        var revision=PublicMapUpdates.Hash(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(markers,Protocol.Json)));
        var result=new PublicComponentCheck(component,client,installed,revision,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),status,detail);
        Save(new(component,client,installed,markers,status==PublicComponentState.UpdateAvailable,firstSeen,collected));new PublicComponentChecks(directory).Save(result);return result;
    }
    public async Task<List<PublicComponentCheck>> CheckAllAsync(CharacterState state,IReadOnlyList<PublicPoiPage> pages,IProgress<string>? progress=null,CancellationToken token=default)
    {
        var results=new List<PublicComponentCheck>();
        foreach(var component in Enum.GetValues<PublicResourceComponent>())
        {
            token.ThrowIfCancellationRequested();
            try{results.Add(await CheckAsync(state,component,pages,progress,token));}
            catch(Exception error) when(!token.IsCancellationRequested&&(error is HttpRequestException or IOException or JsonException or InvalidOperationException or TaskCanceledException))
            {
                var info=PublicComponentUpdates.Describe(component,state);var failure=new PublicComponentCheck(component,SqliteKnowledgeStore.ClientKey(state)!,info.InstalledRevision,"",
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds(),PublicComponentState.Failed,"Revision check unavailable; saved data retained. "+error.GetType().Name);
                new PublicComponentChecks(directory).Save(failure);results.Add(failure);
            }
        }
        return results;
    }
    public void CollectionCompleted(CharacterState state,PublicResourceComponent component)
    {
        var client=SqliteKnowledgeStore.ClientKey(state);var previous=Read().FirstOrDefault(row=>row.Component==component&&row.ClientKey==client);
        if(previous is not null)Save(previous with{InstalledRevision=PublicComponentUpdates.Describe(component,state).InstalledRevision,
            UpdateAvailable=false,FirstSeen=previous.Markers,Collected=previous.Markers});
    }
}
