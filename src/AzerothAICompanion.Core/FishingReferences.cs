using System.Globalization;
using System.Text.Json;

namespace AzerothAICompanion.Core;

public sealed record FishingCatch(int ItemId,string Name,int Count);
public sealed record FishingSpot(string Zone,int? MapId,string Name,int Total,string WaterKind,List<FishingCatch> Catches);
public sealed record FishingReferenceCatalogue(string PublishedDate,int Total,List<FishingSpot> Spots);

/// <summary>Public catch samples, never sightings, skill requirements, guaranteed rates or private research.</summary>
public static class FishingReferences
{
    public const string SourceUrl="https://thesaltybobber.com/data/catch-tables.json";
    public const string GuideUrl="https://thesaltybobber.com/forever/where-to-fish/";
    public static FishingReferenceCatalogue? Current=>PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)?.Manifest.Fishing;
    internal static FishingReferenceCatalogue? For(CharacterState? state)
    {
        if (!GameProduct.Retail(state)) return Current;
        var atlas=RetailAtlas.For(state);
        return atlas.SourceClient==SqliteKnowledgeStore.ClientKey(state!) ? atlas.Fishing : null;
    }
    public static FishingReferenceCatalogue Parse(byte[] bytes,IReadOnlyList<MapDefinition>? maps=null)
    {
        if(bytes.Length>2*1024*1024)throw new InvalidDataException("Oversized fishing catalogue.");
        using var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=16});
        var root=document.RootElement;var spots=new List<FishingSpot>();var zones=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var maxZones=Math.Clamp(maps?.Count ?? 0,200,500);
        var zoneRows=root.GetProperty("zones");if(zoneRows.GetArrayLength()==0 || zoneRows.GetArrayLength()>maxZones)throw new InvalidDataException("Invalid fishing zone count.");
        foreach(var zone in zoneRows.EnumerateArray())
        {
            var name=zone.GetProperty("zone").GetString()??"";
            if(!zones.Add(name))throw new InvalidDataException("Duplicate fishing zone.");
            var matches=(maps??[]).Where(map=>map.Name.Equals(name,StringComparison.OrdinalIgnoreCase)).ToList();
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var zoneTotal=0;
            var rows=zone.GetProperty("spots");if(rows.GetArrayLength() is 0 or >500)throw new InvalidDataException("Invalid fishing spot count.");
            foreach(var spot in rows.EnumerateArray())
            {
                var location=spot.GetProperty("spot").GetString()??"";
                if(!names.Add(location))throw new InvalidDataException("Duplicate fishing spot.");
                var fish=spot.GetProperty("fish");if(fish.GetArrayLength() is 0 or >500)throw new InvalidDataException("Invalid fishing catch count.");
                var catches=fish.EnumerateArray().Select(row=>new FishingCatch(row.GetProperty("id").GetInt32(),
                    row.GetProperty("name").GetString()??"",row.GetProperty("count").GetInt32())).ToList();
                var total=spot.GetProperty("total").GetInt32();zoneTotal=checked(zoneTotal+total);
                spots.Add(new(name,matches.Count==1?matches[0].Id:null,location,total,
                    location.Equals("Open water",StringComparison.OrdinalIgnoreCase)?"OpenWater":"Unspecified",catches));
            }
            if(zoneTotal!=zone.GetProperty("total").GetInt32())throw new InvalidDataException("Inconsistent fishing zone totals.");
        }
        var result=new FishingReferenceCatalogue(root.GetProperty("updated").GetString()??"",root.GetProperty("total").GetInt32(),spots);
        Validate(result);return result;
    }
    internal static void Validate(FishingReferenceCatalogue value)
    {
        static bool Text(string? text)=>text is {Length:>0 and <=300}&&!text.Any(char.IsControl);
        if(!DateOnly.TryParseExact(value.PublishedDate,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var date)
            ||date>DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))||value.Total is <=0 or >100_000_000||value.Spots is not {Count:>0 and <=2000}
            ||value.Spots.Sum(spot=>(long)spot.Total)!=value.Total
            ||value.Spots.Select(spot=>(spot.Zone,spot.Name)).Distinct().Count()!=value.Spots.Count)
            throw new InvalidDataException("Invalid fishing catalogue metadata.");
        foreach(var spot in value.Spots)
            if(!Text(spot.Zone)||!Text(spot.Name)||spot.MapId is <=0||spot.Total<=0||spot.WaterKind is not ("OpenWater" or "Unspecified")
                ||spot.Catches is not {Count:>0 and <=500}||spot.Catches.Select(item=>item.ItemId).Distinct().Count()!=spot.Catches.Count
                ||spot.Catches.Any(item=>item is null||item.ItemId<=0||!Text(item.Name)||item.Count<=0)
                ||spot.Catches.Sum(item=>(long)item.Count)!=spot.Total)
                throw new InvalidDataException("Invalid fishing catch samples.");
    }
    internal static IEnumerable<GameDataRecord> Records(FishingReferenceCatalogue fish,GameDataProvenance provenance)
    {
        foreach (var spot in fish.Spots)
            yield return new("fishing",spot.Zone+"/"+spot.Name,spot.Zone+" · "+spot.Name,
                new { fish.PublishedDate, spot.Zone, spot.Name, spot.MapId, spot.Total, spot.WaterKind, spot.Catches,
                    limitations = "Partial community catch samples, not probabilities. No coordinates, visible pools, skill thresholds or pool-type evidence. Missing records do not establish absence." },
                provenance,spot.MapId,Category:spot.WaterKind);
    }

    public static object? PlanningContext(CharacterState state)
    {
        if (For(state) is not {} catalogue) return null;
        var retail=GameProduct.Retail(state);
        var retrieved=retail ? RetailAtlas.For(state).Sources.Single(s=>s.Url==RetailAtlas.FishingUrl).RetrievedAt
            : PublicReferenceAssets.Current(PublicResourceComponent.FishingCatalogue)?.Manifest.RetrievedAt;
        var maps=ResearchMapPins.PlanIdentity(state).Select(pin=>pin.MapId).Append(PlayerMapSnapshot.From(state).MapId??0).ToHashSet();
        var spots=catalogue.Spots.Where(spot=>spot.MapId is {} map&&maps.Contains(map)).Take(12)
            .Select(spot=>spot with{Catches=spot.Catches.OrderByDescending(item=>item.Count).Take(20).ToList()}).ToList();
        return new { source=retail?RetailAtlas.FishingUrl:SourceUrl,publishedDate=catalogue.PublishedDate,referenceRetrievedAt=retrieved,
            publisherClient=retail?"Retail":"Forever",publisherBuild=(string?)null,requiresCurrentBuildVerification=true,
            meaning="Partial community catch samples; shares describe the sample, not catch probabilities. No coordinates, visible pools, skill thresholds or pool-type evidence. Missing records do not establish absence. Verify current applicability through authorized research before treating as current gameplay facts.",spots };
    }
}
