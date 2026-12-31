using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed record TravelMarker(MapPoi Pin, MapPoint Position, string Label, bool Origin, bool Direct)
{
    internal Color Color => Origin ? Color.LimeGreen :
        Pin.Category == "Flight" && Pin.FlightUndiscovered != false ? Color.Red : Color.Ivory;
}

internal sealed record TravelMapPage(MapDefinition Map, List<TravelMarker> Markers, List<(string From, string To)> Lines)
{
    public override string ToString() => Map.Name;

    internal TravelMapPage DirectFlights() => this with
    {
        Markers = Markers.Where(m => m.Origin || m.Direct).ToList()
    };

    internal static List<TravelMapPage> Create(MapPoi origin, CharacterState? state, IReadOnlyList<MapPoi> updated)
    {
        var atlas = GameProduct.Retail(state) ? RetailAtlas.For(state) : null;
        if (atlas!=null && atlas.SourceClient!=SqliteKnowledgeStore.ClientKey(state!)) return [];
        var hierarchy = atlas?.Hierarchy ?? MapCatalog.Hierarchy(state);
        var maps = atlas==null ? MapCatalog.WorldMaps : origin.Category=="Flight" ? atlas.Maps : atlas.World;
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
        if (atlas is not null && origin.Category == "Flight")
        {
            var source = atlas.Flights.Flights.FirstOrDefault(f => f.Id == origin.Id);
            var direct = source?.Connections.Select(c => c.To).ToHashSet() ?? [];
            var observed = TravelEvidence.Merge(state!).Flights.Select(f => f.Id).ToHashSet();
            foreach (var flight in atlas.Flights.Flights)
            {
                if (flight.Id == origin.Id || !(direct.Contains(flight.Id) || observed.Contains(flight.Id)
                    || atlas.FlightMapNodes.Contains(flight.Id))) continue;
                if (atlas.FlightChart.TryGetValue(flight.Id, out var chartPin)) points.Add(chartPin);
                else if (flight.MapId is int map && flight.X is double x && flight.Y is double y)
                    points.Add(new(flight.Id, map, flight.Name, "Flight", x, y, "Retail flight reference", flight.CoordinateSourceUrl));
                if (direct.Contains(flight.Id)) lines.Add((origin.Id, flight.Id));
            }
            points = FlightDiscoveryDisplay.Project(points, state);
        }
        else if (atlas is not null)
        {
            foreach (var path in atlas.WalksFrom(origin, state))
            {
                var end = path[^1];
                points.Add(end);
                labels[end.Id] = end.Name + " · crossing (check access)" +
                    (path.Count == 1 ? "" : " via " + string.Join(" → ", path.SkipLast(1).Select(p => p.Name)));
                // A public crossing has endpoints but no verified intervening terrain.
            }
            foreach (var (to, method) in atlas.TransfersFrom(origin))
            {
                points.Add(to);
                labels[to.Id] = method == "ship" ? atlas.ShipDestinationLabel(origin,to) + " · Boat"
                    : to.Name + " · " + method;
                lines.Add((origin.Id, to.Id));
            }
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
        int PageFor(MapPoi pin)
        {
            if (atlas is null) return origin.Category == "Flight" ? Continent(pin) : common;
            if (origin.Category == "Flight" && atlas.FlightChart.TryGetValue(pin.Id, out var chartPin))
                return chartPin.MapId;
            var continent = Continent(pin);
            return hierarchy.Project(new(pin.X, pin.Y), pin.MapId, continent) is { Valid: true } ? continent : pin.MapId;
        }
        foreach (var group in points.DistinctBy(p => p.Id).GroupBy(PageFor))
        {
            if (maps.FirstOrDefault(m => m.Id == group.Key) is not { } map) continue;
            var markers = new List<TravelMarker>();
            foreach (var pin in group)
            {
                var location = origin.Category == "Flight" ? atlas?.FlightChart.GetValueOrDefault(pin.Id) : null;
                var position = location == null ? hierarchy.Project(new(pin.X, pin.Y), pin.MapId, map.Id)
                    : new MapPoint(location.X, location.Y);
                if (position is not { Valid: true }) continue;
                var label = labels.GetValueOrDefault(pin.Id, pin.Name);
                if (pin.Category == "Flight" && label != pin.Name) label += " · " + pin.Name;
                markers.Add(new(pin, position, label, pin.Id == origin.Id, lines.Contains((origin.Id, pin.Id))));
            }
            var visible = markers.Select(m => m.Pin.Id).ToHashSet();
            if (markers.Count > 0) pages.Add(new(map, markers, lines.Where(l => visible.Contains(l.From) && visible.Contains(l.To)).Distinct().ToList()));
        }
        if (atlas == null || origin.Category != "Flight") return pages;
        // Some overview maps have no common coordinate system for their separate islands.
        foreach (var map in maps.Where(m => atlas.FlightContinents.Contains(m.Id) && !pages.Any(p => p.Map.Id == m.Id)))
            pages.Add(new(map, [], []));
        foreach (var page in pages)
            page.Markers.Sort((a,b) => a.Origin != b.Origin ? b.Origin.CompareTo(a.Origin) :
                StringComparer.CurrentCultureIgnoreCase.Compare(a.Label,b.Label));
        return pages.OrderByDescending(p => p.Markers.Any(m => m.Origin)).ThenBy(p => p.Map.Name).ToList();
    }
}
