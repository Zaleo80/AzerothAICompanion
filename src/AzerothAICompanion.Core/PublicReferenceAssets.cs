using System.Text.Json;
using System.Text.RegularExpressions;
using System.IO.Compression;

namespace AzerothAICompanion.Core;

public sealed record ReferenceAssetManifest(int Schema,PublicResourceComponent Component,string TargetClientKey,
    string? SourceClientKey,long RetrievedAt,List<PublicPoiSource> Sources,List<MapDefinition> Maps,
    FlightReferenceCatalogue? Flights,Dictionary<string,string> Files,FishingReferenceCatalogue? Fishing=null);
public sealed record ReferenceAssetSet(string Directory,string Revision,ReferenceAssetManifest Manifest);

/// <summary>Independent immutable public display/catalogue generations; never terrain or character evidence.</summary>
public static class PublicReferenceAssets
{
    private static Dictionary<PublicResourceComponent,ReferenceAssetSet> active=[];
    private sealed class Context { internal Dictionary<PublicResourceComponent,ReferenceAssetSet> Values=[]; }
    private static readonly AsyncLocal<Context?> scoped=new();
    internal static IDisposable Isolate()
    {var prior=scoped.Value;scoped.Value=new();return new Scope(()=>scoped.Value=prior);}
    internal static IDisposable Pin()
    {var prior=scoped.Value;scoped.Value=new(){Values=new(prior?.Values??Volatile.Read(ref active))};return new Scope(()=>scoped.Value=prior);}
    private sealed class Scope(Action restore):IDisposable{public void Dispose()=>restore();}
    public static bool Supports(PublicResourceComponent component)=>component is PublicResourceComponent.WorldArtwork or PublicResourceComponent.InstanceAtlas or PublicResourceComponent.FlightCatalogue or PublicResourceComponent.FishingCatalogue;
    public static ReferenceAssetSet? Current(PublicResourceComponent component)=>(scoped.Value?.Values??Volatile.Read(ref active)).GetValueOrDefault(component);
    public static string Revision=>string.Join(":",Enum.GetValues<PublicResourceComponent>().Where(component=>Supports(component)&&component!=PublicResourceComponent.FishingCatalogue).Select(component=>Current(component)?.Revision??"bundled"));
    private static void Activate(ReferenceAssetSet value)
    {
        if(scoped.Value is {} context){context.Values=new(context.Values){[value.Manifest.Component]=value};return;}
        while(true){var old=Volatile.Read(ref active);var next=new Dictionary<PublicResourceComponent,ReferenceAssetSet>(old){[value.Manifest.Component]=value};if(ReferenceEquals(Interlocked.CompareExchange(ref active,next,old),old))return;}
    }
    public static string Root(string directory,PublicResourceComponent component)
    {if(!Supports(component))throw new ArgumentOutOfRangeException(nameof(component));return Path.Combine(directory,"PublicReferenceAssets",component.ToString());}
    private static bool Client(string? value)=>value is not null&&Regex.IsMatch(value,@"^Forever/\d+\.\d+\.\d+/\d+$",RegexOptions.CultureInvariant,TimeSpan.FromSeconds(1));
    private static bool Hash(string value)=>value is {Length:64}&&value.All(char.IsAsciiHexDigit);
    private static bool Source(string value)=>Uri.TryCreate(value,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&uri.UserInfo.Length==0
        &&uri.Host is "undying.app" or "efficient.games" or "foreverwowmap.com" or "foreverquestlog.com" or "foreverjournal.pro" or "wago.tools" or "thesaltybobber.com";
    private static void Validate(ReferenceAssetManifest value)
    {
        if(value.Schema!=1||!Supports(value.Component)||!Client(value.TargetClientKey)||value.SourceClientKey is not null&&!Client(value.SourceClientKey)
            ||value.RetrievedAt<=0||value.RetrievedAt>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+300
            ||value.Sources is not {Count:>0 and <=400}||value.Sources.Any(source=>source is null||!Source(source.Url)||!Hash(source.Sha256)||source.RetrievedAt<=0)
            ||value.Maps is not {Count:<=200}||value.Files is null||value.Files.Count!=value.Maps.Count+1
            ||!value.Files.TryGetValue("sources.zip",out var archiveHash)||!Hash(archiveHash)
            ||value.Maps.Select(map=>map.Id).Distinct().Count()!=value.Maps.Count)throw new InvalidDataException("Invalid public reference asset manifest.");
        foreach(var map in value.Maps)
        {
            if(map.Id<=0||map.Name.Length is 0 or >300||!Source(map.ImageSource)||!Source(map.SourceUrl)||!Hash(map.ArtSha256)
                ||!value.Sources.Any(source=>source.Url==map.ImageSource)
                ||!value.Files.TryGetValue(map.Id+".jpg",out var hash)||hash!=map.ArtSha256||map.Points is not {Count:<=1000}
                ||map.Points.Any(pin=>!pin.Valid||pin.MapId!=map.Id||pin.Personal||pin.NextStep||pin.CharacterId is not null||!Source(pin.SourceUrl??"")))throw new InvalidDataException("Invalid public map metadata.");
            if(value.Component==PublicResourceComponent.WorldArtwork&&(map.Instance is not null||map.Points.Count!=0))throw new InvalidDataException("Artwork cannot replace POIs or routing.");
            if(value.Component==PublicResourceComponent.InstanceAtlas&&(map.Id<1_000_000_000||map.Instance is not {GameMapId:>0,ParentMapId:>0,Floor:>0 and <=32,Kind:"Dungeon" or "Raid"}
                ||!Client(map.Instance.ClientKey)||map.Instance.Slug.Length is 0 or >120||map.Instance.FloorName.Length>300
                ||map.Instance.UiMapId is <=0 or >=1_000_000_000||map.Points.Any(pin=>pin.Category!="Boss")))throw new InvalidDataException("Invalid instance floor identity.");
        }
        if(value.Component!=PublicResourceComponent.FishingCatalogue&&value.Fishing is not null)throw new InvalidDataException("Unexpected fishing metadata.");
        if(value.Component==PublicResourceComponent.FishingCatalogue)
        {
            if(value.Maps.Count!=0||value.Flights is not null||value.Fishing is null||value.SourceClientKey is not null
                ||value.Sources.Count!=1||value.Sources[0].Url!=FishingReferences.SourceUrl)throw new InvalidDataException("Invalid fishing source identity.");
            FishingReferences.Validate(value.Fishing);
        }
        else if(value.Component==PublicResourceComponent.FlightCatalogue)
        {
            var flights=value.Flights;
            if(value.Maps.Count!=0||flights is null||$"{flights.Flavor}/{flights.Version}/{flights.SourceBuild}"!=value.SourceClientKey
                ||flights.Flights is not {Count:>0 and <=512}||flights.Flights.Select(f=>f.Id).Distinct().Count()!=flights.Flights.Count
                ||flights.Sources is not {Count:>0 and <=400}||flights.Sources.Any(source=>!Source(source.Url)))throw new InvalidDataException("Invalid public flight catalogue.");
            var ids=flights.Flights.Select(f=>f.Id).ToHashSet();
            foreach(var flight in flights.Flights)
                if(!Regex.IsMatch(flight.Id,@"^flight:[1-9]\d{0,8}$",RegexOptions.CultureInvariant)||flight.Name.Length is 0 or >300||flight.FlightMaster.Length>300
                    ||flight.Faction is not ("Alliance" or "Horde" or "Neutral" or "Any")||!Source(flight.SourceUrl)
                    ||flight.CoordinateSourceUrl is not null&&!Source(flight.CoordinateSourceUrl)
                    ||flight.MapId is not null&&(flight.MapId<=0||flight.X is null||flight.Y is null||!new MapPoint(flight.X.Value,flight.Y.Value).Valid)
                    ||flight.MapId is null&&(flight.X is not null||flight.Y is not null)
                    ||flight.Connections.Count>512||flight.Connections.Any(edge=>!ids.Contains(edge.To)||edge.To==flight.Id||edge.CostCopper is <-1 or >10_000_000_000))throw new InvalidDataException("Invalid flight identity, coordinates or reference fare.");
        }
        else if(value.Maps.Count==0||value.Flights is not null)throw new InvalidDataException("A public artwork generation is empty.");
    }
    private static ReferenceAssetSet Open(string directory,Func<byte[],bool> validateImage)
    {
        var path=Path.Combine(directory,"manifest.json");if(new FileInfo(path).Length>8*1024*1024)throw new InvalidDataException("Oversized reference manifest.");
        var bytes=File.ReadAllBytes(path);var value=JsonSerializer.Deserialize<ReferenceAssetManifest>(bytes,Protocol.Json)??throw new InvalidDataException("Missing asset metadata.");Validate(value);
        long total=0;
        foreach(var pair in value.Files)
        {
            var file=Path.Combine(directory,pair.Key);var info=new FileInfo(file);var sourceArchive=pair.Key=="sources.zip";
            if(!info.Exists||info.Length>(sourceArchive?192:8)*1024L*1024||(total+=info.Length)>384L*1024*1024||(info.Attributes&FileAttributes.ReparsePoint)!=0)throw new InvalidDataException("Invalid public image cache.");
            var image=File.ReadAllBytes(file);if(PublicMapUpdates.Hash(image)!=pair.Value||!sourceArchive&&!validateImage(image))throw new InvalidDataException("Public image integrity or decoding failed.");
            if(sourceArchive)
            {
                using var memory=new MemoryStream(image);using var zip=new ZipArchive(memory,ZipArchiveMode.Read);
                if(zip.Entries.Count>401||zip.GetEntry("ATTRIBUTION.txt") is null||zip.Entries.Sum(entry=>entry.Length)>192L*1024*1024)throw new InvalidDataException("Invalid public source archive.");
                foreach(var source in value.Sources)
                {
                    var entry=zip.GetEntry(source.Sha256+".bin");if(entry is null||entry.Length>16*1024*1024)throw new InvalidDataException("Missing corresponding public source.");
                    using var input=entry.Open();using var content=new MemoryStream();var buffer=new byte[32768];int read;
                    while((read=input.Read(buffer))>0){if(content.Length+read>16*1024*1024)throw new InvalidDataException("Oversized public source archive entry.");content.Write(buffer,0,read);}
                    if(PublicMapUpdates.Hash(content.ToArray())!=source.Sha256)throw new InvalidDataException("Public corresponding source integrity failed.");
                }
            }
        }
        return new(directory,PublicMapUpdates.Hash(bytes),value);
    }
    public static void Load(string directory,Func<byte[],bool> validateImage,string? bundledDirectory=null)
    {
        foreach(var component in Enum.GetValues<PublicResourceComponent>().Where(Supports))
        {
            ReferenceAssetSet? selected=null;
            foreach(var location in new[]{directory,bundledDirectory}.OfType<string>())
            foreach(var pointer in new[]{"current.json","previous.json"})
            {
                try
                {
                    var root=Root(location,component);var path=Path.Combine(root,pointer);if(!File.Exists(path)||new FileInfo(path).Length>64)continue;
                    var id=File.ReadAllText(path);if(!Guid.TryParseExact(id,"N",out _))continue;
                    var value=Open(Path.Combine(root,id),validateImage);if(value.Manifest.Component!=component)throw new InvalidDataException("Wrong asset component.");
                    if(selected is null||value.Manifest.RetrievedAt>selected.Manifest.RetrievedAt)selected=value;
                    break;
                }
                catch(Exception error) when(error is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or NullReferenceException){ }
            }
            if(selected is not null)Activate(selected);
        }
    }
    public static ReferenceAssetSet Publish(string directory,ReferenceAssetManifest manifest,IReadOnlyDictionary<string,byte[]> images,Func<byte[],bool> validateImage,CancellationToken token)
    {
        Validate(manifest);var root=Root(directory,manifest.Component);Directory.CreateDirectory(root);
        var id=Guid.NewGuid().ToString("N");var staged=Path.Combine(root,id);Directory.CreateDirectory(staged);
        ReferenceAssetSet ready;var activated=false;
        try
        {
            foreach(var pair in manifest.Files){token.ThrowIfCancellationRequested();File.WriteAllBytes(Path.Combine(staged,pair.Key),images[pair.Key]);}
            File.WriteAllText(Path.Combine(staged,"manifest.json"),JsonSerializer.Serialize(manifest,Protocol.Json));
            ready=Open(staged,validateImage);token.ThrowIfCancellationRequested();
            var current=Path.Combine(root,"current.json");if(File.Exists(current))File.Copy(current,Path.Combine(root,"previous.json"),true);
            var pending=Path.Combine(root,"activate-"+id+".tmp");File.WriteAllText(pending,id);File.Move(pending,current,true);Activate(ready);activated=true;
        }
        finally
        {
            var absolute=Path.GetFullPath(staged);var prefix=Path.GetFullPath(root)+Path.DirectorySeparatorChar;
            if(!activated&&absolute.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&Guid.TryParseExact(Path.GetFileName(absolute),"N",out _)
                &&Directory.Exists(absolute)&&(File.GetAttributes(absolute)&FileAttributes.ReparsePoint)==0)
                try{Directory.Delete(absolute,true);}catch(Exception error) when(error is IOException or UnauthorizedAccessException){}
        }
        // The existing bounded generation pruner checks absolute child paths and excludes reparse points.
        try{if((File.GetAttributes(root)&FileAttributes.ReparsePoint)==0)PublicMapUpdates.Prune(root);}catch(Exception error) when(error is IOException or UnauthorizedAccessException){}
        return ready;
    }
    public static PublicComponentInfo Describe(PublicResourceComponent component,CharacterState? state)
    {
        var set=Current(component);var name=component switch{PublicResourceComponent.WorldArtwork=>"World map artwork",PublicResourceComponent.InstanceAtlas=>"Dungeon & raid maps",PublicResourceComponent.FishingCatalogue=>"Fishing catch catalogue",_=>"Flight catalogue"};
        var source=component switch{PublicResourceComponent.WorldArtwork=>new Citation("Undying map artwork","https://undying.app/zones"),
            PublicResourceComponent.InstanceAtlas=>new Citation("Forever Map atlas · Blizzard / Exehn","https://foreverwowmap.com/"),
            PublicResourceComponent.FishingCatalogue=>new Citation("The Salty Bobber · community catch samples",FishingReferences.SourceUrl),
            _=>new Citation("Forever Quest Log flights","https://foreverquestlog.com/flight-paths/")};
        var fallback=component==PublicResourceComponent.FlightCatalogue?FlightReferences.BundledCatalogue:null;
        var fallbackClient=fallback is null?null:$"{fallback.Flavor}/{fallback.Version}/{fallback.SourceBuild}";
        var installed=set is null?component==PublicResourceComponent.FishingCatalogue?"Not fetched":fallback is null?"Initial catalogue":"Initial catalogue: "+fallback.Flights.Count+" flights\n"+fallbackClient:(set.Manifest.Fishing is {} fish?$"{fish.Total} catches · {fish.Spots.Count} spots · {fish.PublishedDate}":set.Manifest.Flights is {} flights?flights.Flights.Count+" flight points":set.Manifest.Maps.Count+" maps")
            +"\n"+(set.Manifest.SourceClientKey??"Publisher build unspecified");
        return new(component,name,installed,PublicComponentUpdates.Compatibility(state,set?.Manifest.SourceClientKey??fallbackClient),
            set is null?[source]:set.Manifest.Sources.Select(item=>new Citation(new Uri(item.Url).Host+new Uri(item.Url).AbsolutePath,item.Url)).ToList(),
            set?.Revision??"bundled:"+component);
    }
}
