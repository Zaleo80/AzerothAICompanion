using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>Build-matched display frames and supported observations, without capture or inference.</summary>
internal static class NavigationLocations
{
    private static readonly Lazy<MapHierarchyReference> maps=new(()=>
    {
        using var stream=GameFiles.Open("Travel.map-hierarchy.json")!;
        return JsonSerializer.Deserialize<MapHierarchyReference>(stream,Protocol.Json)!;
    });
    internal static IReadOnlyList<MapLink> ReferenceMaps(CharacterState state)
    {
        if (GameProduct.Retail(state))
        {
            var atlas = RetailAtlas.For(state);
            return atlas.SourceClient == SqliteKnowledgeStore.ClientKey(state) ? atlas.LocationReferenceLinks : [];
        }
        return GameFiles.Forever && PublicReferenceVersions.CanUse(state, maps.Value.ClientKey)
            && PublicReferenceVersions.MapNotice(state, maps.Value.ClientKey) == "" ? maps.Value.Maps : [];
    }

    internal static string? MapName(CharacterState state,NavigationNode node)
    {
        if (MapId(state,node) is not { } id) return null;
        return GameProduct.Retail(state) ? RetailAtlas.For(state).World.FirstOrDefault(m => m.Id == id)?.Name
            : maps.Value.Maps.FirstOrDefault(map=>map.MapId==id)?.Name;
    }
    internal static int? MapId(CharacterState state,NavigationNode node)
    {
        var id=node.OriginMapId??node.MapId;
        if (GameProduct.Retail(state))
            return GameProduct.RetailKey(SqliteKnowledgeStore.ClientKey(state)) &&
                RetailAtlas.For(state).World.Any(m => m.Id == id) ? id : null;
        if(!GameFiles.Forever || !PublicReferenceVersions.CanUse(state,maps.Value.ClientKey))return null;
        if((node.OriginMapId is null||maps.Value.Maps.FirstOrDefault(map=>map.MapId==id)?.Kind is "Continent" or "World")
            &&LocalTerrain.Available(state)&&LocalTerrain.Current.World(node.MapId,node.Position) is {} world)
            id=LocalTerrain.Current.AreaMap(world)??id;
        return id;
    }
    internal static double? Distance(CharacterState state,int aMap,MapPoint a,int bMap,MapPoint b)
    {
        if(RouteSources.Available(state))
        {
            var terrain=RouteSources.Terrain(state);
            var x=terrain.World(aMap,a);var y=terrain.World(bMap,b);
            if(x is not null&&y is not null)return x.Map!=y.Map?double.PositiveInfinity:Math.Sqrt(Math.Pow(x.X-y.X,2)+Math.Pow(x.Y-y.Y,2));
        }
        if(aMap!=bMap)return double.PositiveInfinity;
        var data=state.MapObservation?.Data;
        if(data?["mapId"]?.ToString()!=aMap.ToString()||data?["worldSize"] is not JsonObject size)return null;
        if(!double.TryParse(size["width"]?.ToString(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var width)
            ||!double.TryParse(size["height"]?.ToString(),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var height)
            ||!double.IsFinite(width)||!double.IsFinite(height)||width is <=0 or >1000000||height is <=0 or >1000000)return null;
        return Math.Sqrt(Math.Pow((a.X-b.X)*width,2)+Math.Pow((a.Y-b.Y)*height,2));
    }
    internal static bool? Carried(CharacterState state,long now,bool taxiOnly=false)
    {
        var candidates=new List<(long At,bool Value)>();
        foreach(var (section,nested) in new[]{(state.Telemetry,false),(state.Sections.GetValueOrDefault("travel"),true)})
        {
            if(section is not {Status:"available" or "partial",Data:{ } data}||now-section.ObservedAt is <0 or >120)continue;
            var flags=nested?data["transport"]:data;
            bool? Flag(string name)=>flags?[name] is JsonValue value&&value.TryGetValue<bool>(out var flag)?flag:null;
            var taxi=Flag("onTaxi");var vehicle=Flag("inVehicle");
            if(taxiOnly){if(taxi is not null)candidates.Add((section.ObservedAt,taxi.Value));continue;}
            if(taxi is not null||vehicle is not null)candidates.Add((section.ObservedAt,taxi==true||vehicle==true));
        }
        return candidates.Count==0?null:candidates.OrderByDescending(row=>row.At).First().Value;
    }
}
