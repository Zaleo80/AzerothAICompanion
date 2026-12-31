using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

/// <summary>Read-only request projection. The full local cache and captured itinerary stay intact.</summary>
internal sealed record NavigationRequestContext(List<MapPoi> Destinations, HashSet<int> QuestIds,
    HashSet<int> MapIds, HashSet<int> MetadataMapIds, NavigationNetwork? Graph, bool WorldJourney)
{
    private sealed record Arc(int From, int To, string Mode, double Seconds, long Cost);
    private static readonly Lazy<MapHierarchyReference> geography = new(() =>
    {
        using var stream = GameFiles.Open("Travel.map-hierarchy.json")
            ?? throw new InvalidDataException("Bundled map geography is missing.");
        return JsonSerializer.Deserialize<MapHierarchyReference>(stream, Protocol.Json)
            ?? throw new InvalidDataException("Bundled map geography is invalid.");
    });

    internal RetailAtlas? Atlas { get; private init; }

    // A name in itinerary prose is only a lookup lead. Never promote it to a
    // destination, trigger research from it, or use it for automatic map scope.
    internal static string[] MapLeads(CharacterState state, IReadOnlyList<AdvisorMap>? maps)
    {
        if (maps is null) return [];
        var actions = ProgressionItineraries.For(state).Actions.Where(a => a.RequiresDestination)
            .Take(MainAdvice.DisplayLimit(state)).ToArray();
        return maps.Where(m => m.Name.Length is > 1 and <= 100)
            .GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1 && actions.Any(a => ContainsName(a.Text, group.Key)))
            .Take(16).Select(group => $"{group.Key} [{group.Single().Id}]").ToArray();

        static bool ContainsName(string text, string name)
        {
            for (int index = 0; index < text.Length; index++)
            {
                index = text.IndexOf(name, index, StringComparison.OrdinalIgnoreCase);
                if (index < 0) break;
                if ((index == 0 || !char.IsLetterOrDigit(text[index - 1])) &&
                    (index + name.Length == text.Length || !char.IsLetterOrDigit(text[index + name.Length]))) return true;
            }
            return false;
        }
    }

    internal static NavigationRequestContext For(CharacterState state, long now, IReadOnlyList<MapLink>? mapLinks = null,
        RetailAtlas? retailAtlas = null)
    {
        var atlas = GameProduct.RetailKey(SqliteKnowledgeStore.ClientKey(state)) ? retailAtlas ?? RetailAtlas.For(state) : null;
        mapLinks ??= atlas?.WorldLinks ?? (GameFiles.Forever && PublicReferenceVersions.CanUse(state,geography.Value.ClientKey) ? geography.Value.Maps : []);
        var hierarchy = new MapHierarchy(mapLinks);
        int? Ancestor(int id, string kind)
        {
            var seen = new HashSet<int>();
            for (var depth = 0; depth < 16 && seen.Add(id); depth++)
            {
                if (hierarchy.Find(id) is not { } link) break;
                if (link.Kind == kind) return id;
                if (link.ParentMapId is not { } parent) break;
                id = parent;
            }
            return null;
        }
        var actions = ProgressionItineraries.For(state).Actions.Take(MainAdvice.DisplayLimit(state)).Where(action=>action.RequiresDestination).ToList();
        var pins = ResearchMapPins.ForPlan(state, now).Where(pin => pin.Valid && pin.NextStep
            && (pin.Geometry=="Point" || pin is {Geometry:"Area",QuestId:>0,QuestPhase:"Objective"})).ToList();
        var destinations = actions.SelectMany(action => MainAdvice.DestinationPins(state, action.Number, action.Text, pins))
            .DistinctBy(pin => pin.Id).ToList();
        bool Mentioned(int id, string title) => actions.Any(action => !string.IsNullOrWhiteSpace(title)
            && MainAdvice.MatchesDestination(action.Text, new("quest:" + id, 1, title, "Quest", 0, 0, "Captured advice", QuestId: id))
            || Regex.IsMatch(action.Text, @"(?:quest=|quest/)" + id + @"(?!\d)"));
        var questIds = destinations.Where(pin => pin.QuestId > 0).Select(pin => pin.QuestId!.Value).ToHashSet();
        questIds.UnionWith(actions.SelectMany(action=>action.Requirements).Select(requirement=>requirement.QuestId));
        foreach (var step in state.Plan.Steps.Where(step => Mentioned(step.QuestId, step.Title))) questIds.Add(step.QuestId);
        foreach (var row in (state.Sections.GetValueOrDefault("quests")?.Data?["active"] as JsonArray ?? []).OfType<JsonObject>())
            if (int.TryParse(row["id"]?.ToString(), out var id) && Mentioned(id, row["title"]?.ToString() ?? "")) questIds.Add(id);

        var graph = NavigationReferences.PlanningContext(state, now);
        var current = ProgressionItineraries.MatchesNetwork(state,graph)
            && (string.IsNullOrEmpty(graph!.GoalFingerprint) || graph.GoalFingerprint == NavigationNetworks.Goals(state));
        var stops = graph?.Stops.Where(stop => current && actions.Any(action => action.Number == stop.AdviceStep)).ToList() ?? [];
        foreach (var stop in stops.Where(stop => stop.QuestId > 0)) questIds.Add(stop.QuestId);
        var seeds = new HashSet<int>();
        if (PlayerMapSnapshot.From(state).MapId is { } origin) seeds.Add(origin);
        foreach (var pin in destinations) seeds.Add(pin.MapId);
        foreach (var step in state.Plan.Steps.Where(step => questIds.Contains(step.QuestId) && step.MapId is not null)) seeds.Add(step.MapId!.Value);
        var indexed = graph?.Nodes.ToDictionary(node => node.Id) ?? [];
        foreach (var stop in stops) seeds.Add(indexed[stop.NodeId].MapId);
        var continents = seeds.Select(id => Ancestor(id, "Continent")).OfType<int>().ToHashSet();
        var world = continents.Count > 1;

        // A known usable bind on the journey's island is a possible departure alternative,
        // not an extra itinerary stop or a reason to include an unrelated continent.
        var stone = TravelNavigation.HearthstoneContext(state, now);
        if (stone is { Owned: true, BindMapId: { } bind, CooldownStatus: "observed" or "retained" }
            && (world || Ancestor(bind, "Continent") is { } land && continents.Contains(land))) seeds.Add(bind);

        var arcs = new List<Arc>();
        foreach (var edge in graph?.Edges ?? [])
        {
            var from = indexed[edge.From].MapId; var to = indexed[edge.To].MapId;
            if (from == to) continue;
            arcs.Add(new(from, to, edge.Mode, edge.Seconds, edge.CostCopper));
            if (edge.Bidirectional) arcs.Add(new(to, from, edge.Mode, edge.Seconds, edge.CostCopper));
        }
        // These links select reference context only; they never become walkable graph edges.
        foreach (var city in mapLinks.Where(link => link.Kind == "City" && link.ParentMapId is not null))
        {
            arcs.Add(new(city.MapId, city.ParentMapId!.Value, "Area", 1, 0));
            arcs.Add(new(city.ParentMapId.Value, city.MapId, "Area", 1, 0));
        }
        var maps = new HashSet<int>(seeds);
        if (world) maps.UnionWith(graph?.Nodes.Select(node => node.MapId) ?? []);
        else
        {
            bool Local(int map) => continents.Count == 0 || Ancestor(map, "Continent") is not { } continent || continents.Contains(continent);
            var ordered = seeds.ToArray();
            foreach (var from in ordered)
                foreach (var to in ordered.Where(to => to != from))
                {
                    var local = arcs.Where(arc => Local(arc.From) && Local(arc.To)).ToList();
                    var route = Corridor(local, from, to);
                    // A sourced transfer outside the island is included only when the cached
                    // connections cannot join the required maps within the island itself.
                    maps.UnionWith(route.Count > 0 ? route : Corridor(arcs, from, to));
                    maps.UnionWith(Corridor(local.Where(arc => arc.Cost == 0), from, to));
                    maps.UnionWith(Corridor(local.Where(arc => arc.Mode is "Transition" or "Tram" or "Area"), from, to));
                }
            var corridor = maps.ToHashSet();
            maps.UnionWith(arcs.Where(arc => corridor.Contains(arc.From) && Local(arc.To)
                && arc.Mode is "Transition" or "Area").Select(arc => arc.To));
        }
        var regions = maps.Select(id => Ancestor(id, "Region")).OfType<int>().ToHashSet();
        maps.UnionWith(regions);
        maps.UnionWith(mapLinks.Where(link => link.Kind == "City" && Ancestor(link.MapId, "Region") is { } area && regions.Contains(area))
            .Select(link => link.MapId));
        var metadata = new HashSet<int>(maps);
        var lands = maps.Select(id => Ancestor(id, "Continent")).OfType<int>().ToHashSet();
        metadata.UnionWith(mapLinks.Where(link => world || Ancestor(link.MapId, "Continent") is { } land && lands.Contains(land)).Select(link => link.MapId));
        if (graph is not null)
        {
            var nodes = graph.Nodes.Where(node => maps.Contains(node.MapId)).ToList();
            var ids = nodes.Select(node => node.Id).ToHashSet();
            var edges = graph.Edges.Where(edge => ids.Contains(edge.From) && ids.Contains(edge.To)).ToList();
            var urls = nodes.Select(node => node.SourceUrl).Concat(edges.Select(edge => edge.SourceUrl)).ToHashSet();
            graph = nodes.Count == 0 ? null : graph with { Nodes = nodes, Edges = edges,
                Stops = stops.Where(stop => ids.Contains(stop.NodeId)).ToList(), Opportunities = [],
                NonTravelAdviceSteps = current ? graph.NonTravelAdviceSteps : [],
                Sources = graph.Sources.Where(source => urls.Contains(source.Url)).ToList() };
        }
        return new(destinations, questIds, maps, metadata, graph, world) { Atlas = atlas };
    }

    private static List<int> Corridor(IEnumerable<Arc> connections, int start, int end)
    {
        var links = connections.GroupBy(arc => arc.From).ToDictionary(group => group.Key, group => group.ToList());
        var distance = new Dictionary<int, double> { [start] = 0 };
        var previous = new Dictionary<int, int>();
        var queue = new PriorityQueue<int, double>(); queue.Enqueue(start, 0);
        while (queue.TryDequeue(out var node, out var cost))
        {
            if (cost != distance[node]) continue;
            if (node == end)
            {
                var path = new List<int> { node };
                while (previous.TryGetValue(node, out node)) path.Add(node);
                return path;
            }
            foreach (var arc in links.GetValueOrDefault(node) ?? [])
            {
                var next = cost + arc.Seconds;
                if (distance.TryGetValue(arc.To, out var old) && old <= next) continue;
                distance[arc.To] = next; previous[arc.To] = node; queue.Enqueue(arc.To, next);
            }
        }
        return [];
    }

    internal IReadOnlyList<AdvisorMap>? FilterMaps(IReadOnlyList<AdvisorMap>? maps) =>
        maps?.Where(map => MetadataMapIds.Contains(map.Id)).ToList();

    internal TravelPlanningContext Travel(CharacterState state)
    {
        var planning = TravelNavigation.PlanningContext(state);
        var tokens = (Graph?.Nodes.Select(node => node.AccessToken) ?? []).Concat(Graph?.Edges.SelectMany(edge => edge.Requirements) ?? []).ToHashSet();
        var reference = (Atlas?.Flights ?? FlightReferences.For(state)).Flights.Where(flight => flight.MapId is { } id && MapIds.Contains(id)).Select(flight => flight.Id).ToHashSet();
        var flights = planning.Flights.Where(flight => flight.Undiscovered is not null
            && (MapIds.Contains(flight.MapId) || tokens.Contains(flight.Id) || reference.Contains(flight.Id))).ToList();
        var ids = flights.Select(flight => flight.Id).Concat(tokens).Concat(reference).ToHashSet();
        return planning with { Flights = flights, Fares = planning.Fares?.Where(fare => ids.Contains(fare.From) && ids.Contains(fare.To)).ToList() };
    }
}
