using System.Text.Json;
using System.Text.RegularExpressions;

namespace AIAssistant.Core;

public enum PublicResourceComponent { TerrainTransport, MapTables, ZonePois, WorldArtwork, InstanceAtlas, FlightCatalogue, FishingCatalogue }
public enum PublicComponentState { Current, UpdateAvailable, FetchAvailable, Failed, Unverified }
public sealed record PublicComponentCheck(PublicResourceComponent Component,string ClientKey,string InstalledRevision,
    string SourceRevision,long CheckedAt,PublicComponentState State,string Detail);
public sealed record PublicComponentInfo(PublicResourceComponent Component,string Name,string InstalledVersion,
    string Compatibility,List<Citation> Sources,string InstalledRevision);

/// <summary>Availability receipts are separate from reference and character observation timestamps.</summary>
public sealed class PublicComponentChecks(string directory)
{
    private string PathName=>Path.Combine(directory,"PublicComponentChecks.json");
    public List<PublicComponentCheck> Read()
    {
        try
        {
            if(!File.Exists(PathName)||new FileInfo(PathName).Length>128*1024)return [];
            return (JsonSerializer.Deserialize<List<PublicComponentCheck>>(File.ReadAllText(PathName),Protocol.Json)??[])
                .Where(row=>row is not null&&Enum.IsDefined(row.Component)&&Enum.IsDefined(row.State)&&row.CheckedAt>0
                    &&row.CheckedAt<=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+300
                    &&row.ClientKey is {Length:>0 and <=100}&&row.InstalledRevision is {Length:<=200}
                    &&row.SourceRevision is {Length:<=200}&&row.Detail is {Length:<=2000}).Take(24).ToList();
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException){return [];}
    }
    public void Save(PublicComponentCheck check)
    {
        try
        {
            var rows=Read().Where(row=>row.Component!=check.Component||row.ClientKey!=check.ClientKey).Prepend(check).Take(24).ToList();
            Directory.CreateDirectory(directory);var temporary=PathName+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temporary,JsonSerializer.Serialize(rows,Protocol.Json));File.Move(temporary,PathName,true);
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException) { } // Status persistence cannot invalidate working map data.
    }
    public PublicComponentCheck? Find(PublicComponentInfo component,CharacterState? state)=>Read().FirstOrDefault(row=>
        row.Component==component.Component&&row.ClientKey==SqliteKnowledgeStore.ClientKey(state??new())
        &&row.InstalledRevision==component.InstalledRevision);
    public void RecordFailure(PublicResourceComponent component,CharacterState state,string detail)
    {
        var info=PublicComponentUpdates.Describe(component,state);
        Save(new(component,SqliteKnowledgeStore.ClientKey(state)??"",info.InstalledRevision,"",DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            PublicComponentState.Failed,detail.Length>2000?detail[..2000]:detail));
    }
    public void RecordAllCurrent(CharacterState state,bool retainedZones=false)
    {
        foreach(var component in Enum.GetValues<PublicResourceComponent>().Where(component=>!PublicReferenceAssets.Supports(component)))
        {
            if(component==PublicResourceComponent.ZonePois&&retainedZones)
            {
                RecordFailure(component,state,"A zone page is unavailable. The previous zone catalogue was retained.");
                continue;
            }
            var info=PublicComponentUpdates.Describe(component,state);
            Save(new(component,SqliteKnowledgeStore.ClientKey(state)??"",info.InstalledRevision,info.InstalledRevision,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds(),PublicComponentState.Current,"Checked against public source content."));
        }
    }
}

public static class PublicComponentUpdates
{
    private static readonly Lazy<List<PublicPoiSource>> bundledMapSources=new(()=>
    {
        using var stream=typeof(PublicComponentUpdates).Assembly.GetManifestResourceStream("Travel.reviewed-map-points.json")!;
        using var document=JsonDocument.Parse(stream);
        return document.RootElement.EnumerateArray().SelectMany(review=>review.GetProperty("sources").EnumerateArray()
            .Select(source=>new PublicPoiSource(source.GetProperty("url").GetString()!,source.GetProperty("sha256").GetString()!,review.GetProperty("reviewedAt").GetInt64())))
            .Where(source=>new Uri(source.Url).Host=="wago.tools"&&source.Sha256.Length==64&&source.Sha256.All(char.IsAsciiHexDigit))
            .GroupBy(source=>new Uri(source.Url).GetLeftPart(UriPartial.Path)).Select(group=>group.Last()).ToList();
    });
    internal static string Revision(PublicResourceComponent component)
    {
        if(PublicReferenceAssets.Supports(component))return PublicReferenceAssets.Current(component)?.Revision??"bundled:"+component;
        var current=PublicNavigationData.Current;
        if(component==PublicResourceComponent.TerrainTransport)return current?.Receipt.SourceCommit??LocalTerrain.Source.Split('/').Last();
        var sources=Sources(component);
        return sources.Count==0?"bundled:"+component:PublicMapUpdates.Hash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",
            sources.OrderBy(source=>source.Url).Select(source=>new Uri(source.Url).GetLeftPart(UriPartial.Path)+":"+source.Sha256))));
    }
    internal static List<PublicPoiSource> Sources(PublicResourceComponent component)
    {
        var current=PublicNavigationData.Current;if(current is null)return component==PublicResourceComponent.MapTables?bundledMapSources.Value:[];
        return current.Receipt.Sources.Concat(current.Pois.Sources).Where(source=>new Uri(source.Url).Host==
            (component==PublicResourceComponent.MapTables?"wago.tools":"undying.app"))
            .GroupBy(source=>new Uri(source.Url).GetLeftPart(UriPartial.Path)).Select(group=>group.Last()).ToList();
    }
    public static string Compatibility(CharacterState? state,string? sourceClient)
    {
        if(state is null||SqliteKnowledgeStore.ClientKey(state) is not {} game)return "Game build unavailable";
        if(sourceClient is null)return "Publisher build unspecified";
        if(game==sourceClient)return "Matches observed game build";
        if(!PublicReferenceVersions.CanUse(state,sourceClient))return "Unsupported client reference";
        var source=Version.Parse(sourceClient.Split('/')[1]);var current=Version.Parse(game.Split('/')[1]);
        return source.Major==current.Major&&source.Minor==current.Minor?"Same major/minor · usable reference":"Version differs · usable; update advised";
    }
    public static PublicComponentInfo Describe(PublicResourceComponent component,CharacterState? state)
    {
        if(PublicReferenceAssets.Supports(component))return PublicReferenceAssets.Describe(component,state);
        var current=PublicNavigationData.Current;
        var sourceClient=PublicNavigationData.SourceClient;
        var sources=Sources(component);
        if(component==PublicResourceComponent.TerrainTransport)
            return new(component,"Terrain & transport",sourceClient+"\nRevision "+Revision(component)[..12],Compatibility(state,sourceClient),
                [new("Shortest Path Forever",current?.Receipt.SourceUrl??LocalTerrain.Source)],Revision(component));
        if(component==PublicResourceComponent.MapTables)
        {
            var url=sources.FirstOrDefault()?.Url;
            var match=Regex.Match(url??"",@"[?&]build=(\d+\.\d+\.\d+)\.(\d+)(?:&|$)",RegexOptions.CultureInvariant);
            var client=match.Success?"Forever/"+match.Groups[1].Value+"/"+match.Groups[2].Value:LocalTerrain.Client;
            return new(component,"Map coordinates & client tables",current is null?LocalTerrain.Client+"\nTables reviewed for "+client:
                client+"\nUiMap, map frames, transport markers",Compatibility(state,current is null?LocalTerrain.Client:client),
                sources.Count>0?sources.Select(source=>new Citation(new Uri(source.Url).AbsolutePath.Split('/')[2],source.Url)).ToList():
                [new("Wago Tools client tables","https://wago.tools/db2/UiMap/csv?build=1.60.1.71139")],Revision(component));
        }
        return new(component,"Zone points of interest",current is null?"Bundled zone catalogue":
            "Fetched for "+current.Pois.ClientKey+"\n"+current.Pois.UpdatedMaps.Count+" zone pages",Compatibility(state,null),
            sources.Count>0?sources.Select(source=>new Citation(new Uri(source.Url).AbsolutePath.Split('/').Last(),source.Url)).ToList():
                [new("Undying zone POIs","https://undying.app/zones")],Revision(component));
    }
}

public sealed partial class PublicMapUpdates
{
    public async Task<PublicComponentCheck> CheckComponentAsync(string directory,CharacterState state,PublicResourceComponent component,
        IReadOnlyList<PublicPoiPage> pages,IProgress<string>? progress=null,CancellationToken token=default)
    {
        if(!Enum.IsDefined(component))throw new ArgumentOutOfRangeException(nameof(component));
        var key=SqliteKnowledgeStore.ClientKey(state)??throw new InvalidOperationException("Select a character with game build information.");
        if(!PublicReferenceVersions.CanUse(state,LocalTerrain.Client))throw new InvalidDataException("A supported Forever client is required.");
        var installed=PublicComponentUpdates.Revision(component);string sourceRevision;var missing=false;var changed=false;
        if(component==PublicResourceComponent.TerrainTransport)
        {
            progress?.Report("Checking terrain and transport source revision…");
            using var metadata=JsonDocument.Parse(await Download("https://api.github.com/repos/cjber/shortest-path-forever/commits/main",1024*1024,token));
            sourceRevision=metadata.RootElement.GetProperty("sha").GetString()??"";
            if(!Regex.IsMatch(sourceRevision,"^[a-f0-9]{40}$",RegexOptions.CultureInvariant))throw new InvalidDataException("Invalid public source revision.");
            changed=sourceRevision!=installed;
        }
        else
        {
            var client=state.Sections["client"].Data!;var version=client["version"]!.ToString();var build=client["build"]!.ToString();
            if(!build.All(char.IsAsciiDigit))throw new InvalidDataException("Invalid observed game build.");
            var urls=component==PublicResourceComponent.MapTables?new[]{"UiMap","UiMapAssignment","TaxiPathNode","AreaTrigger"}
                .Select(table=>$"https://wago.tools/db2/{table}/csv?build={version}.{build}").ToList():
                pages.DistinctBy(page=>page.MapId).Take(70).Where(page=>page.MapId>0&&page.Url.StartsWith("https://undying.app/zones/",StringComparison.Ordinal)).Select(page=>page.Url).ToList();
            if(urls.Count==0)throw new InvalidOperationException("No public zone sources are configured.");
            var expected=PublicComponentUpdates.Sources(component).ToDictionary(source=>new Uri(source.Url).GetLeftPart(UriPartial.Path),source=>source.Sha256);
            var revisions=new List<string>();
            foreach(var url in urls)
            {
                progress?.Report("Checking "+new Uri(url).AbsolutePath);
                var bytes=await Download(url,8*1024*1024,token);
                if(component==PublicResourceComponent.MapTables)PublicPoiUpdates.Csv(bytes);
                var hash=Hash(bytes);var path=new Uri(url).GetLeftPart(UriPartial.Path);revisions.Add(path+":"+hash);
                if(!expected.TryGetValue(path,out var prior))missing=true;else if(prior!=hash)changed=true;
            }
            sourceRevision=Hash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",revisions.Order())));
        }
        var result=new PublicComponentCheck(component,key,installed,sourceRevision,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            changed?PublicComponentState.UpdateAvailable:missing?PublicComponentState.FetchAvailable:PublicComponentState.Current,
            changed?"Public source has changed.":missing?"Source available; fetch to create a validated local generation.":"Public source matches the installed data.");
        new PublicComponentChecks(directory).Save(result);return result;
    }
    public async Task<PublicMapUpdateCheck> FetchComponentAsync(string directory,CharacterState state,PublicResourceComponent component,
        IReadOnlyList<PublicPoiPage> pages,IProgress<string>? progress=null,CancellationToken token=default)
    {
        var check=await CheckComponentAsync(directory,state,component,pages,progress,token);
        if(check.State==PublicComponentState.Current)return new(false,PublicNavigationData.Current?.Pois);
        progress?.Report("Fetching and validating the related public map dataset…");
        var result=await RefreshIfChangedAsync(directory,state,pages,progress,token);
        new PublicComponentChecks(directory).RecordAllCurrent(state,result.Snapshot?.RetainedZones==true);return result;
    }
}
