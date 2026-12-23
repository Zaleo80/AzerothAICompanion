using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed record PublicMapReceipt(int Schema,string ClientKey,string SourceCommit,string SourceUrl,long RetrievedAt,
    Dictionary<string,string> Files,PublicPoiSource ArchiveSource,List<PublicPoiSource> Sources);
public sealed record PublicMapUpdateCheck(bool Updated,PublicPoiSnapshot? Snapshot);

internal sealed class PublicNavigationSet(LocalTerrain terrain,LocalTravelData travel,PublicPoiSnapshot pois,PublicMapReceipt receipt)
{
    internal LocalTerrain Terrain{get;}=terrain;
    internal LocalTravelData Travel{get;}=travel;
    internal PublicPoiSnapshot Pois{get;}=pois;
    internal PublicMapReceipt Receipt{get;}=receipt;
    // Searches retain the immutable set through their async scope. Reclaim a retired reader
    // only after those scopes are unreachable, rather than closing an archive under a solver.
    ~PublicNavigationSet(){try{Terrain.Dispose();}catch{}}
}

/// <summary>One immutable dataset per solve. Retired readers stay open for existing local searches.</summary>
public static class PublicNavigationData
{
    private static PublicNavigationSet? active;
    private sealed class Context(PublicNavigationSet? value){internal PublicNavigationSet? Value=value;}
    private static readonly System.Threading.AsyncLocal<Context?> scoped=new();
    internal static PublicNavigationSet? Current=>scoped.Value is {} context?context.Value:Volatile.Read(ref active);
    public static string Revision=>Current is {} value?value.Receipt.Files.GetValueOrDefault("world-navigation.zip","")+value.Receipt.Files.GetValueOrDefault("travel.json",""):"bundled";
    public static string SourceClient=>Current?.Receipt.ClientKey??LocalTerrain.Client;
    internal static IDisposable Use(PublicNavigationSet? value)
    {var prior=scoped.Value;scoped.Value=new(value);return new Scope(()=>scoped.Value=prior);}
    internal static IDisposable Pin()=>Use(Current);
    private sealed class Scope(Action restore):IDisposable{public void Dispose()=>restore();}
    internal static void Activate(PublicNavigationSet value)
    {if(scoped.Value is {} context){context.Value=value;return;}Interlocked.Exchange(ref active,value);}
    public static PublicPoiSnapshot? Load(string directory,string? bundledDirectory=null)
    {
        PublicNavigationSet? selected=null;
        foreach(var location in new[]{directory,bundledDirectory}.OfType<string>())
        {
            foreach(var name in new[]{"current.json","previous.json"})
            {
                try
                {
                    var root=Path.Combine(location,"PublicMapReferences");var pointer=Path.Combine(root,name);if(!File.Exists(pointer))continue;
                    var generation=File.ReadAllText(pointer);if(!Guid.TryParseExact(generation,"N",out _))continue;
                    var value=PublicMapUpdates.Open(Path.Combine(root,generation));
                    if(selected is null||value.Receipt.RetrievedAt>selected.Receipt.RetrievedAt){selected?.Terrain.Dispose();selected=value;}
                    else value.Terrain.Dispose();
                    break;
                }
                catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or OverflowException){ }
            }
        }
        if(selected is not null)Activate(selected);
        return selected?.Pois;
    }
}

/// <summary>Downloads immutable public source, reads literal data, stages and validates before atomic activation.</summary>
public sealed partial class PublicMapUpdates(HttpClient http)
{
    internal static void Prune(string root)
    {
        var retained=new HashSet<string>();
        foreach(var name in new[]{"current.json","previous.json"})
            try{if(File.Exists(Path.Combine(root,name)))retained.Add(File.ReadAllText(Path.Combine(root,name)));}catch(IOException){}
        var prefix=Path.GetFullPath(root)+Path.DirectorySeparatorChar;
        foreach(var path in Directory.EnumerateDirectories(root))
        {
            var name=Path.GetFileName(path);
            if(!Guid.TryParseExact(name,"N",out _)||retained.Contains(name)||!Path.GetFullPath(path).StartsWith(prefix,StringComparison.OrdinalIgnoreCase)
                ||(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)continue;
            try{Directory.Delete(path,true);}catch(Exception error) when(error is IOException or UnauthorizedAccessException){} // An old reader may still hold this generation.
        }
    }
    private static bool Allowed(Uri uri)=>uri.Scheme=="https"&&uri.UserInfo.Length==0&&uri.Host is "api.github.com" or "codeload.github.com" or "wago.tools" or "undying.app";
    private async Task<byte[]> Download(string url,int maximum,CancellationToken token)
    {
        if(!Uri.TryCreate(url,UriKind.Absolute,out var uri)||!Allowed(uri))throw new InvalidDataException("Unsupported public map source.");
        using var response=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token);response.EnsureSuccessStatusCode();
        if(response.RequestMessage?.RequestUri is {} final&&!Allowed(final))throw new InvalidDataException("Unsupported public map redirect.");
        if(response.Content.Headers.ContentLength>maximum)throw new InvalidDataException("Oversized public map source.");
        await using var input=await response.Content.ReadAsStreamAsync(token);using var output=new MemoryStream();var buffer=new byte[65536];int count;
        while((count=await input.ReadAsync(buffer,token))>0){if(output.Length+count>maximum)throw new InvalidDataException("Public map source exceeds its size limit.");await output.WriteAsync(buffer.AsMemory(0,count),token);}return output.ToArray();
    }
    internal static string Hash(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public async Task<PublicMapUpdateCheck> RefreshIfChangedAsync(string directory,CharacterState state,IReadOnlyList<PublicPoiPage> pages,IProgress<string>? progress=null,CancellationToken token=default)
    {
        progress?.Report("Checking public resource updates…");
        using var metadata=JsonDocument.Parse(await Download("https://api.github.com/repos/cjber/shortest-path-forever/commits/main",1024*1024,token));
        var commit=metadata.RootElement.GetProperty("sha").GetString()??"";
        if(!Regex.IsMatch(commit,"^[a-f0-9]{40}$",RegexOptions.CultureInvariant))throw new InvalidDataException("Invalid public source revision.");
        var current=PublicNavigationData.Current;
        if(current is null||current.Receipt.SourceCommit!=commit)return new(true,await RefreshAsync(directory,state,pages,progress,token));
        var client=state.Sections.GetValueOrDefault("client")?.Data;var version=client?["version"]?.ToString();var build=client?["build"]?.ToString();
        if(!PublicReferenceVersions.CanUse(state,LocalTerrain.Client)||build is not {Length:>0}||!build.All(char.IsAsciiDigit))throw new InvalidDataException("A supported selected character's version is required.");
        var expected=current.Pois.Sources.Concat(current.Receipt.Sources).GroupBy(source=>new Uri(source.Url).GetLeftPart(UriPartial.Path)).ToDictionary(group=>group.Key,group=>group.Last().Sha256);
        var urls=new[]{"UiMap","UiMapAssignment","TaxiPathNode","AreaTrigger"}.Select(table=>$"https://wago.tools/db2/{table}/csv?build={version}.{build}")
            .Concat(pages.DistinctBy(page=>page.MapId).Take(70).Select(page=>page.Url)).ToList();
        foreach(var url in urls)
        {
            progress?.Report("Checking public resource updates · "+new Uri(url).AbsolutePath);
            var bytes=await Download(url,8*1024*1024,token);
            if(!expected.TryGetValue(new Uri(url).GetLeftPart(UriPartial.Path),out var hash)||Hash(bytes)!=hash)
                return new(true,await RefreshAsync(directory,state,pages,progress,token));
        }
        return new(false,current.Pois);
    }
    private static string FileHash(string path){using var input=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();}
    internal static List<TerrainFrame> Frames(byte[] csv)
    {
        double Number(Dictionary<string,string> row,string key)=>double.TryParse(row.GetValueOrDefault(key),NumberStyles.Float,CultureInfo.InvariantCulture,out var number)&&double.IsFinite(number)?number:throw new InvalidDataException("Invalid public map frame field: "+key);
        return PublicPoiUpdates.Csv(csv).Where(row=>Number(row,"UiMin_0")==0&&Number(row,"UiMin_1")==0&&Number(row,"UiMax_0")==1&&Number(row,"UiMax_1")==1
            &&Number(row,"Region_3")>Number(row,"Region_0")&&Number(row,"Region_4")>Number(row,"Region_1"))
            .Select(row=>new TerrainFrame((int)Number(row,"UiMapID"),(int)Number(row,"MapID"),Number(row,"Region_0"),Number(row,"Region_1"),Number(row,"Region_3"),Number(row,"Region_4"))).DistinctBy(frame=>frame.Id).ToList();
    }
    internal static PublicNavigationSet Open(string directory)
    {
        T Read<T>(string name,int maximum){var path=Path.Combine(directory,name);if(new FileInfo(path).Length>maximum)throw new InvalidDataException("Oversized public map metadata.");return JsonSerializer.Deserialize<T>(File.ReadAllText(path),Protocol.Json)??throw new InvalidDataException("Missing public map metadata.");}
        var receipt=Read<PublicMapReceipt>("receipt.json",128*1024);
        if(receipt.Schema!=1||receipt.RetrievedAt<=0||!Regex.IsMatch(receipt.SourceCommit??"", "^[a-f0-9]{40}$",RegexOptions.CultureInvariant)
            ||receipt.SourceUrl!="https://github.com/cjber/shortest-path-forever/tree/"+receipt.SourceCommit||receipt.Files is null||receipt.Files.Count!=9
            ||receipt.ArchiveSource is null||receipt.ArchiveSource.RetrievedAt<=0||receipt.ArchiveSource.Url!="https://codeload.github.com/cjber/shortest-path-forever/zip/"+receipt.SourceCommit)throw new InvalidDataException("Invalid public navigation provenance.");
        foreach(var name in new[]{"world-navigation.zip","manifest.json","travel.json","pois.json","source.zip","LICENSE","THIRD_PARTY.md","UiMap.csv","UiMapAssignment.csv"})
        {
            var path=Path.Combine(directory,name);if(!File.Exists(path)||new FileInfo(path).Length>160L*1024*1024||!receipt.Files.TryGetValue(name,out var expected)||FileHash(path)!=expected)throw new InvalidDataException("Public navigation integrity check failed: "+name);
        }
        if(receipt.ArchiveSource.Sha256!=receipt.Files["source.zip"])throw new InvalidDataException("Public source receipt mismatch.");
        if(receipt.Sources is not {Count:2}||receipt.Sources.Any(source=>source is null||!Uri.TryCreate(source.Url,UriKind.Absolute,out var uri)||!Allowed(uri)||uri.Host!="wago.tools"
            ||!Regex.IsMatch(uri.AbsolutePath,@"^/db2/(UiMap|UiMapAssignment)/csv$",RegexOptions.CultureInvariant)
            ||!receipt.Files.TryGetValue(uri.AbsolutePath.Split('/')[2]+".csv",out var hash)||hash!=source.Sha256||source.RetrievedAt<=0))throw new InvalidDataException("Invalid public frame source receipts.");
        var manifest=Read<TerrainManifest>("manifest.json",1024*1024);var travel=Read<LocalTravelData>("travel.json",8*1024*1024);var pois=Read<PublicPoiSnapshot>("pois.json",16*1024*1024);
        if(manifest is not {Schema:1,Maps:{Count:>0 and <=8},Frames:{Count:>0 and <=1000}}||manifest.ClientKey!=receipt.ClientKey||manifest.SourceCommit!=receipt.SourceCommit||manifest.SourceUrl!=receipt.SourceUrl||manifest.OutputSha256!=receipt.Files["world-navigation.zip"]
            ||travel.ClientKey!=receipt.ClientKey||!ValidTravel(travel,manifest)||!PublicPoiUpdates.Valid(pois))throw new InvalidDataException("Inconsistent public navigation dataset.");
        var terrain=new LocalTerrain(File.OpenRead(Path.Combine(directory,"world-navigation.zip")),manifest);
        try{terrain.ValidateArchive();return new(terrain,travel,pois with{Points=pois.Points.Select(pin=>pin with{ReviewedPublicReference=true}).ToList()},receipt);}
        catch{terrain.Dispose();throw;}
    }
    internal static bool ValidTravel(LocalTravelData travel,TerrainManifest manifest)
    {
        bool Url(string value)=>Uri.TryCreate(value,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&uri.Host=="github.com"&&uri.AbsolutePath.StartsWith("/cjber/shortest-path-forever/",StringComparison.Ordinal);
        bool Faction(string value)=>value is "Any" or "Neutral" or "Alliance" or "Horde";
        if(travel.Nodes is not {Count:>0 and <=10000}||travel.Edges is not {Count:>0 and <=50000}||travel.MapPoints is not {Count:<=10000}
            ||travel.Nodes.Any(node=>node is null||string.IsNullOrWhiteSpace(node.Id)||node.Id.Length>200||string.IsNullOrWhiteSpace(node.Name)||node.Name.Length>300
                ||node.Position is null||!double.IsFinite(node.Position.X)||!double.IsFinite(node.Position.Y)||node.Position.Z is {} z&&!double.IsFinite(z)
                ||Math.Abs(node.Position.X)>100000||Math.Abs(node.Position.Y)>100000||!Faction(node.Faction)||!Url(node.SourceUrl)
                ||node.Mode is not ("Flight" or "Boat" or "Zeppelin" or "Portal" or "Tram")||!manifest.Maps.Any(map=>map.Id==node.Position.Map)
                ||node.Mode=="Flight"&&node.AccessToken!="flight:"+node.Id.Replace("spf:flight:","",StringComparison.Ordinal)))return false;
        var nodes=travel.Nodes.ToDictionary(node=>node.Id);if(nodes.Count!=travel.Nodes.Count)return false;
        if(travel.Edges.Any(edge=>edge is null||!nodes.ContainsKey(edge.From)||!nodes.ContainsKey(edge.To)||edge.Mode is not ("Flight" or "Boat" or "Zeppelin" or "Portal" or "Tram")
            ||!double.IsFinite(edge.Seconds)||edge.Seconds<=0||!double.IsFinite(edge.BoardingWaitSeconds)||edge.BoardingWaitSeconds<0||edge.CostCopper< -1||!Faction(edge.Faction)||!Url(edge.SourceUrl)||edge.Requirements is null
            ||edge.Mode=="Flight"&&(!edge.Requirements.Contains(nodes[edge.From].AccessToken)||!edge.Requirements.Contains(nodes[edge.To].AccessToken))
            ||edge.Mode=="Portal"&&(!nodes[edge.From].AccessToken.StartsWith("portal:fixed:",StringComparison.Ordinal)||!edge.Requirements.Contains(nodes[edge.From].AccessToken))))return false;
        return travel.Edges.Select(edge=>edge.Id).Distinct().Count()==travel.Edges.Count&&travel.MapPoints.All(pin=>pin.Valid&&Faction(pin.Faction??"")&&pin.Category is "Boat" or "Zeppelin" or "Portal" or "Tram");
    }
    public async Task<PublicPoiSnapshot> RefreshAsync(string directory,CharacterState state,IReadOnlyList<PublicPoiPage> pages,IProgress<string>? progress=null,CancellationToken token=default)
    {
        progress?.Report("Updating public maps · checking source revision");
        var metadata=await Download("https://api.github.com/repos/cjber/shortest-path-forever/commits/main",1024*1024,token);
        using var revision=JsonDocument.Parse(metadata);var commit=revision.RootElement.GetProperty("sha").GetString()??"";
        if(!Regex.IsMatch(commit,"^[a-f0-9]{40}$",RegexOptions.CultureInvariant))throw new InvalidDataException("Invalid public source revision.");
        var url="https://codeload.github.com/cjber/shortest-path-forever/zip/"+commit;
        progress?.Report("Updating public maps · downloading terrain and transport source");
        var bytes=await Download(url,160*1024*1024,token);
        var client=state.Sections.GetValueOrDefault("client")?.Data;var version=client?["version"]?.ToString();var build=client?["build"]?.ToString();
        if(!Version.TryParse(version,out _)||string.IsNullOrWhiteSpace(build)||!build.All(char.IsAsciiDigit))throw new InvalidDataException("A supported selected character's version is required.");
        var frameUrl=$"https://wago.tools/db2/UiMapAssignment/csv?build={version}.{build}";var frameBytes=await Download(frameUrl,8*1024*1024,token);
        var nameUrl=$"https://wago.tools/db2/UiMap/csv?build={version}.{build}";var nameBytes=await Download(nameUrl,8*1024*1024,token);
        var names=PublicPoiUpdates.Csv(nameBytes).ToDictionary(row=>int.Parse(row["ID"],CultureInfo.InvariantCulture),row=>row["Name_lang"]);
        var frames=Frames(frameBytes);var root=Path.Combine(directory,"PublicMapReferences");Directory.CreateDirectory(root);var generation=Guid.NewGuid().ToString("N");var staged=Path.Combine(root,generation);Directory.CreateDirectory(staged);
        // All parsing/conversion is CPU-bound managed code, away from the map's UI thread.
        PublicNavigationSet? ready=null;
        try
        {
            File.WriteAllBytes(Path.Combine(staged,"UiMap.csv"),nameBytes);File.WriteAllBytes(Path.Combine(staged,"UiMapAssignment.csv"),frameBytes);
            var prepared=await Task.Run(()=>Prepare(staged,bytes,commit,url,frames,names,token,progress),token);
            var prior=PublicNavigationData.Current;
            var pois=await new PublicPoiUpdates(http).RefreshAsync(state,pages,progress,token,prepared.Travel.MapPoints,prepared.Sources,
                prior?.Receipt.SourceCommit!=commit?prior?.Pois:null);
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();File.WriteAllText(Path.Combine(staged,"pois.json"),JsonSerializer.Serialize(pois,Protocol.Json));
            var files=new[]{"world-navigation.zip","manifest.json","travel.json","pois.json","source.zip","LICENSE","THIRD_PARTY.md","UiMap.csv","UiMapAssignment.csv"}.ToDictionary(name=>name,name=>FileHash(Path.Combine(staged,name)));
            var receipt=new PublicMapReceipt(1,prepared.ClientKey,commit,prepared.SourceUrl,now,files,new(url,files["source.zip"],now),[new(frameUrl,Hash(frameBytes),now),new(nameUrl,Hash(nameBytes),now)]);
            File.WriteAllText(Path.Combine(staged,"receipt.json"),JsonSerializer.Serialize(receipt,Protocol.Json));
            progress?.Report("Updating public maps · validating complete dataset");ready=await Task.Run(()=>Open(staged),token);token.ThrowIfCancellationRequested();
            var pointer=Path.Combine(root,"current.json");var temporary=Path.Combine(root,"."+generation+".tmp");File.WriteAllText(temporary,generation);
            if(File.Exists(pointer))File.Copy(pointer,Path.Combine(root,"previous.json"),true);File.Move(temporary,pointer,true);PublicNavigationData.Activate(ready);
            try{Prune(root);}catch(Exception error) when(error is IOException or UnauthorizedAccessException){}
            return pois.RetainedZones?ready.Pois with{RetainedZones=true}:ready.Pois;
        }
        catch
        {
            ready?.Terrain.Dispose();
            if(Path.GetFullPath(staged).StartsWith(Path.GetFullPath(root)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
                try{Directory.Delete(staged,true);}catch(Exception error) when(error is IOException or UnauthorizedAccessException){}
            throw; // The previous pointer and in-memory dataset remain untouched on failure.
        }
    }
    internal static (string ClientKey,string SourceUrl,LocalTravelData Travel,List<PublicPoiSource> Sources) Prepare(string directory,byte[] source,string commit,string url,List<TerrainFrame> frames,IReadOnlyDictionary<int,string> names,CancellationToken token,IProgress<string>? progress)
    {
        File.WriteAllBytes(Path.Combine(directory,"source.zip"),source);using var archive=new ZipArchive(new MemoryStream(source),ZipArchiveMode.Read);
        if(archive.Entries.Count is <1 or >20000||archive.Entries.Sum(entry=>entry.Length)>512L*1024*1024)throw new InvalidDataException("Public source archive exceeds its bounds.");
        var prefix="shortest-path-forever-"+commit+"/";
        var navHeader=PublicTerrainImport.Text(archive.Entries.FirstOrDefault(entry=>entry.FullName==prefix+"Nav/Nav0.lua")??throw new InvalidDataException("Public walking data is missing."));
        var match=Regex.Match(navHeader,@"Source: local wowf (\d+\.\d+\.\d+)\.(\d+),",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
        if(!match.Success)throw new InvalidDataException("Unknown public terrain client provenance.");var client="Forever/"+match.Groups[1].Value+"/"+match.Groups[2].Value;
        foreach(var header in archive.Entries.Where(entry=>Regex.IsMatch(entry.FullName,@"/Nav/Nav\d+\.lua$",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1))))
            if(!PublicTerrainImport.Text(header).Contains("Source: local wowf "+match.Groups[1].Value+"."+match.Groups[2].Value+",",StringComparison.Ordinal))throw new InvalidDataException("Mixed public terrain source versions.");
        var sourceUrl="https://github.com/cjber/shortest-path-forever/tree/"+commit;var path=Path.Combine(directory,"world-navigation.zip");List<TerrainMap> maps;
        using(var output=ZipFile.Open(path,ZipArchiveMode.Create))maps=PublicTerrainImport.Convert(archive,prefix,output,token,progress);
        frames=frames.Where(frame=>maps.Any(map=>map.Id==frame.Map)).ToList();
        var terrain=new TerrainManifest(1,client,commit,sourceUrl,frames,maps,FileHash(path));File.WriteAllText(Path.Combine(directory,"manifest.json"),JsonSerializer.Serialize(terrain,Protocol.Json));
        var travel=PublicTravelImport.Convert(archive,prefix,client,commit,frames,names);if(!ValidTravel(travel,terrain))throw new InvalidDataException("Invalid downloaded transport network.");
        File.WriteAllText(Path.Combine(directory,"travel.json"),JsonSerializer.Serialize(travel,Protocol.Json));
        foreach(var name in new[]{"LICENSE","THIRD_PARTY.md"})File.WriteAllBytes(Path.Combine(directory,name),PublicTerrainImport.Bytes(archive.GetEntry(prefix+name)??throw new InvalidDataException("Public source attribution is missing."),1024*1024));
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();var sources=new[]{"Routes","Portals"}.Select(name=>new PublicPoiSource(
            $"https://github.com/cjber/shortest-path-forever/blob/{commit}/Data/{name}.lua",Hash(PublicTerrainImport.Bytes(archive.GetEntry(prefix+"Data/"+name+".lua")!,8*1024*1024)),now)).ToList();
        return (client,sourceUrl,travel,sources);
    }
}
