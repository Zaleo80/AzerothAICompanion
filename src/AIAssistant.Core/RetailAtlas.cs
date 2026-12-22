using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string,string>;

namespace AIAssistant.Core;

/// <summary>One immutable Retail reference view. All IDs here belong to Mainline.</summary>
public sealed partial class RetailAtlas
{
    public const string Client = "Retail/12.1.7/71586";
    public const string Commit = "ac3786e076f24b30cb0216fbc79935124c3a2fc2";
    public const string Project = "https://github.com/tr0tsky0/Mapzeroth/tree/" + Commit + "/Data/Modern";
    private const int FloorBase = 1_500_000_000;
    private static readonly Lazy<RetailAtlas> bundled = new(() =>
    {
        using var stream = typeof(RetailAtlas).Assembly.GetManifestResourceStream("Retail.references.zip")!;
        return new RetailAtlas(stream);
    });
    private static RetailAtlas? installed;
    public static RetailAtlas For(CharacterState? state) => Volatile.Read(ref installed) ?? bundled.Value;
    public IEnumerable<MapPoi> LearnedPoints(CharacterState? state, IEnumerable<MapPoi> visible)
    {
        if (state is null || !GameProduct.Retail(state)) yield break;
        var known = TravelEvidence.Merge(state).Flights
            .Where(f => f is { Undiscovered: false, Evidence: "TaxiWindow" or "TaxiQuote" })
            .Select(f => f.Id).Except(visible.Select(p => p.Id)).ToHashSet(StringComparer.Ordinal);
        if (known.Count == 0) yield break;
        foreach (var f in Flights.Flights)
        {
            if (!known.Contains(f.Id) || f.MapId is not int map || f.X is not double x || f.Y is not double y) continue;
            yield return new(f.Id, map, f.Name, "Flight", x, y, "Mapzeroth Modern",
                f.CoordinateSourceUrl, "Reference coordinates for a learned flight point.", CharacterId: state.CharacterId);
        }
    }

    public string Build { get; }
    public string SourceClient { get; }
    public string SourceCommit { get; }
    public string TravelUrl => Project.Replace(Commit,SourceCommit);
    public FishingReferenceCatalogue? Fishing { get; }
    private readonly Dictionary<string,Source> inputs;
    private readonly byte[]? archive;
    public string Revision { get; }
    public FlightReferenceCatalogue Flights { get; }
    public IReadOnlyList<MapDefinition> World { get; }
    public IReadOnlyList<MapDefinition> Floors { get; }
    public IReadOnlyList<MapDefinition> Maps { get; }
    private readonly Dictionary<int,int> areas = [];
    public string? Artwork(int mapId) => areas.TryGetValue(mapId,out var area)
        ? $"https://wow.zamimg.com/images/wow/maps/enus/original/{area}-0.jpg" : null;
    public MapHierarchy Hierarchy { get; }
    public IReadOnlyList<PublicPoiSource> Sources { get; }
    private readonly List<GameDataRecord> records = [];
    public IEnumerable<GameDataRecord> Records() => records;
    private sealed record Source(string File, string Url, string Sha256, long RetrievedAt, string? Marker=null);
    private sealed record Frame(int GameMap, double South, double East, double North, double West)
    {
        public MapPoint Project(double x,double y) => new((West-y)/(West-East),(North-x)/(North-South));
    }
    private static int Int(Row row,string field) => int.Parse(row[field],CultureInfo.InvariantCulture);
    private static double Number(Row row,string field) => double.Parse(row[field],CultureInfo.InvariantCulture);
    private static bool Named(string text) => text.Length is > 0 and <= 240 && !text.Any(char.IsControl);
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    internal RetailAtlas(Stream input,byte[]? original=null)
    {
        using var zip = new ZipArchive(input,ZipArchiveMode.Read,true);
        if (zip.Entries.Count is < 2 or > 48 || zip.Entries.Sum(e=>e.Length)>32*1024*1024)
            throw new InvalidDataException("Invalid Retail archive size.");
        byte[] Read(string file)
        {
            var entry=zip.GetEntry(file) ?? throw new InvalidDataException("Missing Retail reference.");
            if(entry.Length is < 1 or > 8388608) throw new InvalidDataException("Invalid Retail input size.");
            using var source=entry.Open();
            var bytes=new byte[entry.Length]; source.ReadExactly(bytes);
            if(source.ReadByte()!=-1) throw new InvalidDataException("Invalid Retail input length.");
            return bytes;
        }
        var manifest=Read("manifest.json");
        Revision=Hash(manifest);
        var receipts=JsonSerializer.Deserialize<Source[]>(manifest,Protocol.Json);
        if (receipts is null || receipts.Length + 1 != zip.Entries.Count ||
            zip.Entries.Select(e => e.FullName).Distinct(StringComparer.Ordinal).Count() != zip.Entries.Count)
            throw new InvalidDataException("Invalid Retail archive entries.");
        inputs=receipts.ToDictionary(r=>r.File);
        archive=original;
        Build=inputs["UiMap.csv"].Url.Split("build=").Last();
        SourceClient="Retail/"+GameProduct.RetailVersion+"/"+Build.Split('.').Last();
        SourceCommit=inputs["Edges.lua"].Url.Split('/')[5];
        ValidateSources();
        var files=new Dictionary<string,byte[]>();
        foreach(var receipt in receipts)
        {
            var bytes=Read(receipt.File);
            if(Hash(bytes)!=receipt.Sha256 || receipt.RetrievedAt<=0 || !files.TryAdd(receipt.File,bytes))
                throw new InvalidDataException("Invalid Retail reference integrity.");
        }
        Sources=receipts.Select(r=>new PublicPoiSource(r.Url,r.Sha256,r.RetrievedAt)).ToList();
        var urls=receipts.ToDictionary(r=>r.File,r=>r.Url);
        List<Row> Table(string name) => PublicPoiUpdates.Csv(files[name+".csv"]);
        var db=new GameDataProvenance("Retail DB2 public reference. Verify current phase and availability.",SourceClient,Revision,
            RetrievedAt:receipts.Min(r=>r.RetrievedAt));
        var community=new GameDataProvenance("Mapzeroth Modern. Public endpoints only. Check requirements and current build.",
            SourceRevision:SourceCommit,RetrievedAt:receipts.Min(r=>r.RetrievedAt));
        foreach(var source in Sources)
            records.Add(new("sources",source.Sha256,source.Url,source,source.Url.Contains("wago.tools")?db:community));
        var ui=Table("UiMap").Where(r=>Int(r,"ID")>0 && Named(r["Name_lang"])).ToDictionary(r=>Int(r,"ID"));
        var assignments=Table("UiMapAssignment");
        var frames=assignments.Where(r=>Number(r,"UiMin_0")==0 && Number(r,"UiMin_1")==0
            && Number(r,"UiMax_0")==1 && Number(r,"UiMax_1")==1)
            .GroupBy(r=>Int(r,"UiMapID")).Select(g=>(g.Key,Frames:g.Select(r=>new Frame(Int(r,"MapID"),
                Number(r,"Region_0"),Number(r,"Region_1"),Number(r,"Region_3"),Number(r,"Region_4")))
                .Where(f=>f.North>f.South && f.West>f.East).Distinct().Take(2).ToArray()))
            .Where(x=>x.Frames.Length==1).ToDictionary(x=>x.Key,x=>x.Frames[0]);
        var world=ui.Where(p=>Int(p.Value,"Type") is >= 0 and <= 3).ToDictionary(p=>p.Key,p=>
            new MapDefinition(p.Key,p.Value["Name_lang"],"",urls["UiMap.csv"],"",[]));
        var unphased=Table("UiMapXMapArt").GroupBy(r=>Int(r,"UiMapID"))
            .Where(g=>g.Count()==1 && Int(g.First(),"PhaseID")==0).Select(g=>g.Key).ToHashSet();
        foreach(var group in assignments.Where(r=>Int(r,"AreaID")>0 && Number(r,"UiMin_0")==0 && Number(r,"UiMin_1")==0
            && Number(r,"UiMax_0")==1 && Number(r,"UiMax_1")==1).GroupBy(r=>Int(r,"UiMapID")))
        {
            var ids=group.Select(r=>Int(r,"AreaID")).Distinct().Take(2).ToList();
            if(ids.Count==1 && unphased.Contains(group.Key) && world.ContainsKey(group.Key) && frames.ContainsKey(group.Key))
                areas.Add(group.Key,ids[0]);
        }
        // A single unphased floor can use a unique area image. Never guess a
        // numbered floor for instances that share an area or game map.
        var singleFloors = assignments.Where(r => ui.TryGetValue(Int(r,"UiMapID"),out var row) && Int(row,"Type")==4)
            .GroupBy(r => Int(r,"MapID")).Where(g => g.Select(r => r["UiMapID"]).Distinct().Count()==1)
            .Select(g => g.Key).ToHashSet();
        var links=new List<MapLink>();
        foreach(var map in world.Values)
        {
            var row=ui[map.Id];
            var parent=Int(row,"ParentUiMapID");
            MapBounds? bounds=null;
            if(frames.TryGetValue(map.Id,out var f) && frames.TryGetValue(parent,out var outer) && f.GameMap==outer.GameMap)
            {
                var a=outer.Project(f.North,f.West);var b=outer.Project(f.South,f.East);
                if(a.Valid && b.Valid) bounds=new(a.X,a.Y,b.X-a.X,b.Y-a.Y);
            }
            links.Add(new(map.Id,world.ContainsKey(parent)?parent:null,map.Name,bounds,Int(row,"Type")==2?"Continent":"Region"));
        }
        var instances=Table("JournalInstance").ToDictionary(r=>Int(r,"ID"));
        var kinds=Table("Map").ToDictionary(r=>Int(r,"ID"),r=>Int(r,"InstanceType"));
        var groups=Table("UiMapGroupMember").GroupBy(r=>Int(r,"UiMapID")).ToDictionary(g=>g.Key,g=>g.First());
        var encounters=Table("JournalEncounter").ToDictionary(r=>Int(r,"ID"));
        var floors=new Dictionary<int,MapDefinition>();
        foreach(var row in Table("JournalEncounterXMapLoc"))
        {
            var id=Int(row,"UiMapID"); var boss=Int(row,"JournalEncounterID");
            if(!ui.TryGetValue(id,out var info) || Int(info,"Type")!=4 || !encounters.TryGetValue(boss,out var encounter)
                || !instances.TryGetValue(Int(encounter,"JournalInstanceID"),out var instance)
                || !frames.TryGetValue(id,out var frame) || frame.GameMap!=Int(instance,"MapID")
                || kinds.GetValueOrDefault(frame.GameMap) is not (1 or 2) || !Named(instance["Name_lang"])) continue;
            var point=new MapPoint(Number(row,"Map_0"),Number(row,"Map_1"));
            if(!point.Valid || point.X==0 || point.Y==0 || !Named(encounter["Name_lang"]))continue;
            if(!floors.TryGetValue(id,out var floor))
            {
                var group=groups.GetValueOrDefault(id);
                var title=group is not null && Named(group["Name_lang"])?group["Name_lang"]:info["Name_lang"];
                var meta=new InstanceFloorReference("retail-"+frame.GameMap,instance["Name_lang"],kinds[frame.GameMap]==2?"Raid":"Dungeon",
                    frame.GameMap,Int(info,"ParentUiMapID"),group is null?1:Int(group,"FloorIndex")+1,title,SourceClient,Build.Split('.').Last(),UiMapId:id);
                var key=Hash(Encoding.UTF8.GetBytes($"{Revision}/{id}/{frame.GameMap}"));
                floors[id]=floor=new(FloorBase+id,meta.Name+" · "+title,"",urls["JournalEncounterXMapLoc.csv"],key,[],meta);
                links.Add(new(floor.Id,meta.ParentMapId,floor.Name,null,meta.Kind));
            }
            floor.Points.Add(new("encounter:"+row["ID"],floor.Id,encounter["Name_lang"],"Boss",point.X,point.Y,
                "Retail Encounter Journal",floor.SourceUrl,"Journal location. Difficulty and visibility may vary."));
        }
        foreach (var group in assignments.Where(r => floors.ContainsKey(Int(r,"UiMapID"))).GroupBy(r => Int(r,"UiMapID")))
        {
            var floor = floors[group.Key];
            var ids = group.Select(r => Int(r,"AreaID")).Distinct().ToArray();
            if (ids is [> 0] && unphased.Contains(group.Key) && singleFloors.Contains(floor.Instance!.GameMapId)
                && !areas.ContainsValue(ids[0]) && group.All(r => Number(r,"UiMin_0")==0 && Number(r,"UiMin_1")==0
                    && Number(r,"UiMax_0")==1 && Number(r,"UiMax_1")==1))
                areas.Add(floor.Id, ids[0]);
        }
        var nodes=Table("TaxiNodes").ToDictionary(r=>Int(r,"ID"));
        var paths=Table("TaxiPath").Where(r=>Int(r,"FromTaxiNode")>0 && Int(r,"ToTaxiNode")>0 && nodes.ContainsKey(Int(r,"ToTaxiNode")))
            .ToLookup(r=>Int(r,"FromTaxiNode"));
        var transport=ReadNodes(files,world,instances,nodes,community);
        var flights=new List<FlightReference>();
        foreach(var (id,node) in nodes.Where(p=>Named(p.Value["Name_lang"])))
        {
            transport.TryGetValue("TAXI_"+id,out var pin);
            var flight=new FlightReference("flight:"+id,node["Name_lang"],"","Unknown",pin?.MapId,pin?.X,pin?.Y,
                paths[id].Select(p=>new ReferenceFlightConnection("flight:"+p["ToTaxiNode"],long.Parse(p["Cost"],CultureInfo.InvariantCulture))).ToList(),
                urls["TaxiNodes.csv"],pin?.SourceUrl);
            flights.Add(flight);
            records.Add(new("flights",id.ToString(),node["Name_lang"],new { flight.Id,flight.Name,flight.Faction,flight.MapId,condition=node["ConditionID"],
                visibility=node["VisibilityConditionID"],baseConnections=paths[id].Select(p=>new {to=Int(p,"ToTaxiNode"),baseCopper=long.Parse(p["Cost"],CultureInfo.InvariantCulture)}),
                access="Unknown unless observed. Verify restrictions and actual fare." },db,pin?.MapId,Category:"Flight"));
        }
        Flights=new("Retail",GameProduct.RetailVersion,Build.Split('.').Last(),0,[new("Retail TaxiNodes",urls["TaxiNodes.csv"])],flights);
        var zones = frames.Where(p => world.ContainsKey(p.Key) && Int(ui[p.Key],"Type")==3 && unphased.Contains(p.Key))
            .ToLookup(p => p.Value.GameMap);
        var anchors = transport.Values.ToLookup(p => p.MapId);
        foreach (var dock in transport.Where(p => p.Key.StartsWith("DOCK_", StringComparison.Ordinal)))
            world[dock.Value.MapId].Points.Add(dock.Value);
        foreach(var row in Table("AreaPOI").Where(r=>Named(r["Name_lang"])))
        {
            // Search static landmarks only. Layered zones require an exact area
            // assignment or independent nearby evidence for the same place.
            if (Int(row,"PlayerConditionID")==0 && Int(row,"WorldStateID")==0 && Int(row,"UiWidgetSetID")==0
                && Int(row,"WMOGroupID")==0 && Int(row,"PoiDataType")==0 && Int(row,"AreaID")>0)
            {
                var name = row["Name_lang"];
                var x = Number(row,"Pos_0"); var y = Number(row,"Pos_1");
                var possible = zones[Int(row,"ContinentID")].Select(p => (Map:p.Key, Point:p.Value.Project(x,y)))
                    .Where(p => p.Point.Valid && (x!=0 || y!=0)).ToArray();
                var matches = possible.Where(p => areas.GetValueOrDefault(p.Map)==Int(row,"AreaID")).ToArray();
                if (matches.Length != 1)
                    matches = possible.Where(p => anchors[p.Map].Any(a =>
                        (a.Name.Equals(name,StringComparison.OrdinalIgnoreCase) || a.Name.StartsWith(name+",",StringComparison.OrdinalIgnoreCase)
                        || a.Name.StartsWith(name+" ",StringComparison.OrdinalIgnoreCase))
                        && Math.Abs(a.X-p.Point.X)<.10 && Math.Abs(a.Y-p.Point.Y)<.10)).ToArray();
                if (matches is [var match])
                    world[match.Map].Points.Add(new("retail:area:"+row["ID"],match.Map,name,"Landmark",match.Point.X,match.Point.Y,
                        "Retail AreaPOI",urls["AreaPOI.csv"],"Public landmark. Availability may vary by phase."));
            }
            records.Add(new("pois","area:"+row["ID"],row["Name_lang"],new {areaID=row["AreaID"],gameMap=row["ContinentID"],
                condition=row["PlayerConditionID"],worldState=row["WorldStateID"],availability="Unknown. Check observed map."},db,Category:"Landmark"));
        }
        foreach(var link in links)
            records.Add(new("maps",link.MapId.ToString(),link.Name,link,db,link.MapId,Category:link.Kind));
        foreach(var floor in floors.Values)
        {
            records.Add(new("instances",floor.Id.ToString(),floor.Name,new {floor.Instance,displayMapId=floor.Id,
                floorKey="floor:"+floor.ArtSha256[..16],coordinateSystem="Private floor only"},db,floor.Id,floor.Name,floor.Instance!.Kind));
            foreach(var pin in floor.Points)
                records.Add(new("bosses",pin.Id,pin.Name,new {pin.X,pin.Y,bossKey="floor:"+floor.ArtSha256[..16]+":"+pin.Id,
                    locationSource=floor.SourceUrl},db,floor.Id,floor.Name,"Boss"));
        }
        World=world.Values.OrderBy(m=>m.Name).ToList();
        Floors=floors.Values.OrderBy(m=>m.Name).ToList();
        Maps=[..World,..Floors];
        Hierarchy=new(links);
        if(files.TryGetValue("fishing.json",out var fishing))
        {
            Fishing=FishingReferences.Parse(fishing,World);
            var receipt=inputs["fishing.json"];
            foreach(var spot in Fishing.Spots)
                records.Add(new("fishing",spot.Zone+"/"+spot.Name,spot.Zone+" · "+spot.Name,spot,
                    new("Retail community catch samples. Rates and exact build unknown.",SourceRevision:receipt.Sha256,
                        RetrievedAt:receipt.RetrievedAt),spot.MapId,Category:spot.WaterKind));
        }
        if(World.Count==0 || Floors.Count==0 || nodes.Count==0) throw new InvalidDataException("Incomplete Retail catalogue.");
    }

    // Only read literal, normalized node declarations. No Lua evaluation or inherited access.
    private Dictionary<string,MapPoi> ReadNodes(Dictionary<string,byte[]> files,Dictionary<int,MapDefinition> world,
        Dictionary<int,Row> instances,Dictionary<int,Row> taxis,GameDataProvenance source)
    {
        var pins=new Dictionary<string,MapPoi>();
        var pattern=new Regex("""^\s*\{ id = "([A-Z0-9_]+)", container = "([^"]+)", mapID = (\d+), x = ([0-9.]+), y = ([0-9.]+)(.*)$""",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        foreach(var file in files.Where(p=>p.Key.StartsWith("Nodes_",StringComparison.Ordinal)))
        foreach(var line in Encoding.UTF8.GetString(file.Value).Split('\n'))
        {
            var m=pattern.Match(line);
            if(!m.Success || m.Groups[2].Value.Contains("_art") || !world.TryGetValue(int.Parse(m.Groups[3].Value),out var map))continue;
            var id=m.Groups[1].Value;
            var journal=Regex.Match(m.Groups[6].Value,@"journal = (\d+)");
            var category="Landmark";string name;
            if(journal.Success && instances.TryGetValue(int.Parse(journal.Groups[1].Value),out var instance))
            { name=instance["Name_lang"];category="Dungeon"; }
            else if(id.StartsWith("TAXI_") && int.TryParse(id[5..],out var taxi) && taxis.TryGetValue(taxi,out var node))
            { name=node["Name_lang"];category="Flight"; }
            else
            {
                var comment=line.IndexOf("-- ",StringComparison.Ordinal);
                if(comment<0)continue;
                name=line[(comment+3)..].Trim();
            }
            var pin=new MapPoi("retail:"+id,map.Id,name,category,double.Parse(m.Groups[4].Value,CultureInfo.InvariantCulture),
                double.Parse(m.Groups[5].Value,CultureInfo.InvariantCulture),"Mapzeroth Modern",TravelUrl,"Public endpoint. Access unconfirmed.");
            if(!pin.Valid || !pins.TryAdd(id,pin))continue;
            records.Add(new("pois",id,name,pin,source,map.Id,Category:category));
            if(category=="Dungeon")map.Points.Add(pin);
        }
        var edge=new Regex("""^\s*\{ from = "([A-Z0-9_]+)", to = "([A-Z0-9_]+)", method = "([a-z]+)"(.*)\},""",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        foreach(var line in Encoding.UTF8.GetString(files["Edges.lua"]).Split('\n'))
        {
            var match=edge.Match(line);
            if(!match.Success || !pins.TryGetValue(match.Groups[1].Value,out var a) || !pins.TryGetValue(match.Groups[2].Value,out var b))continue;
            var method=match.Groups[3].Value;
            if(method is "walk" or "phaseswitch")continue;
            records.Add(new("transport",a.Id+"/"+b.Id, a.Name+" → "+b.Name,
                new {method,from=a,to=b,conditions=match.Groups[4].Value.Trim(),availability="Verify all conditions separately. No proof of unlock."},
                source,a.MapId,Category:method));
        }
        return pins;
    }
}
