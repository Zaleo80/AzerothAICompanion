using System.Collections.Immutable;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record MountJournalSummary(long ObservedAt, int Collected, int? ReportedUsable, int? ActiveId);
public sealed record DepartureMobility(long? ObservedAt, double? GroundSpeed, double? SwimSpeed,
    double? AirSpeed, string? FlightStyle, int? SkyridingMountId, int? EquipmentItemId,
    bool? SteadyArea, bool? AdvancedArea, bool? SkyridingUnlocked);

/// <summary>Coordinate-free evidence for one local solve. Available services still require a path to their endpoints.</summary>
public sealed record TravelProfile(string ClientKey, string Revision, long EvaluatedAt, int? DepartureMapId,
    long PositionObservedAt, MountJournalSummary? Journal, DepartureMobility Mobility,
    long? MoneyCopper, long? MoneyObservedAt, long ReservedCopper, long? SpendableCopper,
    HearthstonePlanningContext? Hearthstone, bool HasSourcedBindLanding,
    ImmutableArray<FlightObservation> LearnedFlights, ImmutableArray<FlightFareObservation> CurrentFares,
    ImmutableArray<string> ServiceModes, ImmutableArray<string> ReadyPortalAbilities);

// Keep coordinates, access tokens and research graphs inside the local solver.
internal sealed record TravelInputs(TravelPlanningContext Context, NavigationNetwork? Reference,
    HashSet<string> Access, RidingAccess? Riding, long Reserve, long? Budget, string Faction,
    List<LocalTravelNode> Nodes, List<LocalTravelEdge> Connections, List<NavigationEdge> Transfers)
{
    internal static TravelInputs Capture(CharacterState state, PlayerMapSnapshot snapshot, long now, bool retained)
    {
        var context = TravelNavigation.PlanningContextAt(state, now);
        var reference = NavigationReferences.PlanningContext(state, now);
        var riding = !retained && Fresh(snapshot, now) && RidingAccess.Current(state, now) is {} current
            && current.MapId == snapshot.MapId ? current : null;
        var access = NavigationPlanner.AccessAt(state, now, context, riding);
        var reserve = StrategicResources.TravelReserve(state, now, reference?.ReservedCopper ?? 0);
        long? budget = context.MoneyCopper is {} money ? Math.Max(0, money - reserve) : null;
        var faction = state.Sections.GetValueOrDefault("character") is {Status:"available" or "partial", Data:{} data}
            ? data["faction"]?.ToString() ?? "Unknown" : "Unknown";
        var nodes = LocalNavigationPlanner.UsableTravelNodes(state, access);
        var ids = nodes.Select(n => n.Id).ToHashSet();
        var connections = LocalNavigationPlanner.EligibleEdges(state, now, access)
            .Where(e => ids.Contains(e.From) && ids.Contains(e.To)).ToList();
        var used = connections.SelectMany(e => new[] {e.From, e.To}).ToHashSet();
        nodes.RemoveAll(n => !used.Contains(n.Id) && n.Mode != "Flight");
        var transfers = new List<NavigationEdge>();
        if (reference != null)
        {
            var usable = TravelEvidence.ApplyHearthstone(TravelEvidence.ApplyFares(reference, state, now), state, now);
            var catalogue = RouteSources.Travel(state);
            foreach (var edge in usable.Edges)
            {
                if (edge.Mode is "Walk" or "Mount" || !edge.Requirements.All(access.Contains)
                    || edge.Faction is not ("Any" or "Neutral") && edge.Faction != faction) continue;
                if (edge.Mode == "Flight" && edge.Requirements.Any(requirement =>
                    catalogue.Nodes.Any(n => n.AccessToken == requirement) && nodes.All(n => n.AccessToken != requirement))) continue;
                transfers.Add(edge);
            }
        }
        return new(context, reference, access, riding, reserve, budget, faction, nodes, connections, transfers);
    }

    private static bool Fresh(PlayerMapSnapshot snapshot, long now) =>
        snapshot.MapId > 0 && snapshot.Position is {Valid:true} && snapshot.ObservedAt > 0 && now - snapshot.ObservedAt is >= 0 and <= 120;

    internal TravelProfile Describe(CharacterState state, PlayerMapSnapshot snapshot, long now)
    {
        var key = SqliteKnowledgeStore.ClientKey(state)!;
        static int? Id(JsonNode? n) => int.TryParse(n?.ToString(), out var id) && id > 0 ? id : null;
        static bool? Flag(JsonNode? n) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
        static double? Speed(double? value) => value > 0 ? value : null;

        MountJournalSummary? journal = null;
        if (state.Sections.GetValueOrDefault("mounts") is {Status:"available" or "partial", Data:{} mounts} section
            && mounts["clientKey"]?.ToString() == key && section.ObservedAt > 0 && section.ObservedAt <= now
            && mounts["collected"] is JsonArray rows)
        {
            var entries = rows.Take(512).OfType<JsonObject>().Where(e => Id(e["id"]) != null).DistinctBy(e => Id(e["id"])).ToList();
            var usable = entries.Select(e => Flag(e["usable"])).ToArray();
            journal = new(section.ObservedAt, entries.Count, usable.All(b => b.HasValue) ? usable.Count(b => b == true) : null,
                Id(entries.FirstOrDefault(e => Flag(e["active"]) == true)?["id"]));
        }

        JsonObject? area = null;
        int? equipment = null;
        long? observed = null;
        if (Fresh(snapshot, now) && !PriorityScheduling.IsUnloadedSnapshot(state)
            && state.Sections.GetValueOrDefault("travel") is {Status:"available" or "partial", Data:{} travel} sample
            && travel["clientKey"]?.ToString() == key && sample.ObservedAt > 0 && now - sample.ObservedAt is >= 0 and <= 120)
        {
            if (key == RetailAtlas.Client && travel["flightArea"] is JsonObject facts && Id(facts["mapId"]) == snapshot.MapId)
                area = facts;
            if (travel["riding"] is JsonObject row && Id(row["mapId"]) == snapshot.MapId
                && long.TryParse(row["observedAt"]?.ToString(), out var at) && now - at is >= 0 and <= 120)
                equipment = Id(row["equipmentItemId"]);
            if (area != null || equipment != null || Riding != null) observed = sample.ObservedAt;
        }
        var mobility = new DepartureMobility(observed, Speed(Riding?.GroundSpeed), Speed(Riding?.SwimSpeed), Speed(Riding?.AirSpeed),
            Riding is {AirSpeed:>0} ? Riding.SkyridingMount > 0 ? "Skyriding" : "Steady" : null,
            Riding?.SkyridingMount > 0 ? Riding.SkyridingMount : null, equipment,
            Flag(area?["steady"]), Flag(area?["advanced"]), Flag(area?["unlocked"]));
        var modes = Connections.Select(e => e.Mode).Concat(Transfers.Select(e => e.Mode)).Distinct().Order(StringComparer.Ordinal);
        var abilities = Transfers.Where(e => e.Mode == "Portal").SelectMany(e => e.Requirements)
            .Where(r => r.StartsWith("spell:", StringComparison.Ordinal) || r.StartsWith("item:", StringComparison.Ordinal))
            .Where(r => Access.Contains("ready:" + r) || Access.Contains("ready:" + r[(r.IndexOf(':') + 1)..]))
            .Distinct().Order(StringComparer.Ordinal);
        return new(key, RouteSources.Revision(state), now, snapshot.MapId, snapshot.ObservedAt, journal, mobility,
            Context.MoneyCopper, Context.MoneyObservedAt, Reserve, Budget, Context.Hearthstone, Transfers.Any(e => e.Mode == "Hearthstone"),
            [..Context.Flights.Where(f => f.Undiscovered == false)], [..Context.Fares ?? []], [..modes], [..abilities]);
    }
}
