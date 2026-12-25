using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

// Optional local copy. Only the reviewed archive is accepted. No Lua evaluation or extraction.
internal static partial class RetailMaterials
{
    internal const string Source = "https://www.curseforge.com/wow/addons/matfinder/files/10215943";
    internal const string Digest = "24B814068C4FF6ADC7F7B2A681DEC708C8B6FC8F96162468BEB8E3F258D4370B";
    internal sealed record Entry(int ItemId, string Item, int? MapId, string Zone, string Kind,
        string Location, int? ObjectId, string? Requirement, double? ReportedPercent)
    {
        // An unknown publisher ID is evidence only and cannot open a map.
        public int? ReportedMapId { get; init; }
        public int? VendorId { get; init; }
        public string? ReportedCost { get; init; }
        internal bool HasSite => ObjectId>0 || VendorId>0;
        internal int? Line { get; init; }
        internal int? Minimum { get; init; }
        internal MapPoint? ReportedPoint { get; init; }
    }
    private sealed record SkillLimit(int Skill,int Spell,string Name,int Minimum,int Trivial);
    private sealed record Limits(string Build,List<PublicPoiSource> Sources,[property:System.Text.Json.Serialization.JsonPropertyName("limits")] List<SkillLimit> LimitsBySpell);
    private static readonly Lazy<Limits?> thresholds = new(() =>
    {
        using var stream=GameFiles.Open("Retail.skill-limits.json");
        return stream==null ? null : System.Text.Json.JsonSerializer.Deserialize<Limits>(stream,Protocol.Json);
    });
    private static readonly TimeSpan Limit = TimeSpan.FromMilliseconds(100);
    private static readonly Regex Item = new("""^\[(\d+)\]=\{n="((?:[^"\\]|\\"){1,160})",""", RegexOptions.CultureInvariant, Limit);
    private static readonly Regex Node = new(
        """\{"([^"]{1,160})",(\d+),\{([\d,]+)\},(?<x>[\d.]+|nil),(?<y>[\d.]+|nil),"((Mining|Herbalism) (?<min>[1-9]\d*) \((?<line>[^";]{1,120}) skill line\))(?:;[^"]*)?"\}""",
        RegexOptions.CultureInvariant, Limit);
    private static readonly Regex Fish = new("""\{"([^"]{1,160})",(\d+|nil),(\d+(?:\.\d+)?)\}""", RegexOptions.CultureInvariant, Limit);
    private static readonly Regex Pool = new("""\{"([^"]{1,160})",(\d+),(\d+|nil),([\d.]+),([\d.]+),(?:nil|[\d.]+),"([^"]*)"\}""",
        RegexOptions.CultureInvariant, Limit);

    private static readonly Regex ZoneLabel = new("""^\[(\d+)\]=\{"([^"\\]{1,160})",\d+\},""",RegexOptions.CultureInvariant,Limit);
    private static readonly Regex Vendor = new(
        """\{"((?:[^"\\]|\\"){1,160})",([1-9]\d*),(\d+|nil),(\d+(?:\.\d+)?|nil),(\d+(?:\.\d+)?|nil),(?:nil|"([0-9gsc ]{1,40})")(?:,"([^"\\]{1,180})")?\}""",
        RegexOptions.CultureInvariant,Limit);

    private static string FileName(string root) => Path.Combine(root, "RetailReferences", "MatFinder-1.1.zip");
    private static byte[] Verified(string path,int length=856827,string digest=Digest)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length != length || info.Attributes.HasFlag(FileAttributes.ReparsePoint)
            || info.Directory!.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Expected an original reference archive.");
        using var input = info.OpenRead();
        var bytes = new byte[length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1 || Convert.ToHexString(SHA256.HashData(bytes)) != digest)
            throw new InvalidDataException("Unrecognized reference archive.");
        return bytes;
    }

    internal static void Import(string root, string source) => Store(FileName(root),Verified(source),Digest);

    private static void Store(string path,byte[] bytes,string digest)
    {
        if (Directory.CreateDirectory(Path.GetDirectoryName(path)!).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Linked reference folder.");
        if (File.Exists(path)) { Verified(path,bytes.Length,digest); return; }
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    internal static List<Entry> Load(string root, RetailAtlas atlas)
    {
        if (string.IsNullOrWhiteSpace(root)) return [];
        try { return Parse(Verified(FileName(root)), atlas); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
            or RegexMatchTimeoutException or FormatException or OverflowException) { return []; }
    }

    private static List<Entry> Parse(byte[] bytes, RetailAtlas atlas)
    {
        using var zip = new ZipArchive(new MemoryStream(bytes));
        var maps = atlas.World.ToDictionary(m => m.Id);
        var lines = atlas.SkillLines.Values.ToLookup(s=>(s.Parent,s.Name));
        var result = new HashSet<Entry>();
        var labels=new Dictionary<int,string>();
        bool inZones=false;
        foreach (var fishing in new[] { false, true })
        {
            var file = zip.GetEntry("MatFinder/Data/" + (fishing ? "Fishing/FishingData.lua" : "Materials/MaterialData.lua"));
            if (file is null || file.Length is <= 0 or > 2000000) throw new InvalidDataException();
            using var reader = new StreamReader(file.Open(), Encoding.UTF8);
            while (reader.ReadLine() is { } line)
            {
                if (!fishing && line=="D.zones = {") { inZones=true; continue; }
                if (inZones)
                {
                    if (line.Trim()=="}") { inZones=false; continue; }
                    var zone=ZoneLabel.Match(line);
                    if (zone.Success && !labels.TryAdd(int.Parse(zone.Groups[1].Value),zone.Groups[2].Value))
                        throw new InvalidDataException("Duplicate material zone.");
                    continue;
                }
                var item = Item.Match(line);
                if (!item.Success) continue;
                int id = int.Parse(item.Groups[1].Value, CultureInfo.InvariantCulture);
                var name = item.Groups[2].Value.Replace("\\\"","\"");
                if (fishing)
                {
                    foreach (Match spot in Fish.Matches(line))
                    {
                        var g = spot.Groups;
                        // A named report without a usable map remains text only.
                        var map=int.TryParse(g[2].Value,out var key) ? maps.GetValueOrDefault(key) : null;
                        if (double.Parse(g[3].Value, CultureInfo.InvariantCulture) is >= 0 and <= 100 and var percent)
                            result.Add(new(id, name, map?.Id, map?.Name ?? g[1].Value, "Fishing", g[1].Value, null, null, percent)
                                {ReportedMapId=map==null && key>0 ? key : null});
                    }
                    foreach (Match pool in Pool.Matches(line))
                    {
                        var g = pool.Groups;
                        if (int.TryParse(g[3].Value,out var key) && maps.TryGetValue(key,out var map))
                        {
                            var point=g[6].Value==map.Name && !map.Name.Contains(',') &&
                                double.TryParse(g[4].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var x) &&
                                double.TryParse(g[5].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var y) &&
                                x is >0 and <100 && y is >0 and <100 ? new MapPoint(x/100,y/100) : null;
                            result.Add(new(id, name, map.Id, map.Name, "Fishing", g[1].Value, int.Parse(g[2].Value), null, null)
                                {ReportedPoint=point});
                        }
                        else result.Add(new(id,name,null,g[6].Value,"Fishing",g[1].Value,int.Parse(g[2].Value),null,null)
                            {ReportedMapId=key>0 ? key : null});
                    }
                    continue;
                }
                // Only parse literal vendor tuples in the reviewed materials table.
                // A vendor NPC ID and a gathering object ID are separate namespaces.
                var start=line.IndexOf("vendors={{",StringComparison.Ordinal);
                if (atlas.SourceClient==RetailAtlas.Client && start>=0 && line.IndexOf("}}",start,StringComparison.Ordinal) is >=0 and var end)
                foreach (Match sale in Vendor.Matches(line[start..(end+1)]))
                {
                    var g=sale.Groups;
                    int.TryParse(g[3].Value,out var key);
                    var label=labels.GetValueOrDefault(key);
                    var map=atlas.WorldZones.Contains(key) && maps[key].Name==label ? maps[key] : null;
                    var position=map!=null && atlas.UnconditionalZones.Contains(key)
                        && double.TryParse(g[4].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var vx)
                        && double.TryParse(g[5].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var vy)
                        && vx is >0 and <100 && vy is >0 and <100 ? new MapPoint(vx/100,vy/100) : null;
                    result.Add(new(id,name,map?.Id,label ?? "Unknown zone","Vendor",g[1].Value.Replace("\\\"","\""),
                        null,g[7].Success?g[7].Value:null,null) {
                        VendorId=int.Parse(g[2].Value),ReportedCost=g[6].Success?g[6].Value:null,
                        ReportedMapId=map==null && key>0 ? key:null,ReportedPoint=position });
                }
                // A coordinate shared by multiple zones cannot identify an individual node.
                foreach (Match node in Node.Matches(line))
                {
                    var g = node.Groups;
                    var zones=g[3].Value.Split(',');
                    var skill=lines[(g[5].Value=="Mining"?186:182,g["line"].Value)].Take(2).ToArray();
                    var point=zones.Length==1 && double.TryParse(g["x"].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var x)
                        && double.TryParse(g["y"].Value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var y)
                        && x is >0 and <100 && y is >0 and <100 ? new MapPoint(x/100,y/100) : null;
                    foreach (var zone in zones)
                        if (maps.TryGetValue(int.Parse(zone), out var map))
                            result.Add(new(id, name, map.Id, map.Name, g[5].Value, g[1].Value, int.Parse(g[2].Value), g[4].Value, null)
                                { Line=skill.Length==1?skill[0].Id:null, Minimum=int.Parse(g["min"].Value), ReportedPoint=point });
                }
            }
        }
        return result.ToList();
    }

    internal static IEnumerable<Entry> Eligible(IEnumerable<Entry> entries, CharacterState state)
    {
        if (!GameProduct.Retail(state)) yield break;
        var pinned=SqliteKnowledgeStore.ClientKey(state)==RetailAtlas.Client;
        var skills=ObservedSkills.Read(state).ToDictionary(s=>s.Id);
        foreach (var e in entries)
            if (e.Kind=="Fishing" || e.Kind=="Vendor" && pinned || e.Kind is "Mining" or "Herbalism" && e.Line is {} line
                && skills.TryGetValue(line,out var skill) && skill.Rank>=e.Minimum
                && (skill.Parent==null || skill.Parent==(e.Kind=="Mining"?186:182)))
                yield return e;
    }

    internal static IEnumerable<MapPoi> Candidates(IEnumerable<Entry> entries,RetailAtlas atlas)
    {
        if (atlas.SourceClient!=RetailAtlas.Client) yield break;
        foreach (var group in entries.Where(e=>e.Kind=="Vendor" && e.VendorId>0).GroupBy(e=>e.VendorId))
        {
            var vendor=group.First();
            if (vendor.MapId is not {} map || !atlas.UnconditionalZones.Contains(map) || vendor.ReportedPoint is not {} site
                || group.Any(e=>e.Location!=vendor.Location || e.MapId!=map || e.ReportedPoint!=site)) continue;
            var pin=new MapPoi("matfinder:vendor:"+group.Key,map,vendor.Location,"Vendor",site.X,site.Y,
                "MatFinder / Wowhead · Retail",Source,"Reported vendor. Verify access, stock, price and requirements.");
            if (pin.Valid) yield return pin;
        }
        if (!GameFiles.RetailArtwork || thresholds.Value is not {} data || data.Build!=atlas.Build) yield break;
        var limits=data.LimitsBySpell.ToLookup(r=>(r.Skill,r.Name));
        foreach (var group in entries.Where(e=>e.ObjectId>0).GroupBy(e=>e.ObjectId))
        {
            var matches=group.DistinctBy(e=>(e.Kind,e.MapId,e.Line,e.Location,e.Minimum,e.ReportedPoint)).Take(2).ToArray();
            if (matches is not [var e] || e.ReportedPoint is not {} point
                || e.MapId is not {} mapId || !atlas.WorldZones.Contains(mapId) || !atlas.FlightArt.ContainsKey(mapId)) continue;
            if (e.Kind=="Fishing")
            {
                var fishing=new MapPoi("matfinder:node:"+e.ObjectId,mapId,e.Location,"Landmark",point.X,point.Y,
                    "MatFinder / Wowhead · Retail",Source,
                    "Reported fishing object. Availability, phase and catch counts unknown.",RequiredSkillId:356);
                if (fishing.Valid) yield return fishing;
                continue;
            }
            if (e.Kind is not ("Mining" or "Herbalism") || e.Line is not {} line) continue;
            var spells=limits[(line,e.Location)].Take(2).ToArray();
            if (spells is not [var spell] || spell.Minimum!=e.Minimum || spell.Trivial<=spell.Minimum) continue;
            var pin = new MapPoi("matfinder:node:"+e.ObjectId,mapId,e.Location,e.Kind,point.X,point.Y,
                "MatFinder / Wowhead · Retail",Source,
                $"Reported location only. Spawn and phase unknown. {atlas.SkillLines[line].Name} · DB2 spell {spell.Spell} · {data.Build}.",
                RequiredSkillId:line,GatheringRequiredSkill:spell.Minimum,GatheringNoSkillUpAt:spell.Trivial);
            if (pin.Valid) yield return pin;
        }
    }

    private static bool MatchesSite(Entry e,MapPoi pin) =>
        pin.MapId==e.MapId && pin.Name==e.Location &&
        (e.Kind=="Vendor" ? e.VendorId>0 && pin.Category=="Vendor" && pin.SourceUrl==Source &&
            pin.Id=="matfinder:vendor:"+e.VendorId && e.ReportedPoint==new MapPoint(pin.X,pin.Y) :
        e.ObjectId>0 &&
        (pin.SourceUrl==DataUrl || pin.SourceUrl==Source && pin.Id=="matfinder:node:"+e.ObjectId) &&
        (e.Kind=="Fishing" ? pin.Category=="Landmark" && pin.RequiredSkillId==356 :
            pin.Category==e.Kind && pin.RequiredSkillId==e.Line && pin.GatheringRequiredSkill==e.Minimum));

    private static object? Associations(MapPoi pin,IEnumerable<Entry> entries)
    {
        var matches=entries.Where(e=>MatchesSite(e,pin));
        if (pin.Category=="Vendor")
        {
            var sales=matches.Select(e=>new {e.ItemId,e.Item,e.VendorId,e.ReportedCost,e.Requirement}).Distinct().ToArray();
            return sales.Length==0 ? null : new {source=Source,sha256=Digest,items=sales};
        }
        var items=matches.Select(e=>new {e.ItemId,e.Item,e.ObjectId}).Distinct().ToArray();
        return items.Length==0 ? null : new {source=Source,sha256=Digest,items};
    }

    internal static IEnumerable<Place> Zones(IEnumerable<Entry> entries, CharacterState state,
        IEnumerable<Place>? locations=null,AreaReports? reports=null)
    {
        if (!GameProduct.Retail(state) || RetailAtlas.For(state).SourceClient!=SqliteKnowledgeStore.ClientKey(state))
            yield break;
        var eligible=Eligible(entries,state).Where(e=>e.MapId.HasValue).ToArray();
        var seen=new HashSet<(string Name,string Kind,int Map)>();
        // Use the already filtered search results. A zone association alone has no geometry.
        var sites=(locations ?? []).Where(p=>p.Center!=null).SelectMany(p=>p.Sources)
            .Where(pin=>pin.SourceUrl is DataUrl or Source)
            .ToLookup(pin=>(pin.MapId,pin.Name));
        // A grouped place may contain other objects with the same name.
        // Recompute the extent and sources from just the matching observations.
        foreach (var group in eligible.Where(e=>e.HasSite)
            .GroupBy(e=>(e.Item,e.Location,e.Kind,Map:e.MapId!.Value,e.Zone)))
        {
            var (item,location,kind,mapId,zone)=group.Key;
            var matching=sites[(mapId,location)].Where(pin=>group.Any(e=>MatchesSite(e,pin))).DistinctBy(pin=>pin.Id).ToArray();
            if (matching.Length==0) continue;
            seen.Add((location,kind,mapId));
            seen.Add((item,kind,mapId));
            if (item==location) continue;
            yield return Place.FromSites(item,$"{kind} · {zone} · {location} (reported sites)",matching)
                with { AreaSource=Source };
        }
        if (reports!=null && GameFiles.RetailArtwork && SqliteKnowledgeStore.ClientKey(state)==RetailAtlas.Client)
        foreach (var group in eligible.SelectMany(e=>reports.For(e).SelectMany(a=>
            new[]{(Name:e.Item,e.Kind,MapId:e.MapId!.Value,e.Zone,a.Region),(Name:e.Location,e.Kind,MapId:e.MapId!.Value,e.Zone,a.Region)}))
            .GroupBy(a=>(a.Name,a.Kind,a.MapId,a.Zone)))
        {
            var (name,kind,map,zone)=group.Key;
            if (!seen.Add((name,kind,map))) continue;
            var parts=group.Select(g=>g.Region).Distinct().SelectMany(r=>r.Parts).Distinct().ToArray();
            var left=parts.Min(p=>p.Left);
            var top=parts.Min(p=>p.Top);
            var width=parts.Max(p=>p.Left+p.Width)-left;
            var height=parts.Max(p=>p.Top+p.Height)-top;
            yield return new(name,map,$"{kind} · {zone} (reported areas only)",new(left+width/2,top+height/2),width,height)
                {TerrainParts=parts,AreaSource=Source+"\n"+DataUrl+"\n"+NamesUrl+"\nMainline terrain · "+RetailAtlas.Client};
        }
        foreach (var e in eligible)
        {
            var mapId=e.MapId!.Value;
            var detail=$"{e.Kind} · {e.Zone} (zone only) · MatFinder";
            if (seen.Add((e.Item,e.Kind,mapId))) yield return new(e.Item,mapId,detail);
            if (e.HasSite && !string.IsNullOrWhiteSpace(e.Location) && seen.Add((e.Location,e.Kind,mapId)))
                yield return new(e.Location,mapId,detail);
        }
    }

    internal static IEnumerable<GameDataRecord> Records(string root, CharacterState state, RetailAtlas atlas)
    {
        if (!GameProduct.Retail(state) || atlas.SourceClient!=SqliteKnowledgeStore.ClientKey(state)) yield break;
        var source = new GameDataProvenance("MatFinder Retail 12.1.7, Dec 2026, Wowhead zone associations. Exact build and sample sizes unknown. Check expansion skill and availability.",
            SourceRevision: Source + "#" + Digest) { Edition = "Retail" };
        var entries=Load(root,atlas);
        var eligible=Eligible(entries,state).ToArray();
        var reports=eligible.Any(e=>e.Kind is "Mining" or "Herbalism") ? new AreaReports(entries) : null;
        foreach (var record in GatheringRecords(root,state,atlas,eligible,reports)) yield return record;
        foreach (var pin in Candidates(entries,atlas).Where(p=>MapRelevance.Includes(p,state)))
        {
            var data=System.Text.Json.JsonSerializer.SerializeToNode(pin,Protocol.Json)!.AsObject();
            if (Associations(pin,eligible) is {} associations)
                data["reportedAssociations"]=System.Text.Json.JsonSerializer.SerializeToNode(associations,Protocol.Json);
            if (pin.Category=="Vendor")
            {
                yield return new("pois",pin.Id,pin.Name,data,new("Reported Retail vendor. Verify stock, price, requirements, phase and build.",
                    SourceRevision:Source+"#"+Digest) { Edition="Retail" },pin.MapId,Category:pin.Category);
                continue;
            }
            var fishing=pin.RequiredSkillId==356;
            yield return new("pois",pin.Id,pin.Name,data,new(fishing
                ? "Reported MatFinder fishing object. No measured catches. Build, availability and phase unknown."
                : "Reported MatFinder position with Retail DB2 skill thresholds. Spawn and phase unknown.",
                SourceRevision:Digest,Sources:fishing?null:thresholds.Value!.Sources) { Edition="Retail" },pin.MapId,Category:pin.Category);
        }
        foreach (var e in eligible)
        {
            if (e.Kind=="Vendor")
            {
                yield return new("pois",$"matfinder:sale:{e.VendorId}:{e.ItemId}",e.Item+" · "+e.Location,e,
                    source with {Evidence="Reported Retail material vendor. Stock, access and currency costs unverified. No current price quote."},
                    e.MapId,Category:"Vendor");
                continue;
            }
            object data=e;
            var names=reports?.For(e).Select(a=>a.Name).Distinct().Order(StringComparer.Ordinal).ToArray();
            if (names is {Length:>0})
            {
                var node=System.Text.Json.JsonSerializer.SerializeToNode(e,Protocol.Json)!.AsObject();
                node["reportedAreas"]=System.Text.Json.JsonSerializer.SerializeToNode(new {
                    names=names.Take(20), total=names.Length, positionsSource=DataUrl, positionsHash=DataHash,
                    namesSource=NamesUrl, namesHash=NamesHash, terrainClient=RetailAtlas.Client,
                    terrainHash=GameFiles.Files.Single(item=>item.Name=="Retail.terrain.zip").Hash,
                    areaTable=atlas.Sources.Single(s=>s.Url.Contains("/AreaTable/",StringComparison.OrdinalIgnoreCase)),
                    scope="Repeated public reports, publisher build unknown. No precise spawn, availability or skill gain evidence."
                },Protocol.Json);
                data=node;
            }
            // Some unmapped locations have multiple undated percentages for
            // the same fish. Preserve each report without implying recency.
            var id=$"matfinder:{e.ItemId}:{e.MapId}:{e.ObjectId}:{e.Location}";
            if (e.MapId==null)
                id+=FormattableString.Invariant($":{e.ReportedMapId}:{e.ReportedPercent:R}:{e.Zone}");
            yield return new(e.Kind == "Fishing" ? "fishing" : "pois",
                id, e.Item + " · " + e.Location, data, source, e.MapId, Category:e.Kind);
        }
    }
}
