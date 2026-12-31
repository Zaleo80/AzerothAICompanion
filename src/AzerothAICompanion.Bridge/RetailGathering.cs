using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

// Only the two reviewed original archives can supply data. No extraction or Lua evaluation.
internal static partial class RetailMaterials
{
    internal const string DataUrl="https://www.curseforge.com/wow/addons/gathermate2_data/files/9601113";
    internal const string NamesUrl="https://www.curseforge.com/wow/addons/gathermate2/files/9600843";
    private const string DataHash="AEE5F17ABA95DEFD73B8F0ED45853D7034D6869AD67E3ACA6527BD21C505C2AD";
    private const string NamesHash="E7874E8699D3BF3A12CAB968AD3ECEC41EB5F99F8833F1305F0516112603F7C5";
    private static string ArchivePath(string root,string digest)=>Path.Combine(root,"RetailReferences",digest+".zip");

    // Keep an actual reported position per occupied cell, never a calculated centroid.
    internal static IEnumerable<MapPoi> Representatives(IEnumerable<MapPoi> pins) =>
        pins.DistinctBy(p=>(p.MapId,p.Category,p.RequiredSkillId,p.Name,(int)(p.X*10),(int)(p.Y*8)));

    internal static IEnumerable<GameDataRecord> GatheringRecords(string root,CharacterState state,RetailAtlas atlas,
        IEnumerable<Entry>? eligible=null,AreaReports? reports=null)
    {
        if (!GameProduct.Retail(state) || SqliteKnowledgeStore.ClientKey(state)!=RetailAtlas.Client) yield break;
        var materials=(eligible ?? []).Where(e=>e.MapId.HasValue).ToLookup(e=>(e.MapId!.Value,e.Location));
        foreach (var group in Gathering(root,atlas,reports).GroupBy(p=>(p.MapId,p.Name,p.Category,p.RequiredSkillId)))
        {
            var pin=group.First();
            if (!MapRelevance.Includes(pin,state)) continue;
            var spots=Representatives(group).Take(20).Select(p=>new {p.X,p.Y}).ToArray();
            yield return new("pois",pin.Id,pin.Name,
                new { pin.SourceUrl, namesSource=NamesUrl, namesHash=NamesHash, pin.Notes, pin.RequiredSkillId,
                    reportedAssociations=Associations(pin,materials[(pin.MapId,pin.Name)]),
                    pin.GatheringRequiredSkill,pin.FirstTrivialRank,pin.GatheringNoSkillUpAt,reportedLocations=group.Count(),spots },
                new("Retail public position sample. Unknown publisher build, phase and current availability. No catch counts.",
                    SourceRevision:DataHash,Sources:thresholds.Value!.Sources) { Edition="Retail" },pin.MapId,Category:pin.Category);
        }
    }

    internal static void ImportGathering(string root,string[] files)
    {
        if (files.Length!=2) throw new InvalidDataException();
        if (new FileInfo(files[0]).Length!=1096306) files=[files[1],files[0]];
        var data=Verified(files[0],1096306,DataHash);
        var names=Verified(files[1],1446029,NamesHash);
        Store(ArchivePath(root,DataHash),data,DataHash);
        Store(ArchivePath(root,NamesHash),names,NamesHash);
    }

    // Keep reports without a trivial rank out of the pin catalogue. Only retain
    // named regions with repeated evidence and a single matching skill requirement.
    internal sealed class AreaReports(IEnumerable<Entry> entries)
    {
        private readonly Dictionary<(int,string,string),Entry> rules=entries
            .Where(e=>e.Kind is "Mining" or "Herbalism" && e.ObjectId>0 && e.MapId.HasValue)
            .GroupBy(e=>(e.MapId!.Value,e.Kind,e.Location))
            .Where(g=>g.Select(e=>(e.Line,e.Minimum)).Distinct().Count()==1 && g.First() is {Line:>0,Minimum:>0})
            .ToDictionary(g=>g.Key,g=>g.First());
        private readonly Dictionary<(int,string,string),List<(string Name,RetailRoads.AreaRegion Region)>> areas=[];

        internal void Collect(RetailAtlas atlas,Dictionary<(int,string,string),HashSet<MapPoint>> samples)
        {
            if (samples.Count==0) return;
            var regions=atlas.SearchAreas.Where(v=>v.TerrainArea>0).Select(v=>(v.MapId,v.Name,Region:atlas.TerrainRegion(v)))
                .Where(v=>v.Region!=null).ToLookup(v=>v.MapId);
            foreach (var (key,points) in samples)
            {
                if (!rules.ContainsKey(key) || points.Count<3) continue;
                foreach (var (_,name,region) in regions[key.Item1])
                {
                    if (points.Where(p=>region!.View.Contains(p) && region.Parts.Any(b=>b.Contains(p))).Take(3).Count()<3) continue;
                    if (!areas.TryGetValue(key,out var list)) areas[key]=list=[];
                    list.Add((name,region!));
                }
            }
        }

        internal IEnumerable<(string Name,RetailRoads.AreaRegion Region)> For(Entry entry)
        {
            if (entry.MapId is not {} map) return [];
            var key=(map,entry.Kind,entry.Location);
            return rules.TryGetValue(key,out var rule) && entry.Line==rule.Line && entry.Minimum==rule.Minimum
                && entry.ObjectId>0 && areas.TryGetValue(key,out var list) ? list : [];
        }
    }

    internal static List<MapPoi> Gathering(string root,RetailAtlas atlas,AreaReports? reports=null)
    {
        if (string.IsNullOrWhiteSpace(root) || atlas.SourceClient!=RetailAtlas.Client || !GameFiles.RetailArtwork
            || !File.Exists(ArchivePath(root,DataHash)) || thresholds.Value is not {} data || data.Build!=atlas.Build) return [];
        try
        {
            using var positions=new ZipArchive(new MemoryStream(Verified(ArchivePath(root,DataHash),1096306,DataHash)));
            using var names=new ZipArchive(new MemoryStream(Verified(ArchivePath(root,NamesHash),1446029,NamesHash)));
            var constants=ReadTable(names,"GatherMate2/Constants.lua",65536);
            var result=new List<MapPoi>();
            var samples=new Dictionary<(int,string,string),HashSet<MapPoint>>();
            foreach (var (key,file,category) in new[]{("Mining","Mining","Mining"),("Herb Gathering","Herbalism","Herbalism"),
                ("Fishing","Fish","Landmark")})
            {
                var areaNames=new Dictionary<int,string>();
                var kinds=Kinds(constants,key,category,data,atlas,areaNames);
                var values=ReadTable(positions,"GatherMate2_Data/retail/"+file+"Data.lua",2500000);
                int map=0;
                foreach (var raw in values.Split('\n'))
                {
                    var row=raw.AsSpan().Trim();
                    if (row.SequenceEqual("},")) { map=0; continue; }
                    var end=row.IndexOf("] = ");
                    if (end<=1 || row[0]!='[') continue;
                    if (row[^1]=='{')
                    {
                        map=int.Parse(row[1..end]);
                        if (!atlas.WorldZones.Contains(map) || !atlas.FlightArt.ContainsKey(map)) map=0;
                        continue;
                    }
                    if (map==0 || row[^1]!=',' || !int.TryParse(row[(end+4)..^1],out var kind)
                        || !long.TryParse(row[1..end],out var packed)) continue;
                    var x=packed/1000000;
                    var y=packed%1000000/100;
                    if (x is <=0 or >=10000 || y is <=0 or >=10000) continue;
                    if (!kinds.TryGetValue(kind,out var type))
                    {
                        if (reports!=null && areaNames.TryGetValue(kind,out var name))
                        {
                            var group=(map,category,name);
                            if (!samples.TryGetValue(group,out var points)) samples[group]=points=[];
                            points.Add(new(x/10000d,y/10000d));
                        }
                        continue;
                    }
                    result.Add(type with { Id=$"gather:{map}:{kind}:{packed}",MapId=map,X=x/10000d,Y=y/10000d });
                }
            }
            reports?.Collect(atlas,samples);
            return result;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
            or FormatException or OverflowException or RegexMatchTimeoutException) { return []; }
    }

    private static string ReadTable(ZipArchive zip,string name,int max)
    {
        if (zip.GetEntry(name) is not {} entry || entry.Length<1 || entry.Length>max) throw new InvalidDataException();
        using var stream=entry.Open();
        var bytes=new byte[entry.Length];
        stream.ReadExactly(bytes);
        return Encoding.UTF8.GetString(bytes);
    }

    private static Dictionary<int,MapPoi> Kinds(string text,string key,string category,Limits data,RetailAtlas atlas,
        Dictionary<int,string> areaNames)
    {
        var start=text.IndexOf("[\""+key+"\"] = {",StringComparison.Ordinal);
        if (start<0) throw new InvalidDataException();
        var end=text.IndexOf("\n\t},",start,StringComparison.Ordinal);
        if (end<start) throw new InvalidDataException();
        var block=text[start..end].Split("-- forever",StringSplitOptions.None)[0];
        var names=new Dictionary<int,List<string>>();
        const string literal="""(?m)^[ \t]*\["([^"\r\n]+)"\]\s*=\s*(?:(\d+)|\{\s*id\s*=\s*(\d+),\s*variants\s*=\s*\{([^}]+)\})""";
        var ambiguous=new HashSet<int>();
        foreach (Match match in Regex.Matches(block,literal,RegexOptions.CultureInvariant,Limit))
        {
            var g=match.Groups;
            var id=int.Parse(g[2].Success?g[2].Value:g[3].Value);
            var variants=Regex.Matches(g[4].Value,"\"([^\"]+)\"",RegexOptions.CultureInvariant,Limit)
                .Select(m=>m.Groups[1].Value).Prepend(g[1].Value).ToList();
            if (!names.TryAdd(id,variants)) ambiguous.Add(id);
        }
        var limits=data.LimitsBySpell.ToLookup(r=>r.Name);
        var result=new Dictionary<int,MapPoi>();
        foreach (var (id,variants) in names)
        {
            if (ambiguous.Contains(id)) continue;
            var name=variants[0];
            var pin=new MapPoi("gather",1,name,category,0,0,"GatherMate2 Data · Retail",DataUrl,
                "Reported location. Availability and phase unknown.",RequiredSkillId:356);
            if (category=="Landmark") { result[id]=pin; continue; }
            if (variants.Count==1 && !limits.Contains(name)) areaNames[id]=name;
            if (variants.Any(v=>!limits.Contains(v))) continue;
            var matches=variants.SelectMany(v=>limits[v]).ToArray();
            var first=matches[0];
            if (matches.Any(m=>m.Skill!=first.Skill || m.Minimum!=first.Minimum)
                || !atlas.SkillLines.TryGetValue(first.Skill,out var line)
                || line.Parent!=(category=="Mining"?186:182)) continue;
            var low=matches.Min(m=>m.Trivial);
            var high=matches.Max(m=>m.Trivial);
            result[id]=pin with { RequiredSkillId=line.Id, GatheringRequiredSkill=first.Minimum,
                GatheringNoSkillUpAt=high, FirstTrivialRank=low,
                Notes=pin.Notes+" "+line.Name+" · "+atlas.Build+(low==high?"":$". Variant skill limits {low}–{high}.") };
        }
        return result;
    }
}
