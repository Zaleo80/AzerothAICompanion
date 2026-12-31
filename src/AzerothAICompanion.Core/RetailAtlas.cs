using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Row = System.Collections.Generic.Dictionary<string,string>;

namespace AzerothAICompanion.Core;

/// <summary>One immutable Retail reference view. All IDs here belong to Mainline.</summary>
public sealed partial class RetailAtlas
{
    public const string Client = "Retail/12.1.7/71586";
    public const string Commit = "ac3786e076f24b30cb0216fbc79935124c3a2fc2";
    public const string Project = "https://github.com/tr0tsky0/Mapzeroth/tree/" + Commit + "/Data/Modern";
    internal const int FloorBase = 1_500_000_000;
    // The same reference archive can be opened before or after terrain is available.
    // Cache each projection on its own generation so a pinned view never changes.
    private sealed class AtlasViews(RetailAtlas source)
    {
        internal RetailAtlas Source => source;
        private readonly Lazy<RetailAtlas> alternate = new(() =>
        {
            using var input = source.archive is { } bytes
                ? new MemoryStream(bytes, writable: false) : GameFiles.Open("Retail.references.zip")!;
            return new RetailAtlas(input, source.archive, !source.hasTerrain);
        });

        internal RetailAtlas Current => source.SourceClient == Client && source.hasTerrain != GameFiles.RetailArtwork
            ? alternate.Value : source;
    }

    private static readonly Lazy<AtlasViews> bundled = new(() =>
    {
        using var stream = GameFiles.Open("Retail.references.zip")!;
        return new AtlasViews(new RetailAtlas(stream));
    });
    private static AtlasViews? installed;
    private readonly bool hasTerrain;
    private static readonly RetailAtlas unavailable = new();
    private RetailAtlas()
    {
        Build = SourceClient = SourceCommit = Revision = "";
        inputs = [];
        Flights = new("Retail", "", "", 0, [], []);
        World = Floors = Maps = BrowseMaps = [];
        WorldLinks = [];
        Hierarchy = new([]);
        Sources = [];
    }
    public static RetailAtlas For(CharacterState? state) =>
        routeView.Value ?? Volatile.Read(ref installed)?.Current ?? (GameFiles.Retail ? bundled.Value.Current : unavailable);
    internal IEnumerable<(FlightReference Flight,FlightObservation Proof)> ObservedFlights(
        CharacterState? state,IEnumerable<MapPoi> visible)
    {
        if (state is null || !GameProduct.Retail(state) || SourceClient != SqliteKnowledgeStore.ClientKey(state)) yield break;
        var known=TravelEvidence.Merge(state).Flights.ToDictionary(f=>f.Id,StringComparer.Ordinal);
        foreach (var pin in visible) known.Remove(pin.Id);
        if (known.Count==0) yield break;
        var faction=state.Sections.GetValueOrDefault("character") is {Status:"partial" or "available",Data:{} data}
            ? data["faction"]?.ToString() : null;
        foreach (var flight in Flights.Flights)
        {
            if (!known.TryGetValue(flight.Id,out var proof)) continue;
            if (proof is { Undiscovered:false, Evidence:"TaxiWindow" or "TaxiQuote" }
                || proof is { Undiscovered:true, Evidence:"MapHint", Faction:"Neutral" or "Alliance" or "Horde" }
                && proof.SourceClientKey==SourceClient && !restrictedTaxis.Contains(flight.Id)
                && (proof.Faction=="Neutral" || proof.Faction==faction))
                yield return (flight,proof);
        }
    }

    public IEnumerable<MapPoi> LearnedPoints(CharacterState? state, IEnumerable<MapPoi> visible) =>
        ObservedFlightPoints(state,visible).Where(p=>p.LearnedRetailFlight);

    internal IEnumerable<MapPoi> ObservedFlightPoints(CharacterState? state,IEnumerable<MapPoi> visible)
    {
        if (state==null) yield break;
        foreach (var (f,proof) in ObservedFlights(state,visible))
        {
            MapPoi pin;
            if (f.MapId is int map && f.X is double x && f.Y is double y)
                pin=new(f.Id,map,f.Name,"Flight",x,y,"Mapzeroth Modern",f.CoordinateSourceUrl);
            else if (FlightMapNodes.Contains(f.Id) && FlightChart.TryGetValue(f.Id,out var chart)
                && Maps.Any(m=>m.Id==chart.MapId)) pin=chart;
            else continue;
            var learned=proof.Undiscovered==false;
            yield return pin with { CharacterId=state.CharacterId, FlightUndiscovered=proof.Undiscovered,
                Faction=learned ? pin.Faction : proof.Faction, LearnedRetailFlight=learned,
                Notes=(learned ? "Reference coordinates for a learned flight point."
                    : "Previously observed as undiscovered. Reference coordinates only. No flight access established.")
                    +(pin.Notes==null ? "" : " "+pin.Notes) };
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
    internal sealed record SkillLine(int Id, int Parent, string Name);
    internal IReadOnlyDictionary<int,SkillLine> SkillLines { get; } = new Dictionary<int,SkillLine>();
    // Chart positions never grant access or replace a character's observed coordinates.
    internal Dictionary<string, MapPoi> FlightChart { get; } = [];
    internal Dictionary<string,int> FlightMapOnly { get; } = [];
    internal HashSet<string> FlightMapNodes { get; } = [];
    internal HashSet<int> UnconditionalZones { get; } = [];
    internal Dictionary<int, int> FlightArt { get; } = [];
    internal Dictionary<int, int> PhasedBaseArt { get; } = [];
    internal sealed record MinimapSource(int? AssignmentId, int GameMapId, int WdtFileId, bool ExtendsPastTileGrid,
        int[]? ModelAssignmentIds = null, int? ModelGroupId = null, int? ModelPlacementId = null);
    internal MinimapSource? MinimapArtworkSource(int id) => minimapArtwork.GetValueOrDefault(id);
    private readonly Dictionary<int, MinimapSource> minimapArtwork = [];
    internal IReadOnlyList<MinimapSource> ModelMinimapDetails(int id) => modelMinimapDetails.GetValueOrDefault(id) ?? [];
    private readonly Dictionary<int, MinimapSource[]> modelMinimapDetails = [];
    private readonly Dictionary<int, MinimapSource> alternateTerrainFrames = [];
    private readonly Dictionary<int, MinimapSource> terrainArtworkVersions = [];
    internal MinimapSource? TerrainArtworkVersion(int id) => terrainArtworkVersions.GetValueOrDefault(id);

    internal IReadOnlyList<MinimapSource> PositionedMinimapDetails(int id) =>
        alternateTerrainFrames.TryGetValue(id, out var terrain) ? [.. ModelMinimapDetails(id), terrain] : ModelMinimapDetails(id);
    internal sealed record PhaseArtwork(int ArtId, int[] Phases);
    internal IReadOnlyList<PhaseArtwork> AlternateArtwork(int mapId) => alternateArtwork.GetValueOrDefault(mapId) ?? [];
    private readonly Dictionary<int, PhaseArtwork[]> alternateArtwork = [];
    internal HashSet<int> FlightContinents { get; } = [];
    public IReadOnlyList<MapDefinition> World { get; }
    public IReadOnlyList<MapDefinition> Floors { get; }
    internal sealed record JournalEntry(int JournalEncounterId,int JournalInstanceId,int? DungeonEncounterId,
        string Name,string Journal,string SourceUrl);
    private readonly Dictionary<int,(int GameMap,string Kind)> journalMaps=[];
    internal (int GameMap,string Kind)? Entrance(int journalId) =>
        journalMaps.TryGetValue(journalId,out var match) ? match : null;

    internal static IEnumerable<MapPoi> PreferObservedPoints(IEnumerable<MapPoi> references,IEnumerable<MapPoi> observations)
    {
        var areas=observations.Where(p=>p.AreaKind!=null).Select(p=>(p.MapId,Id:"retail:"+p.Id)).ToHashSet();
        if (areas.Count>0) references=references.Where(p=>p.JournalInstanceId!=null || !areas.Contains((p.MapId,p.Id)));
        var seen=observations.Where(p=>p.JournalInstanceId>0).Select(p=>(p.MapId,p.Id,p.JournalInstanceId)).ToHashSet();
        if (seen.Count==0) return references;
        var journals=seen.Select(p=>(p.MapId,p.JournalInstanceId)).ToHashSet();
        return references.Where(p=>p.JournalInstanceId==null || (p.Source=="Mapzeroth Modern"
            ? !journals.Contains((p.MapId,p.JournalInstanceId))
            : !seen.Contains((p.MapId,p.Id,p.JournalInstanceId))));
    }

    internal List<JournalEntry> UnmappedJournal { get; } = [];
    public IReadOnlyList<MapDefinition> Maps { get; }
    private readonly Dictionary<int, MapDefinition> minimapDisplayMaps = [];
    internal MapDefinition? MinimapDisplayMap(CharacterState? state, PlayerMapSnapshot snapshot) =>
        GameProduct.Retail(state) && SqliteKnowledgeStore.ClientKey(state!) == SourceClient &&
        snapshot.MinimapMapId is int id && CanBrowseMap(id) && snapshot.MinimapObservedAt is > 0 and var observedAt &&
        observedAt >= (snapshot.MapObservedAt ?? snapshot.ObservedAt) &&
        snapshot.MapId is int parent && Hierarchy.Find(id)?.ParentMapId == parent
            ? minimapDisplayMaps.GetValueOrDefault(id) : null;

    private readonly Dictionary<int,int> areas = [];
    public string? Artwork(int mapId) => areas.TryGetValue(mapId,out var area)
        ? $"https://wow.zamimg.com/images/wow/maps/enus/original/{area}-0.jpg" : null;
    public MapHierarchy Hierarchy { get; }
    internal IReadOnlyList<MapLink> WorldLinks { get; }
    private readonly List<(MapPoi From, MapPoi To, string Method)> transfers = [];
    internal bool IsShipArrival(MapPoi pin) => transfers.Any(t => t.Method == "ship" && t.To == pin);
    internal string ShipDestinationLabel(MapPoi from, MapPoi to) =>
        from.BoatDestination ?? $"{Hierarchy.Find(to.MapId)?.Name} · {to.Name}";
    public IEnumerable<(MapPoi To, string Method)> TransfersFrom(MapPoi origin)
    {
        var local = transfers.Where(t => t.From.MapId == origin.MapId);
        // A game pier may describe one sailing at a harbour with several departures.
        // Resolve only a unique outgoing ship endpoint on the named destination map.
        if (origin.BoatDestination is { } label && !origin.Personal &&
            (origin.Id.StartsWith("area:", StringComparison.Ordinal) || origin.Id.StartsWith("retail:area:", StringComparison.Ordinal)))
        {
            var names = label.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var matches = local.Where(t => t.Method == "ship" && Hierarchy.Find(t.To.MapId) is { } map &&
                names.Any(n => n.Equals(map.Name, StringComparison.OrdinalIgnoreCase) ||
                    n.Equals(map.Name + " Harbor", StringComparison.OrdinalIgnoreCase)))
                .Select(t => (t.To, t.Method)).DistinctBy(t => t.To.Id).Take(2).ToArray();
            return matches.Length == 1 ? matches : [];
        }
        return local.Where(t => t.From.Id == origin.Id)
            .Select(t => (t.To, t.Method)).DistinctBy(t => (t.To.Id, t.Method));
    }
    public IReadOnlyList<PublicPoiSource> Sources { get; }
    private readonly List<GameDataRecord> records = [];
    public IEnumerable<GameDataRecord> Records() => records;
    internal IReadOnlyDictionary<int,ZoneLevelRange> BaseLevels { get; } = new Dictionary<int,ZoneLevelRange>();
    private sealed record Source(string File, string Url, string Sha256, long RetrievedAt, string? Marker=null);
    private sealed record Frame(int GameMap, double South, double East, double North, double West)
    {
        public MapPoint Project(double x,double y) => new((West-y)/(West-East),(North-x)/(North-South));
    }
    private readonly Dictionary<int, Frame> alternateAdviceFrames = [];
    private static int Int(Row row,string field) => int.Parse(row[field],CultureInfo.InvariantCulture);
    private static double Number(Row row,string field) => double.Parse(row[field],CultureInfo.InvariantCulture);
    private static bool Named(string text) => text.Length is > 0 and <= 240 && !text.Any(char.IsControl);
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    internal RetailAtlas(Stream input,byte[]? original=null) : this(input, original, GameFiles.RetailArtwork) { }

    private RetailAtlas(Stream input, byte[]? original, bool hasTerrain)
    {
        this.hasTerrain = hasTerrain;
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
            SourceRevision:SourceCommit,RetrievedAt:receipts.Min(r=>r.RetrievedAt)) { Edition = "Retail" };
        if (files.ContainsKey("SkillLine.csv"))
        {
            SkillLines = Table("SkillLine").Where(r=>Int(r,"ParentSkillLineID")>0 && Named(r["DisplayName_lang"]))
                .Select(r=>new SkillLine(Int(r,"ID"),Int(r,"ParentSkillLineID"),r["DisplayName_lang"])).ToDictionary(s=>s.Id);
            if (SkillLines.Count==0) throw new InvalidDataException("Missing expansion skill identities.");
        }
        foreach(var source in Sources)
            records.Add(new("sources",source.Sha256,source.Url,source,source.Url.Contains("wago.tools")?db:community));
        var allMaps = Table("UiMap").Where(r => Int(r,"ID") > 0).ToArray();
        var ui=allMaps.Where(r=>Named(r["Name_lang"])).ToDictionary(r=>Int(r,"ID"));
        var assignments=Table("UiMapAssignment");
        var frames=assignments.Where(r=>Number(r,"UiMin_0")==0 && Number(r,"UiMin_1")==0
            && Number(r,"UiMax_0")==1 && Number(r,"UiMax_1")==1)
            .GroupBy(r=>Int(r,"UiMapID")).Select(g=>(g.Key,Frames:g.Select(r=>new Frame(Int(r,"MapID"),
                Number(r,"Region_0"),Number(r,"Region_1"),Number(r,"Region_3"),Number(r,"Region_4")))
                .Where(f=>f.North>f.South && f.West>f.East).Distinct().Take(2).ToArray()))
            .Where(x=>x.Frames.Length==1).ToDictionary(x=>x.Key,x=>x.Frames[0]);
        var unambiguousOutdoorMaps = assignments.GroupBy(row => Int(row, "UiMapID"))
            .Where(group => group.Take(2).Count() == 1 && group.All(row =>
                Int(row, "WMODoodadPlacementID") == 0 && Int(row, "WMOGroupID") == 0));
        foreach (var group in unambiguousOutdoorMaps)
            if (frames.TryGetValue(group.Key, out var frame)) alternateAdviceFrames.Add(group.Key, frame);
        var world=ui.Where(p=>Int(p.Value,"Type") is >= 0 and <= 3).ToDictionary(p=>p.Key,p=>
            new MapDefinition(p.Key,p.Value["Name_lang"],"",urls["UiMap.csv"],"",[]));
        WorldZones.UnionWith(world.Keys.Where(id=>Int(ui[id],"System")==0 && Int(ui[id],"Type")==3));
        var areaTable = files.ContainsKey("AreaTable.csv") ? Table("AreaTable").ToDictionary(r=>Int(r,"ID")) : null;
        if (inputs.TryGetValue("ContentTuning.csv",out var tuning))
        {
            var levels=new Dictionary<int,ZoneLevelRange>();
            var rows=Table("ContentTuning").ToDictionary(r=>Int(r,"ID"));
            var sources=Sources.Where(s=>s.Url==tuning.Url || s.Url==urls["UiMap.csv"]).ToArray();
            var proof=new GameDataProvenance("Retail DB2 base levels only. Character scaling and phase can differ. No access or encounter safety inference.",
                SourceClient,Revision,RetrievedAt:tuning.RetrievedAt,Sources:sources);
            var owners=assignments.ToLookup(r=>Int(r,"UiMapID"));
            var areaProof=proof with { Evidence="Single full-map area with matching world and name. "+proof.Evidence,
                Sources=sources.Concat(Sources.Where(s=>s.Url==urls["UiMapAssignment.csv"] ||
                    s.Url==urls.GetValueOrDefault("AreaTable.csv"))).ToArray() };
            foreach (var id in WorldZones)
            {
                var key=Int(ui[id],"ContentTuningID");
                var evidence=proof;
                if (key==0 && areaTable!=null && frames.TryGetValue(id,out var frame) &&
                    owners[id].Take(2).ToArray() is [var owner] && Int(owner,"AreaID")>0 &&
                    areaTable.TryGetValue(Int(owner,"AreaID"),out var area) && Int(area,"ContinentID")==frame.GameMap &&
                    area["AreaName_lang"]==world[id].Name)
                {
                    key=Int(area,"ContentTuningID");
                    evidence=areaProof;
                }
                if (key<=0 || !rows.TryGetValue(key,out var row) ||
                    Int(row,"MinLevelScalingOffset")!=0 || Int(row,"MaxLevelScalingOffset")!=0) continue;
                var min=Int(row,"MinLevelSquish");
                var max=Int(row,"MaxLevelSquish");
                if (min<=0 || max<min || max>255) continue;
                var range=new ZoneLevelRange(min,max,tuning.Url);
                levels.Add(id,range);
                records.Add(new("zoneLevels",id.ToString(CultureInfo.InvariantCulture),world[id].Name,range,evidence,id));
            }
            if (levels.Count==0) throw new InvalidDataException("Missing Retail zone level ranges.");
            BaseLevels=levels;
        }
        var artLinks = Table("UiMapXMapArt").ToLookup(r => Int(r, "UiMapID"));
        foreach (var group in artLinks)
        {
            var bases = group.Where(r => Int(r, "PhaseID") == 0).Take(2).ToArray();
            if (bases.Length != 1) continue;
            if (group.Count() == 1) FlightArt[group.Key] = Int(bases[0], "UiMapArtID");
            else
            {
                var art = Int(bases[0], "UiMapArtID");
                PhasedBaseArt[group.Key] = art;
                alternateArtwork[group.Key] = group.Where(row => Int(row, "PhaseID") > 0 && Int(row, "UiMapArtID") != art)
                    .GroupBy(row => Int(row, "UiMapArtID"))
                    .Select(rows => new PhaseArtwork(rows.Key, rows.Select(row => Int(row, "PhaseID")).Distinct().Order().ToArray()))
                    .OrderBy(item => item.Phases[0]).ToArray();
            }
        }
        var unphased=FlightArt.Keys.ToHashSet();
        UnconditionalZones.UnionWith(WorldZones.Where(id=>unphased.Contains(id) && Int(ui[id],"VisibilityPlayerConditionID")==0));
        FlightContinents.UnionWith(ui.Where(p => Int(p.Value,"System") == 0 && Int(p.Value,"Type") == 2
            && unphased.Contains(p.Key)).Select(p => p.Key));
        foreach(var group in assignments.Where(r=>Int(r,"AreaID")>0 && Number(r,"UiMin_0")==0 && Number(r,"UiMin_1")==0
            && Number(r,"UiMax_0")==1 && Number(r,"UiMax_1")==1).GroupBy(r=>Int(r,"UiMapID")))
        {
            var ids=group.Select(r=>Int(r,"AreaID")).Distinct().Take(2).ToList();
            if(ids.Count==1 && unphased.Contains(group.Key) && world.ContainsKey(group.Key) && frames.ContainsKey(group.Key))
                areas.Add(group.Key,ids[0]);
        }
        // A single unphased floor can use a unique area image. Never guess a
        // numbered floor for instances that share an area or game map.
        var singleFloors = assignments.Where(r => ui.TryGetValue(Int(r,"UiMapID"),out var row) && Int(row,"Type") is 3 or 4 or 6)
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
        WorldLinks = links.ToArray();
        var instances=Table("JournalInstance").ToDictionary(r=>Int(r,"ID"));
        var gameMaps = Table("Map").ToDictionary(r => Int(r,"ID"));
        // The fallback uses a single full terrain frame or a compatible set
        // of model assignments. Authored artwork retains its own identity.
        foreach (var group in assignments.GroupBy(row => Int(row, "UiMapID")))
        {
            if (!ui.ContainsKey(group.Key)) continue;
            var frame = group.First();
            var gameMapId = Int(frame, "MapID");
            if (!gameMaps.TryGetValue(gameMapId, out var physical)) continue;
            var wdt = Int(physical, "WdtFileDataID");
            if (wdt <= 0) continue;
            var authored = artLinks.Contains(group.Key);
            // A standalone detail retains the complete assignment identity without a map transform.
            MinimapSource[] details = authored ? [] : group.Where(row => Int(row, "MapID") == gameMapId &&
                    Int(row, "WMODoodadPlacementID") >= 0 && Int(row, "WMOGroupID") > 0)
                .Select(row => new MinimapSource(Int(row, "ID"), gameMapId, wdt, false,
                    ModelGroupId: Int(row, "WMOGroupID"), ModelPlacementId: Int(row, "WMODoodadPlacementID")))
                .OrderBy(source => source.AssignmentId).ToArray();
            if (details.Length > 0) modelMinimapDetails.Add(group.Key, details);
            if (details.Length > 0 && group.Where(row => Int(row, "MapID") == gameMapId &&
                    Int(row, "WMODoodadPlacementID") == 0 && Int(row, "WMOGroupID") == 0 &&
                    Number(row, "UiMin_0") == 0 && Number(row, "UiMin_1") == 0 &&
                    Number(row, "UiMax_0") == 1 && Number(row, "UiMax_1") == 1 &&
                    Number(row, "Region_0") < Number(row, "Region_3") && Number(row, "Region_1") < Number(row, "Region_4"))
                    .Take(2).ToArray() is [var terrain])
                alternateTerrainFrames.Add(group.Key, new(Int(terrain, "ID"), gameMapId, wdt, false));
            if (authored && SourceClient == Client)
                LoadGnomereganHeritageArtwork(group.Key, gameMapId, wdt, group);
            string[] edges = ["Region_0", "Region_1", "Region_3", "Region_4"];
            if (group.Any(row => Int(row, "MapID") != gameMapId ||
                    Number(row, "UiMin_0") != 0 || Number(row, "UiMin_1") != 0 ||
                    Number(row, "UiMax_0") != 1 || Number(row, "UiMax_1") != 1 ||
                    Number(row, "Region_2") != -1000000 || Number(row, "Region_5") != 1000000 ||
                    edges.Any(field => Math.Abs(Number(row, field) - Number(frame, field)) > .005))) continue;
            if (!authored && group.All(row => Int(row, "WMODoodadPlacementID") > 0 && Int(row, "WMOGroupID") > 0))
            {
                minimapArtwork[group.Key] = new(null, gameMapId, wdt, false,
                    group.Select(row => Int(row, "ID")).Order().ToArray());
                continue;
            }
            if (SourceClient == Client && group.Key == 2259 && gameMapId == 2689 && wdt == 5363899 &&
                artLinks[group.Key].Select(row => Int(row, "UiMapArtID")).SequenceEqual([1856]))
            {
                var dryAssignments = group.Where(row => Int(row, "WMODoodadPlacementID") == 64281045)
                    .OrderBy(row => Int(row, "ID")).ToArray();
                if (dryAssignments.Select(row => (Int(row, "ID"), Int(row, "WMOGroupID")))
                    .SequenceEqual([(69186, 71655), (69187, 71657), (69188, 71658)]))
                    terrainArtworkVersions.Add(group.Key, new(null, gameMapId, wdt, false,
                        dryAssignments.Select(row => Int(row, "ID")).ToArray()));
            }
            // The Black Empire terrain image uses the exact authored room's assigned frame.
            if (SourceClient == Client && group.Key == 2228 && gameMapId == 2668 && wdt == 5347738 &&
                artLinks[group.Key].Select(row => Int(row, "UiMapArtID")).SequenceEqual([1829]) &&
                group.All(row => Int(row, "WMODoodadPlacementID") == 44733890) &&
                group.Select(row => (Int(row, "ID"), Int(row, "WMOGroupID"))).Order()
                    .SequenceEqual([(67436, 68662), (67437, 68663)]))
                terrainArtworkVersions.Add(group.Key, new(67436, gameMapId, wdt, false));
            // Both native Void Zone assignments use the same outdoor viewport.
            if (SourceClient == Client && group.Key == 2257 && gameMapId == 2695 && wdt == 5418653 &&
                artLinks[group.Key].Select(row => Int(row, "UiMapArtID")).SequenceEqual([1865]) &&
                group.OrderBy(row => Int(row, "OrderIndex"))
                    .Select(row => (Int(row, "ID"), Int(row, "AreaID"), Int(row, "WMOGroupID"), Int(row, "WMODoodadPlacementID")))
                    .SequenceEqual([(67564, 15058, 0, 0), (67616, 15083, 0, 0)]))
                terrainArtworkVersions.Add(group.Key, new(67564, gameMapId, wdt, false));
            if (group.Skip(1).Any() || Int(frame, "WMODoodadPlacementID") != 0 || Int(frame, "WMOGroupID") != 0)
                continue;
            const double halfTileGrid = 32 * 1600d / 3;
            var outside = edges.Any(field => Math.Abs(Number(frame, field)) > halfTileGrid);
            if (!authored)
                minimapArtwork[group.Key] = new(Int(frame, "ID"), gameMapId, wdt, outside);
            else if (!outside && Number(frame, "Region_0") < Number(frame, "Region_3") &&
                     Number(frame, "Region_1") < Number(frame, "Region_4"))
                terrainArtworkVersions[group.Key] = new(Int(frame, "ID"), gameMapId, wdt, false);
        }
        foreach (var (journalId,instance) in instances)
        {
            var gameId=Int(instance,"MapID");
            if (gameMaps.TryGetValue(gameId,out var game) && Int(game,"InstanceType") is 1 or 2)
                journalMaps[journalId]=(gameId,Int(game,"InstanceType")==2?"Raid":"Dungeon");
        }
        var groups=Table("UiMapGroupMember").GroupBy(r=>Int(r,"UiMapID")).ToDictionary(g=>g.Key,g=>g.First());
        var encounters=Table("JournalEncounter").ToDictionary(r=>Int(r,"ID"));
        var placed=new Dictionary<string,JournalEntry>();
        var journalEntries=encounters.Values.Where(e=>Named(e["Name_lang"]) &&
            instances.TryGetValue(Int(e,"JournalInstanceID"),out var entry) && Named(entry["Name_lang"]))
            .Select(e=>new JournalEntry(Int(e,"ID"),Int(e,"JournalInstanceID"),
                Int(e,"DungeonEncounterID") is >0 and var keyId ? keyId : null,e["Name_lang"],
                instances[Int(e,"JournalInstanceID")]["Name_lang"],urls["JournalEncounter.csv"]))
            .ToDictionary(e=>e.JournalEncounterId);
        var floors=new Dictionary<int,MapDefinition>();
        // A floor can span several terrain rectangles or have no encounter at all.
        // Its native image and journal pins use UI coordinates, never a world projection.
        var locations = Table("JournalEncounterXMapLoc").ToLookup(r => Int(r, "UiMapID"));
        var journal = instances.Values.ToLookup(r => Int(r, "MapID"));
        foreach (var assignment in assignments.GroupBy(r => Int(r, "UiMapID")))
        {
            var id = assignment.Key;
            if (!ui.TryGetValue(id, out var info) || Int(info, "Type") is not (3 or 4 or 6)) continue;
            var ids = assignment.Select(r => Int(r, "MapID")).Where(n => n >= 0).Distinct().Take(2).ToArray();
            if (ids.Length != 1 || !gameMaps.TryGetValue(ids[0], out var game) ||
                Int(game, "InstanceType") is not (1 or 2)) continue;
            var gameId = ids[0];
            var names = journal[gameId].Select(r => r["Name_lang"]).Where(Named).Distinct().ToArray();
            var name = names.Length == 1 ? names[0] : game["MapName_lang"];
            if (!Named(name)) continue;
            var group = groups.GetValueOrDefault(id);
            var title = group != null && Named(group["Name_lang"]) ? group["Name_lang"] : info["Name_lang"];
            var meta = new InstanceFloorReference("retail-" + gameId, name, Int(game,"InstanceType")==2 ? "Raid" : "Dungeon",
                gameId, Int(info,"ParentUiMapID"), group is null ? 1 : Int(group,"FloorIndex")+1, title,
                SourceClient, Build.Split('.').Last(), UiMapId:id);
            var key = Hash(Encoding.UTF8.GetBytes($"{Revision}/{id}/{gameId}"));
            var floor = new MapDefinition(FloorBase+id, name == title ? name : name+" · "+title, "", urls["UiMapAssignment.csv"], key, [], meta);
            floors.Add(id, floor);
            links.Add(new(floor.Id,meta.ParentMapId,floor.Name,null,meta.Kind));
            foreach (var row in locations[id])
            {
                if (!journalEntries.TryGetValue(Int(row,"JournalEncounterID"), out var encounter) ||
                    gameId != Int(instances[encounter.JournalInstanceId],"MapID")) continue;
                var point = new MapPoint(Number(row,"Map_0"),Number(row,"Map_1"));
                if (!point.Valid || point.X == 0 || point.Y == 0) continue;
                var locationId="encounter:"+row["ID"];
                placed.Add(locationId,encounter);
                floor.Points.Add(new(locationId,floor.Id,encounter.Name,"Boss",point.X,point.Y,
                    "Retail Encounter Journal",urls["JournalEncounterXMapLoc.csv"],"Journal location. Difficulty and visibility may vary."));
            }
        }
        // A world journal can reuse a raid's game map. Require an independently placed
        // sibling in the same journal before associating an unplaced entry with an instance.
        var located=placed.Values.Select(e=>e.JournalEncounterId).ToHashSet();
        var confirmed=placed.Values.Select(e=>e.JournalInstanceId).ToHashSet();
        var missing=journalEntries.Values.Where(e=>!located.Contains(e.JournalEncounterId)).ToArray();
        var byInstance=missing.Where(e=>confirmed.Contains(e.JournalInstanceId))
            .ToLookup(e=>Int(instances[e.JournalInstanceId],"MapID"));
        foreach (var (id,floor) in floors.ToArray())
        {
            var meta=floor.Instance!;
            var names=byInstance[meta.GameMapId].Select(e=>e.Name).Distinct().Order().ToList();
            if (names.Count>0) floors[id]=floor with { Instance=meta with { UnplacedBosses=names } };
        }
        foreach (var entry in missing)
        {
            var associated=confirmed.Contains(entry.JournalInstanceId);
            if (!associated) UnmappedJournal.Add(entry);
            var slug=associated ? "retail-"+instances[entry.JournalInstanceId]["MapID"] : null;
            records.Add(new("bosses","journal:"+entry.JournalEncounterId,entry.Name,
                new { entry,positionAvailable=false,instanceSlug=slug,
                    scope="Journal entry only. No floor, position, current availability or completion established." },
                db,Instance:associated ? slug+" "+entry.Journal : null,Category:associated?"Boss":"Journal"));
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
        var portalFrames=new Dictionary<int,PortalFrame>();
        var byMap=assignments.ToLookup(row=>Int(row,"UiMapID"));
        foreach (var group in byMap)
        {
            if (SourceClient!=Client || SourceCommit!=Commit) break;
            var id=group.Key;
            if (!ui.TryGetValue(id,out var child) || Int(child,"System")!=0 || Int(child,"Type") is not (4 or 5 or 6)
                || Int(child,"VisibilityPlayerConditionID")!=0 || !unphased.Contains(id)
                || !frames.TryGetValue(id,out var inner) || !gameMaps.TryGetValue(inner.GameMap,out var game)
                || Int(game,"InstanceType")!=0 || group.Any(row=>Int(row,"MapID")!=inner.GameMap ||
                    Number(row,"Region_3")<=Number(row,"Region_0") || Number(row,"Region_4")<=Number(row,"Region_1") ||
                    Number(row,"UiMin_0")!=0 || Number(row,"UiMin_1")!=0 ||
                    Number(row,"UiMax_0")!=1 || Number(row,"UiMax_1")!=1)) continue;
            var parent=Int(child,"ParentUiMapID");
            if (!world.ContainsKey(parent) || Int(ui[parent],"System")!=0 || Int(ui[parent],"Type") is not (2 or 3)
                || Int(ui[parent],"VisibilityPlayerConditionID")!=0 || !unphased.Contains(parent)
                || !frames.TryGetValue(parent,out var outer) || inner.GameMap!=outer.GameMap) continue;
            // Underground and multi-floor maps supply a horizontal reference only.
            var outdoor=Int(child,"Type")==6 && WorldZones.Contains(parent) && group.Count()==1 &&
                Int(group.First(),"AreaID")>0 && Int(group.First(),"WMODoodadPlacementID")==0 && Int(group.First(),"WMOGroupID")==0;
            var insets=byMap[parent].Where(row=>Number(row,"UiMin_0")!=0 || Number(row,"UiMin_1")!=0 ||
                Number(row,"UiMax_0")!=1 || Number(row,"UiMax_1")!=1).ToArray();
            portalFrames[id]=new(parent,child["Name_lang"],inner,outer,outdoor,insets);
        }
        var transport=ReadNodes(files,world,instances,nodes,community,portalFrames);
        var charts = assignments.Where(r => world.ContainsKey(Int(r,"UiMapID")) && unphased.Contains(Int(r,"UiMapID"))
            && Int(ui[Int(r,"UiMapID")],"System") == 0 && Int(ui[Int(r,"UiMapID")],"Type") is 2 or 3
            && Number(r,"Region_3") > Number(r,"Region_0") && Number(r,"Region_4") > Number(r,"Region_1"))
            .ToLookup(r => Int(r,"MapID"));
        var flights=new List<FlightReference>();
        var interiors=assignments.Where(r=>ui.TryGetValue(Int(r,"UiMapID"),out var info)
            && Int(info,"System")==0 && Int(info,"Type") is 4 or 6).ToLookup(r=>Int(r,"MapID"));
        foreach(var (id,node) in nodes.Where(p=>Named(p.Value["Name_lang"])))
        {
            transport.TryGetValue("TAXI_"+id,out var pin);
            taxiPositions["flight:"+id]=new(Int(node,"ContinentID"),Number(node,"Pos_0"),Number(node,"Pos_1"),Number(node,"Pos_2"));
            if (Int(node,"ConditionID") != 0 || Int(node,"VisibilityConditionID") != 0) restrictedTaxis.Add("flight:"+id);
            var chartPin = FlightPosition(node, charts[Int(node,"ContinentID")], ui, pin, urls["TaxiNodes.csv"]);
            if (chartPin == null && pin != null && frames.TryGetValue(pin.MapId, out var zone))
            {
                // A phased taxi may only have a public zone position. Reproject that reference
                // through its own game map, never through an unrelated instance's coordinates.
                var parents = frames.Where(p => FlightContinents.Contains(p.Key) && p.Value.GameMap == zone.GameMap
                    && p.Value.Project(zone.North,zone.West).Valid && p.Value.Project(zone.South,zone.East).Valid)
                    .OrderBy(p => p.Value.North-p.Value.South).ToArray();
                if (parents.Length > 0)
                {
                    var point = parents[0].Value.Project(zone.North-pin.Y*(zone.North-zone.South),
                        zone.West-pin.X*(zone.West-zone.East));
                    if (point.Valid) chartPin = pin with { Id = "flight:"+id, MapId = parents[0].Key, X = point.X, Y = point.Y };
                }
            }
            if (chartPin==null && pin==null && (Int(node,"Flags") & 3)!=0)
                chartPin=InteriorFlight(node,interiors[Int(node,"ContinentID")],ui,floors,urls["TaxiNodes.csv"]);
            if (chartPin != null) FlightChart.Add(chartPin.Id, chartPin);
            // Either faction's map flag identifies a public map entry, never personal eligibility.
            if ((Int(node,"Flags") & 3) != 0 || pin != null) FlightMapNodes.Add("flight:" + id);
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
        // Include competing phases and inset rectangles when testing spatial uniqueness.
        var zoneRows = assignments.Where(r => ui.TryGetValue(Int(r,"UiMapID"),out var info)
            && Int(info,"Type")==3 && Int(info,"System")==0).ToArray();
        var areaOwners = zoneRows.ToLookup(r=>Int(r,"AreaID"),r=>Int(r,"UiMapID"));
        if (areaTable != null) ReadAreaViews(Table,areaTable,world,frames,db,areaOwners,ui,zoneRows);
        var rectangles = zoneRows.Select(r => (Id:Int(r,"UiMapID"), Bounds:new Frame(Int(r,"MapID"),
            Number(r,"Region_0"),Number(r,"Region_1"),Number(r,"Region_3"),Number(r,"Region_4"))))
            .Where(r=>r.Bounds.North>r.Bounds.South && r.Bounds.West>r.Bounds.East)
            .ToLookup(r=>r.Bounds.GameMap);
        var anchors = transport.Values.ToLookup(p => p.MapId);
        // Use the parser's direction checks, including verified return sailings.
        var sailings = routes.Where(r => r.Mode == "Boat").ToArray();
        var shipDepartures = sailings.Select(t => t.A.Id).ToHashSet();
        foreach (var route in sailings)
            transfers.Add((route.A, route.B with { ShipDeparture = route.B.Category == "Landmark" &&
                shipDepartures.Contains(route.B.Id) }, "ship"));
        var portalDepartures = transfers.Where(t => t.Method == "portal").Select(t => t.From.Id).ToHashSet();
        var docks = transport.Where(p => p.Key.StartsWith("DOCK_", StringComparison.Ordinal)).Select(p => p.Value);
        foreach (var pin in docks.Concat(transfers.Select(t => t.From)).Concat(walks.Select(w => w.From)).DistinctBy(p => p.Id))
            if (pin.Category == "Landmark")
                world[pin.MapId].Points.Add(pin with { ShipDeparture = shipDepartures.Contains(pin.Id),
                    PortalDeparture = portalDepartures.Contains(pin.Id) && !pin.Id.StartsWith("retail:DOCK_", StringComparison.Ordinal) });
        var areaRows=Table("AreaPOI");
        foreach(var row in areaRows.Where(r=>Named(r["Name_lang"])))
        {
            MapPoi? landmark = null;
            var terrain=false;
            var areaId=Int(row,"AreaID");
            int? journalId=null;
            var category="Landmark";
            if (Int(row,"PoiDataType")==1 && Int(row,"PoiData") is >0 and var key &&
                Entrance(key) is {} instance && instance.Kind==row["Description_lang"] &&
                instances[key]["Name_lang"]==row["Name_lang"])
            {
                journalId=key;
                category=instance.Kind;
            }
            // An unassigned icon needs its own description and an uncontested frame.
            var unassigned=areaId==0 && Int(row,"UiTextureAtlasMemberID")>0 && Named(row["Description_lang"]);
            // Search static landmarks only. Layered zones require an exact area
            // assignment or independent nearby evidence for the same place.
            if (Int(row,"PlayerConditionID")==0 && Int(row,"WorldStateID")==0 && Int(row,"UiWidgetSetID")==0
                && Int(row,"WMOGroupID")==0 && (Int(row,"PoiDataType")==0 || journalId!=null) && (areaId>0 || unassigned))
            {
                var name = row["Name_lang"];
                var x = Number(row,"Pos_0"); var y = Number(row,"Pos_1");
                var possible = zones[Int(row,"ContinentID")].Select(p => (Map:p.Key, Point:p.Value.Project(x,y)))
                    .Where(p => p.Point.Valid && (x!=0 || y!=0)).ToArray();
                var matches = possible.Where(p => !unassigned && areas.GetValueOrDefault(p.Map)==areaId).ToArray();
                if (!unassigned && matches.Length != 1 && areaTable != null
                    && ParentZone(Int(row,"AreaID"),Int(row,"ContinentID"),areaTable,areaOwners) is {} owner
                    && Int(ui[owner],"VisibilityPlayerConditionID")==0)
                    matches = possible.Where(p => p.Map==owner).ToArray();
                if (!unassigned && matches.Length != 1)
                    matches = possible.Where(p => anchors[p.Map].Any(a =>
                        (a.Name.Equals(name,StringComparison.OrdinalIgnoreCase) || a.Name.StartsWith(name+",",StringComparison.OrdinalIgnoreCase)
                        || a.Name.StartsWith(name+" ",StringComparison.OrdinalIgnoreCase))
                        && Math.Abs(a.X-p.Point.X)<.10 && Math.Abs(a.Y-p.Point.Y)<.10)).ToArray();
                var spatial = false;
                if (matches.Length == 0 && possible is [var only] && Int(ui[only.Map],"System")==0
                    && Int(ui[only.Map],"VisibilityPlayerConditionID")==0
                    && (unassigned || !areaOwners[areaId].Any())
                    && !rectangles[Int(row,"ContinentID")].Any(r=>r.Id!=only.Map && r.Bounds.Project(x,y).Valid))
                {
                    matches = possible;
                    spatial = true;
                }
                if (unassigned && matches.Length==0 && possible.Length>0)
                {
                    matches=possible.Where(p=>OwnsTerrainPoint(p.Map,frames[p.Map],p.Point)).ToArray();
                    terrain=matches.Length==1;
                }
                if (matches is [var match] && (journalId==null || WorldZones.Contains(match.Map)
                    && Int(ui[match.Map],"VisibilityPlayerConditionID")==0))
                {
                    landmark = new("retail:area:"+row["ID"],match.Map,name,category,match.Point.X,match.Point.Y,
                        "Retail AreaPOI",urls["AreaPOI.csv"],unassigned
                            ? row["Description_lang"] + (terrain
                                ? ". Zone identified by Mainline terrain without an area ID. Availability unknown."
                                : ". Projected from a unique zone frame without an area ID. Availability unknown.")
                            : spatial
                            ? "Projected from a single Retail zone frame. Availability may vary by phase."
                            : "Public landmark. Availability may vary by phase.");
                    if (journalId!=null) landmark=landmark with {JournalInstanceId=journalId,
                        Notes="Encounter Journal entrance. Access and floor unknown. "+landmark.Notes};
                    world[match.Map].Points.Add(landmark);
                }
            }
            records.Add(new("pois","area:"+row["ID"],row["Name_lang"],new {areaID=row["AreaID"],gameMap=row["ContinentID"],journalInstanceId=journalId,
                location=landmark is null ? null : new { landmark.X, landmark.Y, landmark.SourceUrl, landmark.Notes,
                    terrainHash=terrain ? GameFiles.Files.Single(item=>item.Name=="Retail.terrain.zip").Hash : null },
                condition=row["PlayerConditionID"],worldState=row["WorldStateID"],availability="Unknown. Check observed map."},db,landmark?.MapId,Category:category));
        }
        // A journal can have several entrances. Prefer the DB2 position only
        // on its own map. Independent community pins remain unverified.
        var placedEntrances=world.Values.SelectMany(m=>m.Points).Where(p=>p.JournalInstanceId!=null)
            .Select(p=>(p.MapId,p.JournalInstanceId)).ToHashSet();
        foreach (var entrance in transport.Values.Where(p=>p.Category is "Dungeon" or "Raid"))
            if (!placedEntrances.Contains((entrance.MapId,entrance.JournalInstanceId)))
                world[entrance.MapId].Points.Add(entrance);
        foreach(var link in links)
        {
            records.Add(new("maps",link.MapId.ToString(),link.Name,link,db,link.MapId,Category:link.Kind));
            records.Add(new("mapHierarchy",link.MapId.ToString(),link.Name,link,db,link.MapId,Category:link.Kind));
        }
        foreach(var floor in floors.Values)
        {
            records.Add(new("instances",floor.Id.ToString(),floor.Name,new {floor.Instance,displayMapId=floor.Id,
                floorKey="floor:"+floor.ArtSha256[..16],coordinateSystem="Private floor only"},db,floor.Id,floor.Name,floor.Instance!.Kind));
            foreach(var pin in floor.Points)
                records.Add(new("bosses",pin.Id,pin.Name,new {pin.X,pin.Y,positionAvailable=true,entry=placed[pin.Id],
                    bossKey="floor:"+floor.ArtSha256[..16]+":"+pin.Id,locationSource=pin.SourceUrl},
                    db,floor.Id,floor.Instance.Slug+" "+floor.Name+" "+placed[pin.Id].Journal,"Boss"));
        }
        World=world.Values.OrderBy(m=>m.Name).ToList();
        Floors=floors.Values.OrderBy(m=>m.Name).ToList();
        // Other UI frames (caves, scenarios, battlegrounds) are display-only.
        // Do not turn their parent links into transforms or outdoor lookup records.
        var other = new List<MapDefinition>();
        var uiByGameMap = assignments.ToLookup(row => Int(row, "MapID"), row => Int(row, "UiMapID"));
        var assignmentsByUi = assignments.ToLookup(row => Int(row, "UiMapID"));
        foreach (var row in allMaps)
        {
            var id = Int(row, "ID");
            if (world.ContainsKey(id) || floors.ContainsKey(id)) continue;
            var parent = Int(row, "ParentUiMapID");
            var name = Named(row["Name_lang"]) ? row["Name_lang"]
                : ui.TryGetValue(parent, out var parentMap) ? parentMap["Name_lang"] + " · Local map" : "Unnamed map";
            if (MinimapArtworkSource(id) is { ModelAssignmentIds: not null } minimap &&
                uiByGameMap[minimap.GameMapId].All(owner => owner == id) &&
                gameMaps.TryGetValue(minimap.GameMapId, out var scenario) && Int(scenario, "InstanceType") == 5 &&
                Named(scenario["MapName_lang"]))
                name = scenario["MapName_lang"];
            if (groups.TryGetValue(id, out var group) && Named(group["Name_lang"]) && group["Name_lang"] != name)
                name += " · " + group["Name_lang"];
            var display = new MapDefinition(id, name, "", urls["UiMap.csv"], "", []);
            other.Add(display);
            if (parent > 0 && parent != id && Int(row, "System") == 0 && Int(row, "Type") == 5 &&
                Int(row, "VisibilityPlayerConditionID") == 0 && FlightArt.TryGetValue(id, out var interiorArt))
            {
                if (!interiorArtwork.TryGetValue(parent, out var previewList)) interiorArtwork[parent] = previewList = [];
                var label = InteriorArtworkName(id, name, assignmentsByUi[id], areaTable);
                previewList.Add(new(id, interiorArt, label));
            }
            if (Int(row, "System") == 3 && Int(row, "Type") == 6 && FlightArt.ContainsKey(id))
                minimapDisplayMaps.Add(id, display);
            links.Add(new(id, parent > 0 && parent != id ? floors.GetValueOrDefault(parent)?.Id ?? parent : null,
                name, null, "Region"));
        }
        Maps=[..World,..Floors,..other.OrderBy(m => m.Name),..LoadTaleboundMaps(gameMaps, areaTable, uiByGameMap, links)];
        // IllidansRock (area 7576) has no verified playable destination.
        // Keep its UI map identity available for interpreting observations.
        if (assignments.Any(r => Int(r, "UiMapID") == 645 && Int(r, "MapID") == 1462 && Int(r, "AreaID") == 7576))
            hiddenBrowseMaps.Add(645);
        BrowseMaps = Maps.Where(m => CanBrowseMap(m.Id)).ToArray();
        Hierarchy=new(links);
        LoadMapSelections(ui, assignments, frames, files.ContainsKey("UiMapLink.csv") ? Table("UiMapLink") : []);
        LoadMapVersions(ui, assignments, gameMaps, frames, groups);
        LoadTerrainDetails(areaTable, floors);
        LoadUnassignedTerrainOverviews(ui, gameMaps, areaTable, assignments, artLinks);
        if(files.TryGetValue("fishing.json",out var fishing))
        {
            Fishing=FishingReferences.Parse(fishing,World);
            var receipt=inputs["fishing.json"];
            records.AddRange(FishingReferences.Records(Fishing,
                new("Retail community catch samples. Rates and exact build unknown.",SourceRevision:receipt.Sha256,
                    RetrievedAt:receipt.RetrievedAt,Sources:[new(receipt.Url,receipt.Sha256,receipt.RetrievedAt)])
                    { Edition = "Retail" }));
        }
        if(World.Count==0 || Floors.Count==0 || nodes.Count==0) throw new InvalidDataException("Incomplete Retail catalogue.");
    }

    // Chart-only information. Never insert an indoor projection into outdoor flight or route data.
    private MapPoi? InteriorFlight(Row node,IEnumerable<Row> rows,Dictionary<int,Row> ui,
        Dictionary<int,MapDefinition> floors,string source)
    {
        var x=Number(node,"Pos_0");
        var y=Number(node,"Pos_1");
        var z=Number(node,"Pos_2");
        if (x==0 && y==0) return null;
        var matches=new List<(int Map,MapPoint Point,bool Default)>();
        foreach (var row in rows)
        {
            if (z<Number(row,"Region_2") || z>Number(row,"Region_5")
                || ProjectFlight(row,x,y) is not {} position) continue;
            var map=Int(row,"UiMapID");
            if (!FlightArt.ContainsKey(map) || Int(ui[map],"VisibilityPlayerConditionID")!=0) return null;
            matches.Add((floors.GetValueOrDefault(map)?.Id ?? map,position.Point,
                Int(row,"WMODoodadPlacementID")==0 && Int(row,"WMOGroupID")==0));
        }
        if (matches.Count==0 || matches.Any(m=>m.Map!=matches[0].Map)) return null;
        var first=matches[0];
        var id="flight:"+node["ID"];
        if (!matches.Any(m=>m.Default) || matches.Any(m=>m.Point!=first.Point))
        {
            FlightMapOnly.Add(id,first.Map);
            return null;
        }
        return new(id,first.Map,node["Name_lang"],"Flight",first.Point.X,first.Point.Y,
            "Retail TaxiNodes and UiMapAssignment",source,"Local map reference only. Access and active floor unknown.");
    }

    private static (MapPoint Point,double Area)? ProjectFlight(Row row,double x,double y)
    {
        var frame = new Frame(Int(row,"MapID"), Number(row,"Region_0"), Number(row,"Region_1"),
            Number(row,"Region_3"), Number(row,"Region_4"));
        if (frame.North<=frame.South || frame.West<=frame.East) return null;
        var local = frame.Project(x,y);
        if (!local.Valid) return null;
        // Some maps use multiple game maps placed in separate subrectangles.
        var bounds = new MapBounds(Number(row,"UiMin_0"), Number(row,"UiMin_1"),
            Number(row,"UiMax_0") - Number(row,"UiMin_0"), Number(row,"UiMax_1") - Number(row,"UiMin_1"));
        if (!bounds.Valid || bounds.Apply(local) is not { Valid: true } point) return null;
        return (point,(frame.North-frame.South)*(frame.West-frame.East));
    }

    private static MapPoi? FlightPosition(Row node, IEnumerable<Row> assignments, Dictionary<int, Row> ui,
        MapPoi? pin, string source)
    {
        var id = "flight:" + node["ID"];
        var x = Number(node,"Pos_0");
        var y = Number(node,"Pos_1");
        if (x == 0 && y == 0) return null;
        var candidates = new List<(int Map, MapPoint Point, int Type, double Area)>();
        foreach (var row in assignments)
        {
            if (ProjectFlight(row,x,y) is not {} position) continue;
            var map = Int(row,"UiMapID");
            candidates.Add((map, position.Point, Int(ui[map],"Type"), position.Area));
        }
        // Nested continents overlap their parent's zones. Follow the source zone's ancestry
        // before comparing extents, so a nearby zone cannot steal a point across the border.
        var preferred = 0;
        if (candidates.Where(c => c.Type == 2).Select(c => c.Map).Distinct().Skip(1).Any())
        {
            foreach (var zone in candidates.Where(c => c.Type == 3)
                         .OrderByDescending(c => c.Map == pin?.MapId).ThenBy(c => c.Area))
            {
                var parent = Int(ui[zone.Map],"ParentUiMapID");
                for (var depth = 0; depth < 16 && ui.TryGetValue(parent, out var row); depth++)
                {
                    if (Int(row,"Type") == 2)
                    {
                        if (candidates.Any(c => c.Map == parent)) preferred = parent;
                        break;
                    }
                    parent = Int(row,"ParentUiMapID");
                }
                if (preferred != 0) break;
            }
        }
        var best = candidates.Distinct().OrderBy(c => c.Type).ThenByDescending(c => c.Map == preferred)
            .ThenByDescending(c => c.Map == pin?.MapId)
            .ThenBy(c => c.Area).ToArray();
        if (best.Length == 0) return null;
        var first = best[0];
        if (best.Skip(1).Any(c => c.Type == first.Type && c.Area == first.Area && c.Map != first.Map)
            && first.Map != pin?.MapId && first.Map != preferred) return null;
        return new(id,first.Map,node["Name_lang"],"Flight",first.Point.X,first.Point.Y,
            "Retail TaxiNodes and UiMapAssignment",source);
    }

    // Only read literal, normalized node declarations. No Lua evaluation or inherited access.
    private sealed record PortalFrame(int Parent,string Name,Frame Inner,Frame Outer,bool Outdoor,Row[] Insets);

    private Dictionary<string,MapPoi> ReadNodes(Dictionary<string,byte[]> files,Dictionary<int,MapDefinition> world,
        Dictionary<int,Row> instances,Dictionary<int,Row> taxis,GameDataProvenance source,Dictionary<int,PortalFrame> portalFrames)
    {
        var pins=new Dictionary<string,MapPoi>();
        var projected=new HashSet<string>();
        var displayOnly=new HashSet<string>();
        var projectionSource=source with {Sources=Sources.Where(s=>s.Url==inputs["UiMapAssignment.csv"].Url ||
            s.Url==inputs["Map.csv"].Url ||
            s.Url==inputs["UiMap.csv"].Url || s.Url==inputs["UiMapXMapArt.csv"].Url).ToArray()};
        var unnamed=new Dictionary<string,MapPoi>();
        var duplicates=new HashSet<string>();
        var edge=new Regex("""^\s*\{ from = "([A-Z0-9_]+)", to = "([A-Z0-9_]+)", method = "([a-z]+)"(.*)\},""",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        var matches=Encoding.UTF8.GetString(files["Edges.lua"]).Split('\n')
            .Select(line=>edge.Match(line)).Where(match=>match.Success).ToArray();
        var portalIds=matches.Where(m=>m.Groups[3].Value=="portal")
            .SelectMany(m=>new[]{m.Groups[1].Value,m.Groups[2].Value}).ToHashSet();
        var pattern=new Regex("""^\s*\{ id = "([A-Z0-9_]+)", container = "([^"]+)", mapID = (\d+), x = ([0-9.]+), y = ([0-9.]+)(.*)$""",
            RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(100));
        foreach(var file in files.Where(p=>p.Key.StartsWith("Nodes_",StringComparison.Ordinal)))
        foreach(var line in Encoding.UTF8.GetString(file.Value).Split('\n'))
        {
            var m=pattern.Match(line);
            if(!m.Success || m.Groups[2].Value.Contains("_art"))continue;
            var id=m.Groups[1].Value;
            var mapId=int.Parse(m.Groups[3].Value);
            if (!world.TryGetValue(mapId,out var map))
            {
                if (!portalFrames.TryGetValue(mapId,out var frame) || !portalIds.Contains(id)) continue;
                var comment=line.IndexOf("-- ",StringComparison.Ordinal);
                if (comment<0) continue;
                var local=new MapPoint(double.Parse(m.Groups[4].Value,CultureInfo.InvariantCulture),
                    double.Parse(m.Groups[5].Value,CultureInfo.InvariantCulture));
                if (!local.Valid) continue;
                var inner=frame.Inner;
                var point=frame.Outer.Project(inner.North-local.Y*(inner.North-inner.South),
                    inner.West-local.X*(inner.West-inner.East));
                if (frame.Insets.Any(r=>point.X>=Number(r,"UiMin_0") && point.X<=Number(r,"UiMax_0") &&
                    point.Y>=Number(r,"UiMin_1") && point.Y<=Number(r,"UiMax_1"))) continue;
                var projectedPin=new MapPoi("retail:"+id,frame.Parent,line[(comment+3)..].Trim(),"Landmark",
                    point.X,point.Y,"Mapzeroth Modern",TravelUrl,
                    $"Projected from {frame.Name}. Access unconfirmed."+
                    (frame.Outdoor?"":" Interior reference only. Floor and walking access unknown."));
                if (!projectedPin.Valid || !pins.TryAdd(id,projectedPin)) continue;
                projected.Add(projectedPin.Id);
                if (!frame.Outdoor) displayOnly.Add(projectedPin.Id);
                var data=JsonSerializer.SerializeToNode(projectedPin,Protocol.Json)!.AsObject();
                data["sourceMap"]=mapId;
                data["sourcePosition"]=JsonSerializer.SerializeToNode(local,Protocol.Json);
                records.Add(new("pois",id,projectedPin.Name,data,
                    projectionSource,frame.Parent,Category:projectedPin.Category));
                continue;
            }
            var journal=Regex.Match(m.Groups[6].Value,@"journal = (\d+)");
            var category="Landmark";string name;
            int? journalId=null;
            if(journal.Success && instances.TryGetValue(int.Parse(journal.Groups[1].Value),out var instance))
            {
                name=instance["Name_lang"];
                category="Dungeon";
                if (m.Groups[6].Value.Contains("kind = \"instance\"") && Entrance(Int(instance,"ID")) is {} entry)
                {
                    journalId=Int(instance,"ID");
                    category=entry.Kind;
                }
            }
            else if(id.StartsWith("TAXI_") && int.TryParse(id[5..],out var taxi) && taxis.TryGetValue(taxi,out var node))
            { name=node["Name_lang"];category="Flight"; }
            else
            {
                var comment=line.IndexOf("-- ",StringComparison.Ordinal);
                if(comment<0)
                {
                    if (SourceCommit==Commit && id.StartsWith("PORTAL_",StringComparison.Ordinal))
                    {
                        var portal=new MapPoi("retail:"+id,map.Id,"Portal","Landmark",
                            double.Parse(m.Groups[4].Value,CultureInfo.InvariantCulture),
                            double.Parse(m.Groups[5].Value,CultureInfo.InvariantCulture),
                            "Mapzeroth Modern",TravelUrl,"Named by the published destination map. Access unconfirmed.");
                        if (portal.Valid && !unnamed.TryAdd(id,portal)) duplicates.Add(id);
                    }
                    continue;
                }
                name=line[(comment+3)..].Trim();
            }
            var pin=new MapPoi("retail:"+id,map.Id,name,category,double.Parse(m.Groups[4].Value,CultureInfo.InvariantCulture),
                double.Parse(m.Groups[5].Value,CultureInfo.InvariantCulture),"Mapzeroth Modern",TravelUrl,"Public endpoint. Access unconfirmed.") {JournalInstanceId=journalId};
            if(!pin.Valid || !pins.TryAdd(id,pin))continue;
            records.Add(new("pois",id,name,pin,source,map.Id,Category:category));
        }
        // An unnamed departure needs one literal portal edge and independent
        // agreement between the destination node and the edge's map metadata.
        foreach (var group in matches.GroupBy(m=>m.Groups[1].Value))
        {
            var id=group.Key;
            if (!unnamed.TryGetValue(id,out var departure) || duplicates.Contains(id) || pins.ContainsKey(id)
                || group.Count()!=1) continue;
            var fields=group.First().Groups;
            if (fields[3].Value!="portal" || !pins.TryGetValue(fields[2].Value,out var arrival)
                || !world.TryGetValue(arrival.MapId,out var destination) || !Named(destination.Name)) continue;
            var target=Regex.Match(fields[4].Value,@", portal = \{ map = ([1-9]\d{0,7}) \}");
            if (!target.Success || int.Parse(target.Groups[1].Value)!=arrival.MapId) continue;
            var pin=departure with { Name="Portal to "+destination.Name };
            if (!pin.Valid) continue;
            pins.Add(id,pin);
            records.Add(new("pois",id,pin.Name,pin,source,pin.MapId,Category:pin.Category));
        }
        foreach(var match in matches)
        {
            if(!pins.TryGetValue(match.Groups[1].Value,out var a) || !pins.TryGetValue(match.Groups[2].Value,out var b))continue;
            var method=match.Groups[3].Value;
            var reprojected=projected.Contains(a.Id) || projected.Contains(b.Id);
            if(method == "phaseswitch" || reprojected && method!="portal")continue;
            if(method == "walk")
            {
                AddCrossing(a,b,match.Groups[4].Value,source);
                continue;
            }
            if (method is not ("taxi" or "ship")) transfers.Add((a, b, method));
            var routable=!displayOnly.Contains(a.Id) && !displayOnly.Contains(b.Id);
            foreach (var direction in ReadTransfer(a,b,method,match.Groups[4].Value))
            {
                if (routable) routes.Add(direction);
                // Public charts also need the verified return, including indoor
                // references. Ship markers acquire their departure flags later.
                if (direction.A.Id!=b.Id || method=="ship") continue;
                transfers.Add((b,a,method));
                records.Add(new("transport",b.Id+"/"+a.Id+"/return",b.Name+" → "+a.Name,
                    new {method,from=b,to=a,reverseOf=a.Id+"/"+b.Id,conditions=new {direction.Side,direction.Level,direction.Quest},
                        availability="Public return direction. Verify all conditions separately. No proof of unlock."},
                    reprojected?projectionSource:source,b.MapId,Category:method));
            }
            records.Add(new("transport",a.Id+"/"+b.Id, a.Name+" → "+b.Name,
                new {method,from=a,to=b,conditions=match.Groups[4].Value.Trim(),availability="Verify all conditions separately. No proof of unlock."},
                reprojected?projectionSource:source,a.MapId,Category:method));
        }
        // Projected portal coordinates must not establish ownership for other landmarks.
        return pins.Where(p=>!projected.Contains(p.Value.Id)).ToDictionary();
    }
}
