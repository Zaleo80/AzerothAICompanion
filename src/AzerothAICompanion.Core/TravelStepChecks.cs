using System.Text.Json;

namespace AzerothAICompanion.Core;

/// <summary>Local checks for the current numbered actions. Never persist a preview or edit the itinerary.</summary>
internal sealed class TravelStepChecks
{
    private readonly string owner;
    private readonly string? client;
    private readonly string destinations;
    private readonly int[] steps;
    private readonly int? checkStep;
    private readonly string? approach;
    private readonly string? markerId;
    private readonly int visit;

    private TravelStepChecks(CharacterState state, IReadOnlyList<LocalDestination> stops, int? checkStep, string? approach, string? markerId, int visit)
    {
        owner = state.CharacterId;
        client = SqliteKnowledgeStore.ClientKey(state);
        destinations = JsonSerializer.Serialize(stops, Protocol.Json);
        steps = stops.Select(s => s.AdviceStep).ToArray();
        this.checkStep = checkStep;
        this.approach = approach;
        this.markerId = markerId;
        this.visit = visit;
    }

    internal static (int? Step, string? Text) Approach(NavigationPresentation plan, int? blocked, IReadOnlyCollection<string> gaps)
    {
        // The next visit is blocked, but the player needs this check at the entrance before leaving.
        if (plan.FloorChangeAtStep is int entrance && !plan.BlockedByOriginFloor && !plan.UnresolvedOriginApproach)
            return (entrance, "Check the entrance and floor here before continuing.");
        if (blocked == null) return default;
        return (blocked, plan.BlockedByOriginFloor ? "Check your starting floor before continuing." :
            gaps.Contains("Departure") && gaps.Contains("Arrival") ? "Check both ends of the plotted path in game." :
            gaps.Contains("Departure") ? "Find the start of the plotted path in game." :
            gaps.Contains("Walk") ? "Check the missing walking connection before continuing." :
            gaps.Contains("Arrival") ? "Check the final approach in game where the path ends." :
            gaps.Contains("MissingRoute") ? "Confirm the way to this stop before setting out." : null);
    }

    internal static NavigationPresentation Attach(CharacterState state, NavigationPresentation plan,
        IReadOnlyList<LocalDestination> stops, PlayerMapSnapshot snapshot, LocalDestination? target, int visit = 0)
    {
        var (gaps, _, blocked) = TravelComparison.Coverage(plan, stops, snapshot);
        var (step, approach) = Approach(plan, blocked, gaps);
        if (approach == null && !plan.Route.HasUnknownFare) return plan;
        var marker = approach != null && target?.AdviceStep == step ? target?.MarkerId : null;
        return plan with { TravelStepChecks = new(state, stops, step, approach, marker, visit) };
    }

    private static TravelStepChecks? Current(CharacterState state, NavigationPresentation? plan, long now)
    {
        if (plan is not { Retained: false, DirectionsCurrent: true, LocalDirections: true, TravelStepChecks: {} advice }
            || !state.NavigationOptions.Enabled || state.Preferences.IsBankAlt || state.CharacterId != advice.owner
            || advice.client == null || SqliteKnowledgeStore.ClientKey(state) != advice.client
            || plan.RouteDestinationKey != MainAdvice.DestinationKey(state) || LocalNavigationPlanner.WaitingForItinerary(state)
            || advice.destinations != JsonSerializer.Serialize(LocalNavigationPlanner.Destinations(state, now), Protocol.Json))
            return null;
        return advice;
    }

    // A missing price or conditional quest alone never makes a location difficult to find.
    internal static (int Step, string MarkerId)? MapTarget(CharacterState state, NavigationPresentation? plan, long now) =>
        plan is { Complete: false } && Current(state, plan, now) is { checkStep: int step, markerId: string marker }
            ? (step, marker) : null;

    // Resolve the original visit, even after progress trims earlier legs or an action has multiple stops.
    // Only its last real walk can supply a preview. Never extend a line to the destination pin.
    internal static NavigationLeg? ApproachLeg(NavigationPresentation plan, string id)
    {
        if (plan is not { Complete: false, Retained: false, DirectionsCurrent: true, LocalDirections: true,
                TravelStepChecks: { markerId: {} marker, visit: > 0 } advice }
            || id != marker || plan.BlockedByOriginFloor || plan.UnresolvedOriginApproach
            || !(plan.FloorChangeAtStep == advice.checkStep || plan.UnresolvedApproach && !plan.WalkingGap)) return null;
        var last = plan.Route.Legs.LastOrDefault(l => l.AdviceStep == advice.visit && !l.Edge.LocalJoin);
        return last is { Edge.HasGroundGeometry: true, Edge.ShapePoints.Count: >= 2 } ? last : null;
    }

    internal static Dictionary<int, string> Checks(CharacterState state, NavigationPresentation? plan, long now)
    {
        var checks = new Dictionary<int, string>();
        if (plan == null || Current(state, plan, now) is not {} advice) return checks;

        // Local progress trims legs without renumbering them. Never repeat a fare check after boarding.
        var legs = plan.Route.Legs;
        var skip = plan.TravelProgress?.InTransit == true && legs.Count > 0 ? TransportDirections.RideEnd(legs, 0) + 1 : 0;
        foreach (var leg in legs.Skip(skip))
        {
            if (leg.Edge.LocalJoin || leg.Edge.CostCopper >= 0 || leg.AdviceStep < 1 || leg.AdviceStep > advice.steps.Length) continue;
            checks[advice.steps[leg.AdviceStep - 1]] = leg.Edge.Mode == "Flight"
                ? "If you use a flight master, check the fare against your budget."
                : "If you board, check the fare against your travel budget first.";
        }
        if (advice.checkStep is int step && advice.approach is {} text)
            checks[step] = checks.TryGetValue(step, out var fare) ? fare + " " + text : text;
        return checks;
    }
}
