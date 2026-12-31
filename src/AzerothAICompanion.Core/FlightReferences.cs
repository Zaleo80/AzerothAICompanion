using System.Reflection;
using System.Text.Json;

namespace AzerothAICompanion.Core;

public sealed record ReferenceFlightConnection(string To,long CostCopper);
public sealed record FlightReference(string Id,string Name,string FlightMaster,string Faction,int? MapId,double? X,double? Y,
    List<ReferenceFlightConnection> Connections,string SourceUrl,string? CoordinateSourceUrl,string? ClassToken=null)
{
    public string? RestrictionSourceClient { get; init; }
    public string? RestrictionSourceUrl { get; init; }
}
public sealed record FlightReferenceCatalogue(string Flavor,string Version,string SourceBuild,long ReviewedAt,
    List<Citation> Sources,List<FlightReference> Flights);

/// <summary>Bundled public facts retain source applicability; they never establish character access.</summary>
public static class FlightReferences
{
    private static readonly Lazy<FlightReferenceCatalogue> bundle=new(()=>
    {
        using var source=GameFiles.Open("Travel.flight-points.json")
            ?? throw new InvalidOperationException("Bundled flight catalogue is missing.");
        var catalogue = JsonSerializer.Deserialize<FlightReferenceCatalogue>(source,Protocol.Json)
            ?? throw new InvalidDataException("Bundled flight catalogue is invalid.");
        // The fallback catalogue lacks some access restrictions. Join the bundled route
        // endpoints by stable identity, retaining their independent source and build.
        var routes = LocalNavigationPlanner.BundledTravel;
        var restricted = routes.Nodes.Where(node => node.Mode == "Flight" && node.ClassToken.Length > 0)
            .ToDictionary(node => node.AccessToken);
        return catalogue with { Flights = catalogue.Flights.Select(row =>
            restricted.TryGetValue(row.Id, out var node) && string.IsNullOrEmpty(row.ClassToken)
                ? row with { ClassToken = node.ClassToken,
                    Faction = row.Faction is "Any" or "Neutral" ? node.Faction : row.Faction,
                    RestrictionSourceClient = routes.ClientKey, RestrictionSourceUrl = node.SourceUrl }
                : row).ToList() };
    });
    public static FlightReferenceCatalogue BundledCatalogue=>bundle.Value;
    public static FlightReferenceCatalogue Catalogue=>!GameFiles.Forever ? new("", "", "", 0, [], []) : PublicReferenceAssets.Current(PublicResourceComponent.FlightCatalogue)?.Manifest.Flights??bundle.Value;
    public static FlightReferenceCatalogue For(CharacterState? state) =>
        GameProduct.Retail(state) ? RetailAtlas.For(state).Flights : Catalogue;

    // A taxi observation can name the station on a continent chart while a cited
    // destination names the NPC on a zone map. Match the typed node on its own
    // reviewed frame. Neither proximity alone nor a name in the advice grants access.
    internal static bool MatchesStation(CharacterState state, FlightObservation observation, MapPoi pin)
    {
        var catalogue = For(state);
        if ($"{catalogue.Flavor}/{catalogue.Version}/{catalogue.SourceBuild}" != observation.SourceClientKey
            || catalogue.Flights.Where(f => f.Id == observation.Id).Take(2).ToArray() is not [var station]
            || station.MapId != pin.MapId || station.X is not double x || station.Y is not double y
            || !station.Name.Equals(observation.Name, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(station.CoordinateSourceUrl)
            || !MapRelevance.Includes(pin with
            {
                Faction = station.Faction == "Unknown" ? observation.Faction : station.Faction,
                ClassToken = station.ClassToken
            }, state)) return false;
        if (GameProduct.Retail(state) && !RetailAtlas.For(state).ObservedFlights(state, [])
                .Any(pair => pair.Flight.Id == station.Id)) return false;
        return NavigationLocations.Distance(state, pin.MapId, new(pin.X, pin.Y), pin.MapId, new(x, y)) <= 24;
    }

    public static object? PlanningContext(CharacterState state,long now,IReadOnlySet<int>? selectedMaps=null,
        RetailAtlas? retailAtlas=null)
    {
        if (GameProduct.Retail(state))
        {
            if (!state.NavigationOptions.Enabled || !GameProduct.RetailKey(SqliteKnowledgeStore.ClientKey(state))) return null;
            var atlas = retailAtlas ?? RetailAtlas.For(state);
            var areas = selectedMaps ?? state.Plan.Steps.Select(s => s.MapId).Append(PlayerMapSnapshot.From(state).MapId)
                .OfType<int>().ToHashSet();
            var learned = TravelEvidence.Merge(state).Flights.Where(f => f.Undiscovered == false).Select(f => f.Id).ToHashSet();
            var candidates = atlas.Flights.Flights.Where(f => f.MapId is int area && areas.Contains(area))
                .OrderByDescending(f => learned.Contains(f.Id)).Take(24).ToArray();
            return new
            {
                atlas.Flights.Flavor, atlas.Flights.Version, atlas.Flights.SourceBuild, atlas.Revision,
                requiresCurrentBuildVerification = true,
                applicability = "Partial public index. Look up flights by numeric ID for links and conditions. Use travelPlanning for personal access and observed fares.",
                flights = candidates.Select(f => new { lookupId = f.Id["flight:".Length..], f.MapId })
            };
        }
        if(!state.NavigationOptions.Enabled || state.Sections.GetValueOrDefault("client")?.Data is not { } client
            || !PublicReferenceVersions.CanUse(state,$"{Catalogue.Flavor}/{Catalogue.Version}/{Catalogue.SourceBuild}")) return null;
        var ids=(state.NavigationNetwork?.Edges.SelectMany(e=>e.Requirements) ?? []).Where(id=>id.StartsWith("flight:",StringComparison.Ordinal)).ToHashSet();
        var maps=state.Plan.Steps.Where(s=>s.MapId is not null).Select(s=>s.MapId!.Value).ToHashSet();
        if(int.TryParse(state.Sections.GetValueOrDefault("zone")?.Data?["mapId"]?.ToString(),out var map)) maps.Add(map);
        var selected=Catalogue.Flights.Where(f=>selectedMaps is null ? ids.Contains(f.Id)||f.MapId is { } id && maps.Contains(id)
            : f.MapId is { } selectedMap && selectedMaps.Contains(selectedMap)).ToList();
        var selectedIds=selected.Select(f=>f.Id).ToHashSet();
        if(selectedMaps is not null) selected=selected.Select(f=>f with {Connections=f.Connections.Where(c=>selectedIds.Contains(c.To)).ToList()}).ToList();
        return new{Catalogue.Flavor,Catalogue.Version,Catalogue.SourceBuild,Catalogue.ReviewedAt,
            requiresCurrentBuildVerification=now-Catalogue.ReviewedAt>7*86400||SqliteKnowledgeStore.ClientKey(state)!=$"{Catalogue.Flavor}/{Catalogue.Version}/{Catalogue.SourceBuild}",
            applicability="Public reference facts retain their original source version. Build and patch changes do not disable them or request research on their own. Learned access and discounted game fares come from travelPlanning.",
            Catalogue.Sources,flights=selectedMaps is null ? selected.Take(24).ToList() : selected};
    }
    public static List<MapPoi> MapPoints(int mapId)
    {
        var points=Catalogue.Flights.Where(f=>f.MapId==mapId&&f.X is not null&&f.Y is not null)
            .Select(f=>new MapPoi(f.Id,mapId,f.FlightMaster.Length>0?f.FlightMaster:f.Name,"Flight",f.X!.Value,f.Y!.Value,
                "Forever reference · flight catalogue",f.CoordinateSourceUrl??f.SourceUrl,
                f.FlightMaster.Length > 0 ? $"Flight master for {f.Name}." : null,
                Faction:f.Faction,ClassToken:f.ClassToken)).ToList();
        if(PublicNavigationData.Current is {} downloaded)
        {
            var fresh=PublicReferenceAssets.Current(PublicResourceComponent.FlightCatalogue) is not null;
            var ids=fresh?Catalogue.Flights.Where(flight=>flight.MapId is not null).Select(flight=>flight.Id).ToHashSet():[];
            var transport=downloaded.Travel.Nodes.Where(node=>node.Mode=="Flight"&&node.MapId==mapId&&!ids.Contains(node.AccessToken))
                .Select(node=>(Node:node,Point:downloaded.Terrain.OnMap(node.Position,mapId)))
                .Where(item=>item.Point is not null).Select(item=>new MapPoi(item.Node.AccessToken,mapId,item.Node.Name,"Flight",
                    item.Point!.Value.Point.X,item.Point.Value.Point.Y,"Forever reference · downloaded flight catalogue",item.Node.SourceUrl,
                    Faction:item.Node.Faction,
                    ClassToken:item.Node.ClassToken.Length>0?item.Node.ClassToken:null)).ToList();
            return fresh?[..points,..transport]:transport;
        }
        return points;
    }
}
