using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.IO.Compression;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class ReferenceAssetUpdater(HttpClient http,IReadOnlyList<MapDefinition>? worldSeeds=null)
{
    private readonly Dictionary<string,byte[]> bodies=[];
    private readonly List<PublicPoiSource> sources=[];
    private long bytesDownloaded;
    private static MatchCollection Matches(string text,string pattern)=>Regex.Matches(text,pattern,RegexOptions.Singleline|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    private static Match Match(string text,string pattern)=>Regex.Match(text,pattern,RegexOptions.Singleline|RegexOptions.CultureInvariant,TimeSpan.FromSeconds(2));
    private static string Text(string html)=>WebUtility.HtmlDecode(Regex.Replace(html,"<[^>]*>","",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1))).Trim();
    private async Task<byte[]> Download(string url,CancellationToken token)
    {
        if(bodies.TryGetValue(url,out var known))
        {if(!sources.Any(source=>source.Url==url))sources.Add(new(url,PublicMapUpdates.Hash(known),DateTimeOffset.UtcNow.ToUnixTimeSeconds()));return known;}
        if(bodies.Count>=400)throw new InvalidDataException("Public asset source count exceeds its bound.");
        var maximum=PublicResourceDownloads.Maximum(new Uri(url));
        using var response=await http.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);response.EnsureSuccessStatusCode();
        if(response.RequestMessage?.RequestUri is {} final&&final.AbsoluteUri!=url)PublicResourceDownloads.Maximum(final);
        if(response.Content.Headers.ContentLength>maximum)throw new InvalidDataException("Oversized public reference source.");
        await using var input=await response.Content.ReadAsStreamAsync(token);using var output=new MemoryStream();var buffer=new byte[32768];int read;
        while((read=await input.ReadAsync(buffer,token))>0)
        {bytesDownloaded+=read;if(output.Length+read>maximum||bytesDownloaded>192L*1024*1024)throw new InvalidDataException("Public asset download budget exceeded.");await output.WriteAsync(buffer.AsMemory(0,read),token);}
        var bytes=output.ToArray();bodies[url]=bytes;sources.Add(new(url,PublicMapUpdates.Hash(bytes),DateTimeOffset.UtcNow.ToUnixTimeSeconds()));return bytes;
    }
    private async Task<string> Html(string url,CancellationToken token)=>Encoding.UTF8.GetString(await Download(url,token));
    private static List<string> InitialSources(PublicResourceComponent component)=>component switch
    {
        PublicResourceComponent.WorldArtwork=>["https://undying.app/zones"],
        PublicResourceComponent.InstanceAtlas=>["https://foreverwowmap.com/data/instances.js"],
        PublicResourceComponent.FlightCatalogue=>["https://foreverquestlog.com/flight-paths/","https://foreverwowmap.com/flight-paths/"],
        PublicResourceComponent.FishingCatalogue=>[FishingReferences.SourceUrl],
        _=>throw new ArgumentOutOfRangeException(nameof(component))
    };
    internal async Task<PublicComponentCheck> Check(string directory,CharacterState state,PublicResourceComponent component,IProgress<string>? progress,CancellationToken token)
    {
        var key=SqliteKnowledgeStore.ClientKey(state)??throw new InvalidOperationException("Select a character with game build information.");
        var installed=PublicReferenceAssets.Current(component);var changed=false;
        foreach(var url in installed?.Manifest.Sources.Select(source=>source.Url).ToList()??InitialSources(component))
        {
            progress?.Report("Checking "+new Uri(url).Host+new Uri(url).AbsolutePath);
            var bytes=await Download(url,token);
            if(installed is not null&&installed.Manifest.Sources.First(source=>source.Url==url).Sha256!=PublicMapUpdates.Hash(bytes)){changed=true;break;}
        }
        var check=new PublicComponentCheck(component,key,installed?.Revision??"bundled:"+component,
            PublicMapUpdates.Hash(Encoding.UTF8.GetBytes(string.Join("\n",sources.Select(source=>source.Url+source.Sha256)))),DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            installed is null?PublicComponentState.FetchAvailable:changed?PublicComponentState.UpdateAvailable:PublicComponentState.Current,
            installed is null?"Public source available; fetch to validate a reusable local catalogue.":changed?"Public source content changed.":"All source content matches; original references retained.");
        new PublicComponentChecks(directory).Save(check);return check;
    }
    internal async Task<bool> Fetch(string directory,CharacterState state,PublicResourceComponent component,IProgress<string>? progress,CancellationToken token)
    {
        var check=await Check(directory,state,component,progress,token);if(check.State==PublicComponentState.Current)return false;
        sources.Clear(); // Availability probes are not source members of a replacement catalogue.
        progress?.Report("Fetching and validating "+component+"…");
        var result=component switch
        {
            PublicResourceComponent.WorldArtwork=>await World(state,progress,token),
            PublicResourceComponent.InstanceAtlas=>await Atlas(state,progress,token),
            PublicResourceComponent.FlightCatalogue=>await Flights(state,progress,token),
            PublicResourceComponent.FishingCatalogue=>await Fishing(state,token),
            _=>throw new ArgumentOutOfRangeException(nameof(component))
        };
        token.ThrowIfCancellationRequested();
        var ready=await Task.Run(()=>PublicReferenceAssets.Publish(directory,result.Manifest,result.Images,PublicMapImageCodec.Valid,token),token);
        new PublicComponentChecks(directory).Save(new(component,SqliteKnowledgeStore.ClientKey(state)!,ready.Revision,ready.Revision,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds(),PublicComponentState.Current,"Validated local catalogue activated. Failed updates retain the previous data."));return true;
    }
    private sealed record Candidate(ReferenceAssetManifest Manifest,Dictionary<string,byte[]> Images);
    private Candidate CandidateFor(CharacterState state,PublicResourceComponent component,string? client,List<MapDefinition> maps,Dictionary<string,byte[]> images,FlightReferenceCatalogue? flights=null,FishingReferenceCatalogue? fishing=null)
    {
        using var buffer=new MemoryStream();
        using(var archive=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        {
            foreach(var source in sources.DistinctBy(source=>source.Sha256))
            {using var output=archive.CreateEntry(source.Sha256+".bin",CompressionLevel.Fastest).Open();output.Write(bodies[source.Url]);}
            using var attribution=new StreamWriter(archive.CreateEntry("ATTRIBUTION.txt").Open());
            attribution.WriteLine("Public reference source snapshots; never executable input. Game/map artwork copyright Blizzard Entertainment. Dungeon diagrams include Exehn's Dungeon Journal references via Forever Map. Flight data retains Forever Quest Log's source/license page and declared client build. Publisher licenses and source links remain applicable.");
            if(fishing is not null)attribution.WriteLine("The Salty Bobber · https://thesaltybobber.com/forever/where-to-fish/ · Forever community catch logs. No explicit reuse license or exact source build declared. Locally retained public factual samples and original JSON for attribution/integrity; no permissive license implied. Sample counts are not guaranteed rates; pool type and coordinates are unspecified.");
            foreach(var source in sources)attribution.WriteLine(source.Url+" SHA-256 "+source.Sha256);
        }
        images.Add("sources.zip",buffer.ToArray());
        return new(new(1,component,SqliteKnowledgeStore.ClientKey(state)!,client,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),sources.ToList(),maps,flights,
            images.ToDictionary(pair=>pair.Key,pair=>PublicMapUpdates.Hash(pair.Value)),fishing),images);
    }
    private async Task<Candidate> Fishing(CharacterState state,CancellationToken token)
    {
        var catalogue=FishingReferences.Parse(await Download(FishingReferences.SourceUrl,token),worldSeeds??MapCatalog.WorldMaps);
        return CandidateFor(state,PublicResourceComponent.FishingCatalogue,null,[],[],fishing:catalogue);
    }
    private async Task<Candidate> World(CharacterState state,IProgress<string>? progress,CancellationToken token)
    {
        var seeds=(worldSeeds??MapCatalog.WorldMaps).ToDictionary(map=>map.Id,map=>map with{Points=[]});
        var index=await Html("https://undying.app/zones",token);
        var slugs=Matches(index,"href=\"/zones/([a-z0-9-]+)\"").Select(match=>match.Groups[1].Value).Distinct().ToList();
        if(slugs.Count is 0 or >100)throw new InvalidDataException("Public world-map index changed.");
        foreach(var slug in slugs)
        {
            var url="https://undying.app/zones/"+slug;progress?.Report("Reading world map · "+slug);
            var html=await Html(url,token);var id=Match(html,@"/maps/([1-9]\d{0,7})\.webp");if(!id.Success)continue;
            var mapId=int.Parse(id.Groups[1].Value,CultureInfo.InvariantCulture);
            if(!seeds.ContainsKey(mapId))
            {
                var name=Text(Match(html,"<h1[^>]*>(.*?)</h1>").Groups[1].Value);if(name.Length is 0 or >300)throw new InvalidDataException("Missing public map identity.");
                seeds.Add(mapId,new(mapId,name,$"https://undying.app/maps/{mapId}.webp",url,"",[]));
            }
        }
        if(seeds.Count>120)throw new InvalidDataException("World catalogue exceeds its bound.");
        var maps=new List<MapDefinition>();var images=new Dictionary<string,byte[]>();
        foreach(var seed in seeds.Values.OrderBy(map=>map.Id))
        {
            var source=seed.ImageSource;var sourceUrl=seed.SourceUrl;
            if(new Uri(source).Host=="efficient.games")
            {
                var page=await Html(sourceUrl,token);
                // Published serialized JSON strings, not executable client-side code.
                var decoded=page.Replace("\\\"","\"",StringComparison.Ordinal);
                var row=Match(decoded,"\\{\"i\":"+seed.Id+",.*?\"f\":\"([a-f0-9]{64}\\.jpg)\".*?\"w\":1002,\"h\":668\\}");
                if(!row.Success)throw new InvalidDataException("Replacement artwork metadata changed; prior artwork retained.");
                source="https://efficient.games/game-maps/wow/"+row.Groups[1].Value;
            }
            progress?.Report("Fetching artwork · "+seed.Name);var raw=await Download(source,token);
            var jpeg=await Task.Run(()=>PublicMapImageCodec.Convert(raw,world:true),token);images.Add(seed.Id+".jpg",jpeg);
            maps.Add(seed with{ImageSource=source,SourceUrl=sourceUrl,ArtSha256=PublicMapUpdates.Hash(jpeg),Points=[]});
        }
        return await Task.Run(()=>CandidateFor(state,PublicResourceComponent.WorldArtwork,null,maps,images),token);
    }
    private static string DeclaredClient(string build)
    {
        var match=Match(build,@"^(\d+\.\d+\.\d+)\.(\d+)$");
        return match.Success?"Forever/"+match.Groups[1].Value+"/"+match.Groups[2].Value:throw new InvalidDataException("Publisher game build is unspecified or invalid.");
    }
    private async Task<Candidate> Atlas(CharacterState state,IProgress<string>? progress,CancellationToken token)
    {
        var script=await Html("https://foreverwowmap.com/data/instances.js",token);
        const string prefix="window.ATLAS_INSTANCES = ";if(!script.TrimStart().StartsWith(prefix,StringComparison.Ordinal))throw new InvalidDataException("Instance atlas format changed.");
        using var document=JsonDocument.Parse(script.Trim()[prefix.Length..].TrimEnd(';'));var root=document.RootElement;
        var sourceBuild=root.GetProperty("source").GetProperty("forever_build").GetString()!;var sourceClient=DeclaredClient(sourceBuild);
        var currentClient=state.Sections["client"].Data!;var table=$"https://wago.tools/db2/Map/csv?build={currentClient["version"]}.{currentClient["build"]}";
        var identities=PublicPoiUpdates.Csv(await Download(table,token)).ToDictionary(row=>row["ID"],row=>row.GetValueOrDefault("InstanceType"));
        var instances=root.GetProperty("instances");if(instances.GetArrayLength() is 0 or >100)throw new InvalidDataException("Invalid instance count.");
        var maps=new List<MapDefinition>();var images=new Dictionary<string,byte[]>();
        foreach(var instance in instances.EnumerateArray())
        {
            var slug=instance.GetProperty("id").GetString()!;if(!Match(slug,"^[a-z0-9-]{1,120}$").Success)throw new InvalidDataException("Invalid instance slug.");
            var sourceKind=instance.GetProperty("kind").GetString();if(sourceKind is not ("raid" or "dungeon"))continue;
            var name=instance.GetProperty("name").GetString()!;var raid=sourceKind=="raid";var kind=raid?"Raid":"Dungeon";
            var gameId=instance.GetProperty("mapID").GetInt32();var parent=instance.GetProperty("parentZone").GetInt32();
            if(!identities.TryGetValue(gameId.ToString(CultureInfo.InvariantCulture),out var type)||type!=(raid?"2":"1"))throw new InvalidDataException("Published instance identity does not match the observed client tables.");
            var path=instance.GetProperty("image").GetString()!;if(!Match(path,"^instances/[a-z0-9-]+\\.webp$").Success)throw new InvalidDataException("Unsupported atlas image address.");
            var url="https://foreverwowmap.com/"+path;progress?.Report("Fetching dungeon maps · "+name);var raw=await Download(url,token);
            var floors=instance.GetProperty("floors");if(floors.GetArrayLength() is 0 or >32)throw new InvalidDataException("Invalid instance floors.");var index=0;
            var floorIds=floors.EnumerateArray().Select(floor=>floor.GetProperty("uiMapID").GetInt32()).ToHashSet();
            var placed=instance.GetProperty("bosses").EnumerateArray().Where(boss=>floorIds.Contains(boss.GetProperty("floor").GetInt32())).Select(boss=>boss.GetProperty("name").GetString()!).ToHashSet();
            var unplaced=instance.GetProperty("encounters").EnumerateArray().Select(encounter=>encounter.GetProperty("name").GetString()!).Except(placed).ToList();
            foreach(var floor in floors.EnumerateArray())
            {
                index++;var label=floor.GetProperty("name").GetString()!;var hash=SHA256.HashData(Encoding.UTF8.GetBytes(slug+":"+index));
                var id=1_000_000_000+(int)(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(hash)%900_000_000);
                var existing=InstanceMapCatalog.Maps.Where(map=>map.Instance!.GameMapId==gameId&&map.Instance.Floor==index).ToList();
                var matching=existing.Where(map=>map.Instance!.Slug==slug).ToList();
                if(matching.Count==1)id=matching[0].Id;
                else if(existing.Count==1)id=existing[0].Id; // Preserve a unique floor identity across publisher slug changes.
                var crop=new Rectangle(0,floor.GetProperty("y0").GetInt32(),floor.GetProperty("w").GetInt32(),floor.GetProperty("h").GetInt32());
                var jpeg=await Task.Run(()=>PublicMapImageCodec.Convert(raw,crop),token);images.Add(id+".jpg",jpeg);
                var floorId=floor.GetProperty("uiMapID").GetInt32();var points=new List<MapPoi>();var number=0;
                foreach(var boss in instance.GetProperty("bosses").EnumerateArray())
                {
                    var bossNumber=number++;if(boss.GetProperty("floor").GetInt32()!=floorId)continue;
                    points.Add(new("instance:"+slug+":boss:"+bossNumber,id,boss.GetProperty("name").GetString()!,"Boss",boss.GetProperty("x").GetDouble()/100,
                        boss.GetProperty("y").GetDouble()/100,"Forever Map · Blizzard / Exehn", "https://foreverwowmap.com/#d="+slug,
                        label+". Published reference from Forever "+sourceBuild+"; diagram position, not a player observation."));
                }
                maps.Add(new(id,kind+" · "+name+(floors.GetArrayLength()>1?" — "+label:""),url,"https://foreverwowmap.com/#d="+slug,PublicMapUpdates.Hash(jpeg),points,
                    new(slug,name,kind,gameId,parent,index,label,sourceClient,sourceBuild,unplaced,floorId)));
            }
        }
        return await Task.Run(()=>CandidateFor(state,PublicResourceComponent.InstanceAtlas,sourceClient,maps,images),token);
    }
    private async Task<Candidate> Flights(CharacterState state,IProgress<string>? progress,CancellationToken token)
    {
        const string root="https://foreverquestlog.com";const string coordsUrl="https://foreverwowmap.com/flight-paths/";
        var index=await Html(root+"/flight-paths/",token);var version=Match(index,@"Data from game build (\d+\.\d+\.\d+\.\d+)");
        var license=await Html(root+"/data-sources/",token);if(!license.Contains("GPL",StringComparison.Ordinal))throw new InvalidDataException("Flight source/license format changed.");
        if(!version.Success)throw new InvalidDataException("Flight publisher build is missing.");var sourceClient=DeclaredClient(version.Groups[1].Value);
        var coordinateRows=Matches(await Html(coordsUrl,token),"<tr[^>]*>(.*?)</tr>").Select(row=>
        {
            var cells=Matches(row.Groups[1].Value,"<td[^>]*>(.*?)</td>").Select(cell=>Text(cell.Groups[1].Value)).ToArray();
            var location=Match(row.Value,@"/way #(\d+) ([\d.]+) ([\d.]+)");return (Cells:cells,Location:location);
        }).Where(row=>row.Cells.Length>=5&&row.Location.Success).ToList();
        var ids=Matches(index,"href=\"/flight-paths/([1-9]\\d{0,8})/\"").Select(match=>match.Groups[1].Value).Distinct().ToList();
        if(ids.Count is 0 or >512)throw new InvalidDataException("Flight index count is invalid.");var flights=new List<FlightReference>();
        foreach(var id in ids)
        {
            var url=root+"/flight-paths/"+id+"/";progress?.Report("Fetching flight catalogue · "+id);var html=await Html(url,token);
            if(!html.Contains("Data from game build "+version.Groups[1].Value,StringComparison.Ordinal))throw new InvalidDataException("Mixed flight source builds.");
            var name=Text(Match(html,"<h1[^>]*>(.*?)</h1>").Groups[1].Value);
            var master=Text(Match(html,"Speak to flight master <a[^>]*>(.*?)</a>").Groups[1].Value);
            var access=LocalNavigationPlanner.Travel.Nodes.FirstOrDefault(node=>node.Mode=="Flight"&&node.AccessToken=="flight:"+id);
            if(master.Length==0&&access is null)continue; // Unidentified client-table rows are not ordinary public flight services.
            var faction=Text(Match(html,"<span class=\"badge(?: [a-z]+)?\">(Alliance|Horde|Neutral)</span>").Groups[1].Value);
            if(faction.Length==0&&html.Contains("flight point open to both factions",StringComparison.Ordinal))faction="Neutral";
            if(faction.Length==0)throw new InvalidDataException("Flight faction metadata changed.");
            var matches=coordinateRows.Where(row=>row.Cells[2]==faction&&(master.Length>0?row.Cells[1]==master:row.Cells[0].Split(',')[0].Trim()==name)).ToList();
            int? map=null;double? x=null,y=null;
            if(matches.Count==1){map=int.Parse(matches[0].Location.Groups[1].Value,CultureInfo.InvariantCulture);x=double.Parse(matches[0].Location.Groups[2].Value,CultureInfo.InvariantCulture)/100;y=double.Parse(matches[0].Location.Groups[3].Value,CultureInfo.InvariantCulture)/100;}
            var connections=new List<ReferenceFlightConnection>();var table=Match(html,"<section id=\"flights\">(.*?)</section>").Groups[1].Value;
            foreach(Match row in Matches(table,"<tr[^>]*>(.*?)</tr>"))
            {
                var destination=Match(row.Value,"href=\"/flight-paths/([1-9]\\d{0,8})/\"");var fare=Match(row.Value,"data-sort=\"(-?\\d+)\"");
                if(destination.Success)connections.Add(new("flight:"+destination.Groups[1].Value,fare.Success?long.Parse(fare.Groups[1].Value,CultureInfo.InvariantCulture):-1));
            }
            var expected=Match(html,"<span>(\\d+) direct flights?</span>");
            if(!expected.Success||connections.Count!=int.Parse(expected.Groups[1].Value,CultureInfo.InvariantCulture))throw new InvalidDataException("Flight connections are incomplete or malformed.");
            flights.Add(new("flight:"+id,name,master,faction,map,x,y,connections,url,map is null?null:coordsUrl,access?.ClassToken is {Length:>0} restriction?restriction:null));
        }
        // A bare TaxiNodes row is not a public service. Retain the existing reviewed
        // boundary: require an identified master or an established transport endpoint.
        var established=LocalNavigationPlanner.Travel.Nodes.Where(node=>node.Mode=="Flight").Select(node=>node.AccessToken).ToHashSet();
        var eligible=flights.Where(flight=>flight.FlightMaster.Length>0||established.Contains(flight.Id)).Select(flight=>flight.Id).ToHashSet();
        flights=flights.Where(flight=>eligible.Contains(flight.Id)).Select(flight=>flight with{Connections=flight.Connections.Where(edge=>eligible.Contains(edge.To)).ToList()}).ToList();
        var client=sourceClient.Split('/');var catalogue=new FlightReferenceCatalogue("Forever",client[1],client[2],DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            [new("Forever Quest Log flight tables",root+"/flight-paths/"),new("Flight coordinates",coordsUrl),new("Sources and licenses",root+"/data-sources/")],flights);
        return await Task.Run(()=>CandidateFor(state,PublicResourceComponent.FlightCatalogue,sourceClient,[],[],catalogue),token);
    }
}
