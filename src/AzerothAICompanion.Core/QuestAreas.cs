using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

internal static class QuestAreas
{
    // A conservative visual grouping on one normalized map, never a walking distance.
    // Require every pair to fit so a chain of points cannot span the map.
    private const double Diameter = .06;

    internal static List<List<MapPoi>> Group(IEnumerable<MapPoi> points)
    {
        var groups = new List<List<MapPoi>>();
        foreach (var pin in points.OrderBy(p => p.MapId).ThenBy(p => p.X).ThenBy(p => p.Y))
        {
            var group = groups.FirstOrDefault(area => area[0].MapId == pin.MapId &&
                area.All(p => (p.X-pin.X)*(p.X-pin.X) + (p.Y-pin.Y)*(p.Y-pin.Y) <= Diameter*Diameter));
            if (group is null) groups.Add([pin]);
            else group.Add(pin);
        }
        return groups;
    }

    internal static object Context(CharacterState state, long now)
    {
        // Use destination evidence independent of the selected itinerary and player movement.
        var strategic = state with { Telemetry = null };
        var map = PlayerMapSnapshot.From(strategic);
        var pins = ResearchMapPins.Evidence(state, now).Concat(map.Points)
            .Where(p => p.Valid && p.MapId < 1_000_000_000 && p.Category == "Quest"
                && p.QuestId > 0 && p.QuestPhase is "Objective" or "TurnIn"
                && p.Geometry is "Point" or "Area" && MapRelevance.Includes(p, state))
            .DistinctBy(p => (p.MapId, p.QuestId, p.X, p.Y))
            .GroupBy(p => p.QuestId).Take(128).SelectMany(g => g.Take(3));
        var markedHandIns = pins.Where(pin => pin.QuestPhase == "TurnIn").Select(pin => pin.QuestId).ToHashSet();
        return new
        {
            // The checklist limit applies to selected actions. The advisor
            // needs the independently observed options before weighting them.
            observedStops = QuestMapLocations.UniqueMarkers(strategic)
                .Where(pair => pair.Key.Phase is "Objective" or "TurnIn")
                .OrderBy(pair => pair.Key.QuestId).Take(128)
                .Select(pair => new { pair.Key.QuestId, pair.Key.Phase, pair.Value.MapId }).ToArray(),
            handInsWithoutMarker = QuestActions.ReadyIds(state)
                .Where(id => !markedHandIns.Contains(id) && !ObjectivePlanner.IsOpportunistic(state, id)
                    && !ObjectivePlanner.IsSuggestedForAbandonment(state, id))
                .Distinct().Take(MainAdvice.Capacity).ToArray(),
            origin = state.Sections.GetValueOrDefault("zone") is {Status:"available" or "partial", Data: { } data} zone
                ? new { zone.ObservedAt, mapId = data["mapId"]?.DeepClone(), subzone = data["subzone"]?.DeepClone() } : null,
            groups = Group(pins).Select(area => new
            {
                area[0].MapId,
                questIds = area.Select(p => p.QuestId).Distinct().Order().ToArray()
            }).OrderByDescending(area => area.questIds.Length).Take(128).ToArray()
        };
    }

    // Overlapping map artwork and a quest-log heading are search leads. Neither
    // establishes an objective, a turn-in, an accessible border or travel time.
    internal sealed record ResearchLead(string LogHeader, int MapId, string Locality, ResearchCandidate[] Candidates);
    internal sealed record ResearchCandidate(int Id, string? Title, string Phase);

    internal static ResearchLead[] ResearchLeads(CharacterState state, GameDataSnapshot snapshot, JsonArray quests)
    {
        if (state.Sections.GetValueOrDefault("zone") is not { Status: "available" or "partial", Data: { } zone }
            || zone["mapId"] is not JsonValue id || !id.TryGetValue<int>(out var originId) || originId <= 0
            || snapshot.ClientKey is not { } client || client != SqliteKnowledgeStore.ClientKey(state))
            return [];

        var maps = snapshot.Rows.Where(row => row.Dataset == "mapHierarchy" && row.Category is "Region" or "City")
            .Select(row => JsonNode.Parse(row.Json)).OfType<JsonObject>()
            .Where(record => record["provenance"]?["expired"]?.ToString() == "false" &&
                record["provenance"]?["sourceClientKey"]?.ToString() is { } source &&
                (source == client || !GameProduct.RetailKey(client) &&
                    PublicReferenceVersions.CanUse(state, source) &&
                    string.Equals(source.Split('/')[1], client.Split('/')[1], StringComparison.Ordinal)))
            .Select(record => record["data"].Deserialize<MapLink>(Protocol.Json)).OfType<MapLink>().ToArray();
        var origin = maps.FirstOrDefault(map => map.MapId == originId);
        var names = maps.GroupBy(map => map.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1).ToDictionary(group => group.Key, group => group.Single(), StringComparer.OrdinalIgnoreCase);
        var observedName = zone["zone"]?.ToString();
        return quests.OfType<JsonObject>().Where(quest => quest["failed"]?.ToString() != "true" &&
                quest["id"] is JsonValue questId && questId.TryGetValue<int>(out var number) && number > 0 &&
                quest["logHeader"] is JsonValue)
            .GroupBy(quest => quest["logHeader"]!.ToString(), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var map = names.GetValueOrDefault(group.Key);
                var relation = map?.MapId == originId || string.Equals(group.Key, observedName, StringComparison.OrdinalIgnoreCase)
                    ? "ObservedZoneHeading" : OverlapsSibling(origin, map) ? "OverlappingMapFrames" : null;
                return (group, map, relation);
            })
            .Where(item => item.relation is not null)
            .OrderBy(item => item.relation == "ObservedZoneHeading" ? 0 : 1)
            .ThenByDescending(item => item.group.Count(quest => quest["observedObjectiveProgress"]?.ToString() == "true"))
            .Take(4).Select(item => new ResearchLead(
                item.group.Key, item.relation == "ObservedZoneHeading" ? originId : item.map!.MapId, item.relation!,
                item.group.OrderByDescending(quest => quest["observedObjectiveProgress"]?.ToString() == "true"
                    || quest["readyToTurnIn"]?.ToString() == "true").Take(4).Select(quest => new ResearchCandidate(
                        quest["id"]!.GetValue<int>(), quest["title"]?.ToString() is { Length: > 0 and <= 120 } title ? title : null,
                        quest["readyToTurnIn"]?.ToString() == "true" ? "TurnIn" : "Objective")).ToArray())).ToArray();
    }

    private static bool OverlapsSibling(MapLink? origin, MapLink? other) =>
        origin is { Kind: "Region", ParentMapId: { } parent, Bounds: { Valid: true } a } &&
        other is { Kind: "Region", Bounds: { Valid: true } b } && other.ParentMapId == parent &&
        Math.Max(a.Left, b.Left) < Math.Min(a.Left + a.Width, b.Left + b.Width) &&
        Math.Max(a.Top, b.Top) < Math.Min(a.Top + a.Height, b.Top + b.Height);

    internal sealed record DestinationLead(int QuestId, string Phase, string Title);

    internal static string DestinationQuery(CharacterState state, DestinationLead lead)
    {
        var edition = GameProduct.Retail(state) ? "World of Warcraft Retail" : "WoW Forever";
        var phase = lead.Phase == "TurnIn" ? "turn-in NPC" : "objective location";
        return FormattableString.Invariant($"{edition} quest {lead.QuestId} {lead.Title} {phase} coordinates");
    }

    internal static IEnumerable<DestinationLead> OpeningDestinationLeads(CharacterState state, long now,
        IEnumerable<ResearchCandidate> locality)
    {
        var known = LocatedPhases(state, now);
        var group = QuestDifficulty.ObservedGroupQuestIds(state);
        var eligible = QuestActions.Active(state).OfType<JsonObject>()
            .Where(quest => !QuestActions.Failed(quest) && (QuestActions.Ready(quest) || QuestActions.HasObservedProgress(quest)) &&
                quest["id"] is JsonValue id && id.TryGetValue<int>(out var number) && !group.Contains(number) &&
                !ObjectivePlanner.IsOpportunistic(state, number) && !ObjectivePlanner.IsSuggestedForAbandonment(state, number))
            .Select(quest => new StepQuestRequirement(quest["id"]!.GetValue<int>(),
                QuestActions.Ready(quest) ? "TurnIn" : "Objective"))
            .ToHashSet();
        return locality.Where(candidate => candidate.Title is { } title && !title.Any(char.IsControl) &&
                eligible.Contains(new(candidate.Id, candidate.Phase)) && !known.Contains(new(candidate.Id, candidate.Phase)))
            .DistinctBy(candidate => candidate.Id)
            .Select(candidate => new DestinationLead(candidate.Id, candidate.Phase, candidate.Title!));
    }

    private static HashSet<StepQuestRequirement> LocatedPhases(CharacterState state, long now)
    {
        var known = QuestMapLocations.UniqueMarkers(state).Keys.ToHashSet();
        known.UnionWith(ResearchMapPins.Evidence(state, now)
            .Where(pin => pin.Valid && pin.Category == "Quest" && pin.QuestId > 0
                && pin.Geometry is ("Point" or "Area") && MapRelevance.Includes(pin, state))
            .Select(pin => new StepQuestRequirement(pin.QuestId!.Value, pin.QuestPhase)));
        return known;
    }

    internal static IEnumerable<DestinationLead> UnlocatedStops(CharacterState state, long now)
    {
        var known = LocatedPhases(state, now);
        var active = QuestActions.Active(state).OfType<JsonObject>()
            .Where(quest => !QuestActions.Failed(quest)).ToLookup(quest => quest["id"]?.ToString(), StringComparer.Ordinal);
        foreach (var step in state.Plan.Steps)
        {
            if (step.Phase is not ("Objective" or "TurnIn") || known.Contains(new(step.QuestId, step.Phase))
                || ObjectivePlanner.IsOpportunistic(state, step.QuestId)
                || ObjectivePlanner.IsSuggestedForAbandonment(state, step.QuestId)
                || QuestActions.IsRequirementOnly(step, state)
                || active[step.QuestId.ToString(CultureInfo.InvariantCulture)].Take(2).ToArray() is not [var quest]
                || QuestActions.Ready(quest) != (step.Phase == "TurnIn")
                || string.IsNullOrWhiteSpace(step.Title) || step.Title.Length > 250 || step.Title.Any(char.IsControl))
                continue;
            yield return new(step.QuestId, step.Phase, step.Title);
        }
    }
}
