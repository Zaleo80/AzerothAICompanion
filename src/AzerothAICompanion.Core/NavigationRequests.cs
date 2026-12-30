using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record NavigationConnectionGap(int AdviceStep, List<string> FromNodeIds, string ToNodeId, string Reason);
public sealed record NavigationCoverageReport(int? ObservedStartMapId, bool MatchesCurrentAdvice,
    List<NavigationConnectionGap> DisconnectedStops, List<string> IsolatedNodeIds, string Policy,
    bool DepartureRoadMissing = false);

public static class NavigationRequests
{
    public static bool HasChatDestination(string? question)
    {
        var parts = question?.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
        return parts is { Length: 2 } && parts[0].ToLowerInvariant() is "/nav" or "/navigation"
            && !string.IsNullOrWhiteSpace(parts[1]);
    }
    public const string Question = "Research navigation facts for the configured current next steps. "
        + "Reuse supplied sourced destinations and transports. Research only missing destinations or transport facts; "
        + "never research or return walking paths or road geometry. Windows solves paths and directions locally. "
        + "Preserve exact advice order, quest phases, character access, cooldowns and shared budget. "
        + "Never request coordinates or treat planned travel as observed completion. "
        + "Use actual web search for missing current evidence and cite consulted pages. Return the required structured JSON.";
    public static bool IsNavigationOnly(string? question, CharacterState? state = null) =>
        question?.StartsWith("Research navigation", StringComparison.Ordinal) == true && (state is null || !string.IsNullOrWhiteSpace(RequestedSteps.Text(state)));
    public static Recommendation Normalize(Recommendation answer, string? question, CharacterState state) => !state.NavigationOptions.Enabled
        ? answer with{NavigationNetwork=null,Advice=answer.Advice is null ? null : answer.Advice with{Navigation=""}}
        : !IsNavigationOnly(question,state) ? answer
        : answer with { Advice = new(Navigation: answer.Advice?.Navigation ?? ""), MapPins = null, PlannedQuestIds = null, OpportunisticQuestIds = null, AbandonQuestIds = null };

    internal const string RepairSuffix = " This is the single bounded repair pass for the same captured itinerary. "
        + "The preceding result did not establish a continuous sourced connection for all ordered main stops. "
        + "Inspect cachedNavigationCoverage and the attached public reference maps; prioritize the first disconnected action. "
        + "Research and add missing approach roads or transitions, retaining applicable exact cached facts and citations. "
        + "Preserve the exact priorities, quest phases and budget. Return all ordered stops and only the missing/changed nodes and edges; Windows retains the cached graph. "
        + "Never invent geometry or access to make validation pass; leave genuinely unsupported connections absent.";

    internal static string Input(CharacterState context, long now, IReadOnlyList<NavigationMapImage>? referenceMaps = null, bool repair = false,
        NavigationRequestContext? scope = null)
    {
        using var routeScope = RouteSources.Pin(context);
        scope ??= NavigationRequestContext.For(context, now);
        var playerContext = PlayerMemory.Project(context, now);
        var reserve = NavigationReferences.PlanningContext(context, now);
        var profile = GoalPreferences.PlanningProfile(playerContext, now);
        var active = GameplayProgression.Planning(context);
        return JsonSerializer.Serialize(new
        {
        context.CharacterId, contextVersion = context.Version,
        sections = Sections(context, scope.QuestIds),
        activeMount = RidingAccess.Current(context,now) is {} mount ? new
        {
            mount.MapId, mount.GroundSpeed, mount.SwimSpeed, canFlyHere=mount.AirSpeed>0,
            equipmentItemId=int.TryParse(context.Sections["travel"].Data?["riding"]?["equipmentItemId"]?.ToString(),
                out var item) && item>0 ? item : (int?)null,
            scope="Departure only. Speeds do not establish access to a different area."
        } : null,
        inventorySpace = CompactAdviceContext.InventorySummary(context, scope.QuestIds),
        nextSteps = RequestedSteps.Text(context),
        acceptedPlanLinks = PlanLinks.Context(context, now),
        spendingReserve = new { Copper = reserve?.ReservedCopper, reserve?.ResearchedAt, reserve?.ExpiresAt },
        PlayerNotes = playerContext.PlayerNotes, characterPreferences = CompactAdviceContext.Preferences(playerContext.Preferences with
            { GoalPreferences = profile with
                { Goals = [.. active.Goals, .. profile.Goals.Where(g => g.Rejected)], Focus = active.Focus is null ? null : profile.Focus } }, includeGoals:true), effectivePlayerMemory = PlayerMemory.Context(context, now),
        playerObjectives = new { context.Objectives.Revision, items = context.Objectives.Items
            .Where(item => item.Status is (ObjectiveStatus.Accepted or ObjectiveStatus.Active or ObjectiveStatus.Blocked)
                && PlayerObjectives.InScope(item,context,now) && GameplayProgression.Applicable(context,item))
            .Select(item => new { item.Id, item.Status, item.Definition.Title, item.Definition.Constraints, item.BlockingReason }) },
        persistentPlan = context.Plan with { Steps = context.Plan.Steps.Where(step => scope.QuestIds.Contains(step.QuestId)).ToList() },
        opportunisticQuestIds = context.OpportunisticQuestIds.Where(scope.QuestIds.Contains).ToList(),
        suggestedAbandonQuestIds = context.SuggestedAbandonQuestIds.Where(scope.QuestIds.Contains).ToList(),
        destinations = scope.Destinations,
        travelPlanning = scope.Travel(context),
        transferEvidence = "Distinguish a building entrance from an interior service. If a Hearthstone shortcut is relevant, "
            + "verify the observed bind and landing separately. Never guess an inn from a city name. "
            + "When reusing a supplied destination as a manual stop, copy its exact id, name, mapId, x, y and sourceUrl, "
            + "keep accessToken empty and preserve its quest phase. Keep objective areas approximate and separate "
            + "from service endpoints. Cite every new endpoint and transfer. "
            + "Check travel abilities for this character, edition, build, region and direction. Only include a personal portal "
            + "with its known spell and matching ready token to a sourced fixed destination. Do not model a group summon, "
            + "temporary gateway or someone else's portal as solo travel. Riding, flight, swimming and water walking are "
            + "distinct. Equipment alone is not proof of an effect. Do not change the advice to simplify routing.",
        cachedNavigation = PublicGraph(RouteSources.Available(context) && scope.Graph is { } nativeGraph ? nativeGraph with {Edges=nativeGraph.Edges.Where(edge=>edge.Mode is not ("Walk" or "Mount")).ToList()} : scope.Graph),
        cachedNavigationCoverage = RouteSources.Available(context) || scope.Graph is null ? null : Coverage(context, now, reference: scope.Graph),
        researchScope = RouteSources.Available(context) ? LocalNavigationPlanner.ResearchScope(context,now) : null,
        nativeRouting = RouteSources.Available(context), nextStepChecklist = CompactAdviceContext.Checklist(context,now),
        navigationArea = new { scope.WorldJourney, MapIds = scope.MapIds.Order().ToList() },
        navigationReferenceMaps = NavigationMapImages.Describe(referenceMaps?.Where(map => scope.MapIds.Contains(map.MapId)).ToList()),
        navigationRepair = repair,
        flightReferences = FlightReferences.PlanningContext(context, now, scope.MapIds, scope.Atlas)
        }, Protocol.Json);
    }

    internal static Dictionary<string, ObservedSection> Sections(CharacterState state, IReadOnlySet<int> questIds)
    {
        var result = state.Sections.Where(pair => pair.Key is "client" or "character" or "zone" or "party")
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        JsonObject Fields(JsonObject row, params string[] fields) => new(fields.Where(row.ContainsKey)
            .Select(field => KeyValuePair.Create(field, row[field]?.DeepClone())));
        void Rows(string section, string list, params string[] fields)
        {
            if (state.Sections.GetValueOrDefault(section) is not { } observation) return;
            // Preserve status and original observation time, including unavailable/stale evidence.
            result[section] = observation with { Data = observation.Data is null ? null : new JsonObject
                { [list] = new JsonArray((observation.Data[list] as JsonArray ?? []).OfType<JsonObject>()
                    .Where(row => section != "quests" || int.TryParse(row["id"]?.ToString(), out var id) && questIds.Contains(id))
                    .Select(row => (JsonNode?)Fields(row, fields)).ToArray()) } };
        }
        Rows("quests", "active", "id", "title", "failed", "complete", "readyToTurnIn", "level", "difficultyLevel", "requiresGroup", "suggestedGroup", "tag");
        Rows("spells", "known", "spellId", "name");
        Rows("inventory", "items", "itemId", "name", "count");
        if (state.Sections.GetValueOrDefault("travel") is { } travel)
            result["travel"] = travel with { Data = travel.Data is null ? null : Fields(travel.Data, "hearthstone", "transport", "readyAccess") };
        return result;
    }

    private static JsonNode? PublicGraph(NavigationNetwork? network)
    {
        var graph = JsonSerializer.SerializeToNode(network, Protocol.Json);
        // Computed convenience properties duplicate the same coordinates and classification.
        // Keep every selected road bend, access requirement, source and original timestamp.
        if (graph?["nodes"] is JsonArray nodes)
            foreach (var node in nodes.OfType<JsonObject>()) { node.Remove("position"); node.Remove("valid"); }
        if (graph?["edges"] is JsonArray edges)
            foreach (var edge in edges.OfType<JsonObject>()) edge.Remove("hasGroundGeometry");
        return graph;
    }

    internal static NavigationCoverageReport? Coverage(CharacterState state, long now, bool permitManualApproaches = false, NavigationNetwork? reference = null)
    {
        var graph = reference ?? NavigationReferences.PlanningContext(state, now);
        if (graph is null) return null;
        var routingIds = new Dictionary<string, string>();
        foreach (var stop in graph.Stops.DistinctBy(stop => stop.NodeId))
        {
            if (graph.Nodes.Count >= 511 || graph.Edges.Count >= 2046 || graph.Edges.Any(edge =>
                (edge.From == stop.NodeId || edge.To == stop.NodeId) && (edge.HasGroundGeometry
                    || !permitManualApproaches && edge.Mode is not ("Walk" or "Mount")))) continue;
            var destination = graph.Nodes.Single(node => node.Id == stop.NodeId);
            if (NavigationPlanner.ProjectStart(graph, destination.MapId, destination.Position,
                    "local:coverage:" + routingIds.Count, permitManualApproaches && stop.Completion == "Manual" ? .06 : .012, false) is { } approach)
            { graph = approach.Graph; routingIds[stop.NodeId] = approach.Origin; }
        }
        var links = graph.Nodes.ToDictionary(node => node.Id, _ => new List<string>());
        foreach (var edge in graph.Edges.Where(edge => edge.Mode is not ("Walk" or "Mount") || edge.HasGroundGeometry))
        {
            links[edge.From].Add(edge.To);
            if (edge.Bidirectional) links[edge.To].Add(edge.From);
        }
        var incident = links.Values.SelectMany(ids => ids).Concat(links.Where(pair => pair.Value.Count > 0).Select(pair => pair.Key)).ToHashSet();
        var map = PlayerMapSnapshot.From(state).MapId;
        // A transport endpoint alone is not a departure walking network. Coverage must
        // start where the local solver can attach a position, without sending that position.
        var ground = graph.Edges.Where(edge => edge.HasGroundGeometry).SelectMany(edge => new[] { edge.From, edge.To }).ToHashSet();
        var origins = graph.Nodes.Where(node => node.MapId == map && ground.Contains(node.Id)).Select(node => node.Id).ToList();
        var departureRoadMissing = map is not null && origins.Count == 0;
        var matches = graph.AdviceFingerprint == NavigationNetworks.Fingerprint(RequestedSteps.Text(state));
        var gaps = new List<NavigationConnectionGap>();
        foreach (var stop in graph.Stops.Where(_ => matches).OrderBy(stop => stop.AdviceStep))
        {
            var reached = origins.ToHashSet(); var pending = new Queue<string>(origins);
            while (pending.TryDequeue(out var node))
                foreach (var next in links[node]) if (reached.Add(next)) pending.Enqueue(next);
            var target = routingIds.GetValueOrDefault(stop.NodeId, stop.NodeId);
            if (!reached.Contains(target)) gaps.Add(new(stop.AdviceStep, origins, stop.NodeId,
                gaps.Count == 0 && departureRoadMissing
                    ? "The departure map has no sourced walking geometry. Add departure approach roads, then connect this stop; a transport endpoint alone is insufficient."
                    : "No continuous sourced connection; research the missing road or transition."));
            origins = [target];
        }
        return new(map, matches, gaps, graph.Nodes.Where(node => !incident.Contains(node.Id) && !routingIds.ContainsKey(node.Id)).Select(node => node.Id).ToList(),
            "Topology starts on sourced departure roads and includes supported nearby public-road approaches, without inventing their final off-road connector. No private position is used. Transport access, fares and cooldowns require character evidence. Gaps alone create no new navigation ticket.", departureRoadMissing);
    }

    internal static bool NeedsRepair(CharacterState captured, Recommendation answer, long now)
    {
        if (answer.NavigationNetwork is not { } incoming || !NavigationNetworks.Valid(incoming)) return true;
        var graph = NavigationNetworkUpdates.Apply(NavigationReferences.PlanningContext(captured, now), incoming, now);
        if (graph is null || graph.AdviceFingerprint != NavigationNetworks.Fingerprint(RequestedSteps.Text(captured))) return true;
        if (MainAdvice.Actions(RequestedSteps.Text(captured)).Any(action => !graph.Stops.Any(stop => stop.AdviceStep == action.Number)
                && graph.NonTravelAdviceSteps?.Contains(action.Number) != true)) return true;
        // A missing interior/area approach must not spend another model turn when the supported
        // roads already reach every manual destination's vicinity. The strict report keeps the
        // uncertainty; the local plot leaves the final gaps undrawn.
        return Coverage(captured with { NavigationNetwork = graph }, now, permitManualApproaches: true)
            is not { MatchesCurrentAdvice: true, DisconnectedStops.Count: 0 };
    }

    internal static JsonObject Schema()
    {
        var schema = AdviceFormat.Schema();
        var properties = schema["properties"]!.AsObject();
        foreach (var key in properties.Select(pair => pair.Key).Where(key => key is not
            ("text" or "navigationAdvice" or "sources" or "navigationNetwork")).ToArray()) properties.Remove(key);
        schema["required"] = new JsonArray(properties.Select(pair => (JsonNode?)JsonValue.Create(pair.Key)).ToArray());
        return schema;
    }

    internal static JsonNode? ExpandResponse(JsonNode? response)
    {
        if (response is not JsonObject answer) return response;
        foreach (var field in new[] { "questAdvice", "professionAdvice", "gearAdvice", "inventoryAdvice" }) answer[field] = "";
        return answer;
    }

    internal static void RestoreSummary(JsonObject answer, NavigationNetwork? network, List<string> restored)
    {
        if (network is null || network.Stops.Count == 0 || !NavigationNetworks.Valid(network) ||
            answer["text"] is not JsonValue field || !field.TryGetValue<string>(out var text) ||
            !string.IsNullOrWhiteSpace(text)) return;
        // A validated stop is independent of route continuity, arrival and completion.
        answer["text"] = $"Sourced navigation stops: {network.Stops.Count}.";
        restored.Add("navigation.text");
    }
}
