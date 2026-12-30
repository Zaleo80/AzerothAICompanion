using System.Collections.Immutable;

namespace AzerothAICompanion.Core;

internal enum TravelVariant
{
    Selected, OnFoot, WithoutPersonalFlight, WithoutTaxi, WithoutHearthstone, WithoutPortals, WithoutScheduledTransport, KnownFree
}

public sealed record TravelSegment(int AdviceStep, string Mode, int FromMapId, int ToMapId, double Seconds,
    double WaitSeconds, long? FareCopper, bool IncludesSwimming, string SourceUrl);
public sealed record CityReturnOption(int AdviceStep, int MapId, string City);
public sealed record TravelOption(string Variant, int RoutedStops, int RequestedStops, bool Connected, int? FirstBlockedAdviceStep,
    bool Conditional, string Status, ImmutableArray<string> Gaps, double? TotalSeconds, double? ExtraSeconds,
    double RoutedSeconds, double WaitSeconds, long? TotalCopper, long KnownCopper, bool HasUnknownFare,
    long? EstimatedMinimumCopper, long? EstimatedMaximumCopper, ImmutableArray<TravelSegment> Segments);

/// <summary>Local alternatives for exactly the same ordered advice. No plan updates, research or provider calls.</summary>
public sealed record TravelComparison(TravelProfile? Profile, TravelOption Selected,
    ImmutableArray<TravelOption> Alternatives, CityReturnOption? UncostedReturn)
{
    public static TravelComparison Compare(CharacterState state, PlayerMapSnapshot snapshot, long now,
        CancellationToken token = default) => Evaluate(state, snapshot, now, token, out _);

    internal static TravelComparison Evaluate(CharacterState state, PlayerMapSnapshot snapshot, long now,
        CancellationToken token, out NavigationPresentation primary, IReadOnlyList<LocalDestination>? preview = null)
    {
        token.ThrowIfCancellationRequested();
        using var scope = RouteSources.Pin(state);
        var inputs = state.NavigationOptions.Enabled && RouteSources.Available(state)
            && (preview != null || !LocalNavigationPlanner.WaitingForItinerary(state))
            ? TravelInputs.Capture(state, snapshot, now, false) : null;
        NavigationPresentation Solve(TravelVariant variant) =>
            LocalNavigationPlanner.Solve(state, snapshot, now, token, false, inputs, variant, preview);

        primary = Solve(TravelVariant.Selected);
        IReadOnlyList<LocalDestination> stops = inputs == null ? [] : preview ?? LocalNavigationPlanner.Destinations(state, now);
        var selected = Describe(TravelVariant.Selected, primary, stops, snapshot);
        var alternatives = ImmutableArray.CreateBuilder<TravelOption>();
        if (inputs != null && primary.Route.Legs.Count > 0)
        {
            foreach (var variant in Variants(primary.Route))
            {
                token.ThrowIfCancellationRequested();
                alternatives.Add(Describe(variant, Solve(variant), stops, snapshot, selected.TotalSeconds));
            }
        }
        var city = primary.ReturnHome is {} home && home.Stop > 0 && home.Stop <= stops.Count
            ? new CityReturnOption(stops[home.Stop - 1].AdviceStep, home.MapId, home.City) : null;
        return new(inputs?.Describe(state, snapshot, now), selected, alternatives.ToImmutable(), city);
    }

    // Only re-solve constraints that change the selected journey. An alternative can also be disconnected.
    private static IEnumerable<TravelVariant> Variants(NavigationRoute route)
    {
        var modes = route.Legs.Where(l => !l.Edge.LocalJoin).Select(l => l.Edge.Mode).ToHashSet();
        if (modes.Any(m => m != "Walk") || route.Legs.Any(l => l.Edge.Requirements.Any(
            r => r.StartsWith("mounted-swim:", StringComparison.Ordinal)))) yield return TravelVariant.OnFoot;
        if (modes.Contains("PersonalFlight")) yield return TravelVariant.WithoutPersonalFlight;
        if (modes.Contains("Flight")) yield return TravelVariant.WithoutTaxi;
        if (modes.Contains("Hearthstone")) yield return TravelVariant.WithoutHearthstone;
        if (modes.Contains("Portal")) yield return TravelVariant.WithoutPortals;
        if (modes.Overlaps(["Boat", "Zeppelin", "Tram"])) yield return TravelVariant.WithoutScheduledTransport;
        if (route.HasUnknownFare || route.KnownCostCopper > 0) yield return TravelVariant.KnownFree;
    }

    // Apply after directional quotes. Internal joins include optimistic walking candidates.
    internal static bool Allows(TravelVariant variant, NavigationEdge edge) => variant switch
    {
        TravelVariant.OnFoot => edge.LocalJoin || edge.Mode == "Walk",
        TravelVariant.WithoutPersonalFlight => edge.Mode != "PersonalFlight",
        TravelVariant.WithoutTaxi => edge.Mode != "Flight",
        TravelVariant.WithoutHearthstone => edge.Mode != "Hearthstone",
        TravelVariant.WithoutPortals => edge.Mode != "Portal",
        TravelVariant.WithoutScheduledTransport => edge.Mode is not ("Boat" or "Zeppelin" or "Tram"),
        TravelVariant.KnownFree => edge.CostCopper == 0,
        _ => true
    };

    internal static (ImmutableArray<string> Gaps, bool Connected, int? Blocked) Coverage(
        NavigationPresentation presentation, IReadOnlyList<LocalDestination> stops, PlayerMapSnapshot snapshot)
    {
        var route = presentation.Route;
        var gaps = ImmutableArray.CreateBuilder<string>();
        if (presentation.BlockedByOriginFloor || presentation.FloorChange != null) gaps.Add("Floor");
        if (presentation.UnresolvedOriginApproach) gaps.Add("Departure");
        if (presentation.WalkingGap) gaps.Add("Walk");
        if (presentation.UnresolvedApproach) gaps.Add("Arrival");
        if (presentation.NeedsResearch && !presentation.OnlyMissingBind) gaps.Add("DestinationOrTransfer");
        if (snapshot.MapId is null || snapshot.Position is not {Valid:true}) gaps.Add("Position");
        else if (route.CompletedStops < stops.Count && !presentation.UnresolvedApproach) gaps.Add("MissingRoute");
        var connected = presentation.Complete && gaps.Count == 0 && !presentation.Retained && stops.Count > 0
            && route.Legs.Count > 0 && route.CompletedStops == stops.Count;
        int? blocked = stops.Count == 0 || connected ? null
            : presentation.UnresolvedOriginApproach || presentation.BlockedByOriginFloor ? stops[0].AdviceStep
            : presentation.FloorChangeBeforeStep ?? (presentation.WalkingGap ? stops[0].AdviceStep
            : route.CompletedStops < stops.Count ? stops[route.CompletedStops].AdviceStep : null);
        return (gaps.ToImmutable(), connected, blocked);
    }

    private static TravelOption Describe(TravelVariant variant, NavigationPresentation presentation,
        IReadOnlyList<LocalDestination> stops, PlayerMapSnapshot snapshot, double? selectedSeconds = null)
    {
        var route = presentation.Route;
        var (gaps, connected, blocked) = Coverage(presentation, stops, snapshot);
        double? total = connected ? route.Seconds : null;
        var estimate = route.EstimatedFare;
        var segments = route.Legs.Where(l => !l.Edge.LocalJoin).Select(l => new TravelSegment(
            stops[l.AdviceStep - 1].AdviceStep, l.Edge.Mode, l.From.OriginMapId ?? l.From.MapId,
            l.To.OriginMapId ?? l.To.MapId, l.Edge.Seconds, l.WaitSeconds,
            l.Edge.CostCopper >= 0 ? l.Edge.CostCopper : null, l.Edge.IncludesSwimming, l.Edge.SourceUrl));
        return new(variant.ToString(), route.CompletedStops, stops.Count, connected, blocked, route.Conditional,
            route.Status, gaps, total, total - selectedSeconds, route.Seconds, route.Legs.Sum(l => l.WaitSeconds),
            connected && !route.HasUnknownFare ? route.CostCopper : null, route.KnownCostCopper, route.HasUnknownFare,
            connected ? estimate?.MinimumCopper : null, connected ? estimate?.MaximumCopper : null, [..segments]);
    }
}
