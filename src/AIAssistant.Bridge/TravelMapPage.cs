using AIAssistant.Core;

namespace AIAssistant.Bridge;

internal sealed record TravelMarker(MapPoi Pin, MapPoint Position, string Label, bool Origin, bool Direct)
{
    internal Color Color => Origin ? Color.LimeGreen :
        Pin.Category == "Flight" && Pin.FlightUndiscovered != false ? Color.Red : Color.Ivory;
}

internal sealed record TravelMapPage(MapDefinition Map, List<TravelMarker> Markers, List<(string From, string To)> Lines)
{
    public override string ToString() => Map.Name;

    internal static List<TravelMapPage> Create(MapPoi origin, CharacterState? state, IReadOnlyList<MapPoi> updated)
    {
        var hierarchy = MapCatalog.Hierarchy(state);
        var maps = GameProduct.Retail(state) ? RetailAtlas.For(state).World : MapCatalog.WorldMaps;
        IEnumerable<int> Ancestors(int id)
        {
            var seen = new HashSet<int>();
            while (seen.Add(id))
            {
                yield return id;
                if (hierarchy.Find(id)?.ParentMapId is not int parent) break;
                id = parent;
            }
        }
        int Continent(MapPoi pin) => Ancestors(pin.MapId).FirstOrDefault(id => hierarchy.Find(id)?.Kind == "Continent", pin.MapId);
        var lines = new List<(string From, string To)>();
        var labels = new Dictionary<string, string>();
        var points = new List<MapPoi> { origin };
        if (GameProduct.Retail(state))
        {
            var known = TravelEvidence.Merge(state!).Flights.Where(f => f.Undiscovered == false).Select(f=>f.Id).ToHashSet();
            foreach(var flight in FlightReferences.For(state).Flights)
                if(known.Contains(flight.Id) && flight.MapId is int map && flight.X is double x && flight.Y is double y)
                    points.Add(new(flight.Id,map,flight.Name,"Flight",x,y,"Retail flight reference",flight.CoordinateSourceUrl,FlightUndiscovered:false));
        }
        else if (origin.Category != "Flight")
        {
            var stops = TransportMapReferences.Destinations(origin, state, updated);
            foreach (var stop in stops.OrderBy(s => s.Via.Count))
            {
                points.Add(stop.Location);
                labels[stop.Location.Id] = stop.Label + (stop.Via.Count == 0 ? "" : " · Stay aboard via " + string.Join(", ", stop.Via));
                // Never draw a shortcut across an unidentified intermediate stop.
                var previous = origin.Id;
                foreach (var via in stop.Via)
                {
                    var matches = stops.Where(s => s.Label == via).ToList();
                    if (matches.Count != 1) { previous = ""; break; }
                    previous = matches[0].Location.Id;
                }
                if (previous.Length > 0) lines.Add((previous, stop.Location.Id));
            }
        }
        else
        {
            var travel = LocalNavigationPlanner.Travel;
            var flights = FlightReferences.Catalogue.Flights;
            var nodes = travel.Nodes.Where(n => n.Mode == "Flight" && n.AccessToken.Length > 0).ToDictionary(n => n.Id);
            var ids = flights.Select(f => f.Id).ToHashSet();
            foreach (var flight in flights) labels[flight.Id] = flight.Name;
            points.AddRange(maps.SelectMany(m => m.Points).Where(p => p.Category == "Flight"));
            // Some class-specific nodes only have coordinates in the transport dataset.
            var positioned = points.Select(p => p.Id).ToHashSet();
            foreach (var node in nodes.Values.Where(n => ids.Contains(n.AccessToken) && !positioned.Contains(n.AccessToken)))
                if (LocalTerrain.Current.OnMap(node.Position, node.MapId) is { } location)
                    points.Add(new(node.AccessToken, location.Map, node.Name, "Flight", location.Point.X, location.Point.Y,
                        "Transport reference", node.SourceUrl, Faction: node.Faction, ClassToken: node.ClassToken));
            if (flights.FirstOrDefault(f => f.Id == origin.Id) is { } source &&
                (PublicNavigationData.Current is null || PublicReferenceAssets.Current(PublicResourceComponent.FlightCatalogue) is not null))
                lines.AddRange(source.Connections.Select(c => (origin.Id, c.To)));
            else
                foreach (var edge in travel.Edges.Where(e => e.Mode == "Flight"))
                    if (nodes.TryGetValue(edge.From, out var from) && from.AccessToken == origin.Id && nodes.TryGetValue(edge.To, out var to))
                        lines.Add((origin.Id, to.AccessToken));
            points = FlightDiscoveryDisplay.Project(points.Where(p => MapRelevance.Includes(p, state)), state);
        }

        var pages = new List<TravelMapPage>();
        var common = Ancestors(origin.MapId).FirstOrDefault(id => points.All(p => Ancestors(p.MapId).Contains(id)), origin.MapId);
        foreach (var group in points.DistinctBy(p => p.Id).GroupBy(p => GameProduct.Retail(state) ? p.MapId : origin.Category == "Flight" ? Continent(p) : common))
        {
            if (maps.FirstOrDefault(m => m.Id == group.Key) is not { } map) continue;
            var markers = new List<TravelMarker>();
            foreach (var pin in group)
            {
                if (hierarchy.Project(new(pin.X, pin.Y), pin.MapId, map.Id) is not { Valid: true } position) continue;
                var label = labels.GetValueOrDefault(pin.Id, pin.Name);
                if (pin.Category == "Flight" && label != pin.Name) label += " · " + pin.Name;
                markers.Add(new(pin, position, label, pin.Id == origin.Id, lines.Contains((origin.Id, pin.Id))));
            }
            var visible = markers.Select(m => m.Pin.Id).ToHashSet();
            if (markers.Count > 0) pages.Add(new(map, markers, lines.Where(l => visible.Contains(l.From) && visible.Contains(l.To)).Distinct().ToList()));
        }
        return pages;
    }
}
