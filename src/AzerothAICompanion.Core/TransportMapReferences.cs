using System.Text.Json;

namespace AzerothAICompanion.Core;

public sealed record TransportPoiDestination(string Label,MapPoi Location,long? CostCopper,List<string> Via);

/// <summary>Fixed public map landmarks; these do not select a journey or establish transport access.</summary>
public static class TransportMapReferences
{
    private static readonly Lazy<MapHierarchy> maps=new(()=>
    {
        using var stream=GameFiles.Open("Travel.map-hierarchy.json")!;
        return new(JsonSerializer.Deserialize<MapHierarchyReference>(stream,Protocol.Json)!.Maps);
    });
    private sealed record Catalogue(string ClientKey, long ReviewedAt, List<Citation> Sources, List<MapPoi> Points);
    private static readonly Lazy<Catalogue> bundled = new(() =>
    {
        using var stream = GameFiles.Open("Travel.map-points.json")
            ?? throw new InvalidDataException("Bundled transport map references are missing.");
        var catalogue = JsonSerializer.Deserialize<Catalogue>(stream, Protocol.Json)
            ?? throw new InvalidDataException("Bundled transport map references are invalid.");
        if (catalogue.ReviewedAt <= 0 || catalogue.Points.Any(pin => !pin.Valid || pin.Category != "Tram"
            || pin.NextStep || pin.Personal || !catalogue.Sources.Any(source => source.Url == pin.SourceUrl)))
            throw new InvalidDataException("Bundled transport map references are invalid.");
        return catalogue;
    });

    public static IReadOnlyList<MapPoi> MapPoints(CharacterState? state, int mapId,IReadOnlyList<MapPoi>? updated=null)
    {
        if(!GameFiles.Forever||state is null||!ReviewedMapReferences.SupportsFrames(state,bundled.Value.ClientKey))return [];
        bool Ancestor(int source)
        {
            var seen=new HashSet<int>();
            while(seen.Add(source))
            {
                if(source==mapId)return true;
                if(maps.Value.Find(source)?.ParentMapId is not {} parent)break;
                source=parent;
            }
            return false;
        }
        var points=CataloguePoints(state).ToDictionary(point=>point.Id);
        foreach(var point in updated??[])if(point.ReviewedPublicReference&&point.Category is "Boat" or "Zeppelin" or "Tram" or "Portal")points[point.Id]=point;
        return points.Values.Where(pin=>Ancestor(pin.MapId))
            .Select(pin=>pin.MapId==mapId?pin:maps.Value.Project(new(pin.X,pin.Y),pin.MapId,mapId) is {Valid:true} point
                ?pin with{MapId=mapId,X=point.X,Y=point.Y}:null).OfType<MapPoi>().ToList();
    }
    public static IEnumerable<MapPoi> CataloguePoints(CharacterState state)=>!GameFiles.Forever || GameProduct.Retail(state) ? [] : PublicNavigationData.Current is {} downloaded?downloaded.Travel.MapPoints??[]:ReviewedMapReferences.TransportPoints(state) is {Count:>0} reviewed
        ?reviewed:bundled.Value.Points.Concat(LocalNavigationPlanner.Travel.MapPoints??[]);

    internal static bool IsFixedMapPoint(MapPoi pin, CharacterState? state) =>
        GameProduct.Retail(state) ? RetailAtlas.For(state).IsShipArrival(pin) :
        GameFiles.Forever && state is not null&&PublicReferenceVersions.CanUse(state,LocalTerrain.Client)
        &&pin.Category is "Tram" or "Boat" or "Zeppelin" or "Portal" && (pin.ReviewedPublicReference||MapPoints(state, pin.MapId).Contains(pin));

    public static IReadOnlyList<TransportPoiDestination> Destinations(MapPoi pin,CharacterState? state,IReadOnlyList<MapPoi>? updated=null)
    {
        if (GameProduct.Retail(state))
        {
            if (pin.DisplayCategory != "Boat") return [];
            var atlas = RetailAtlas.For(state);
            return atlas.TransfersFrom(pin).Where(t => t.Method == "ship")
                .Select(t => new TransportPoiDestination(atlas.ShipDestinationLabel(pin,t.To), t.To, null, [])).ToList();
        }
        if(state is null||!IsFixedMapPoint(pin,state)||!MapRelevance.Includes(pin,state))return [];
        var data=LocalNavigationPlanner.Travel;
        var points=CataloguePoints(state).ToDictionary(point=>point.Id);
        foreach(var point in updated??[])if(point.ReviewedPublicReference)points[point.Id]=point;
        if(!points.TryGetValue(pin.Id,out var origin))return [];
        // Tram map landmarks and native thresholds retain their own sourced identities.
        var from=origin.Category=="Tram"?data.Nodes.SingleOrDefault(node=>node.Mode=="Tram"&&node.MapId==origin.MapId)?.Id:origin.Id;
        var result=new List<TransportPoiDestination>();
        foreach(var edge in data.Edges.Where(edge=>edge.From==from))
        {
            if(!points.TryGetValue(edge.DestinationPoiId.Length>0?edge.DestinationPoiId:edge.To,out var destination)
                ||!MapRelevance.Includes(destination,state))continue;
            var label=data.Nodes.Single(node=>node.Id==edge.To).Name;
            if(result.All(old=>old.Location.Id!=destination.Id))result.Add(new(label,destination,edge.CostCopper,edge.ViaNames??[]));
        }
        return result;
    }
}
