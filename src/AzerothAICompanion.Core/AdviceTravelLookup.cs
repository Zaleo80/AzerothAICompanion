using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>One assessment's immutable, locally resolved stops. No provider-supplied origin, coordinates or access.</summary>
internal sealed class AdviceTravelLookup
{
    internal const string Name = "compare_travel";
    private const int MaxOrders = 3;
    private readonly CharacterState state;
    private readonly PlayerMapSnapshot origin;
    private readonly long now;
    private readonly Func<IDisposable> pin;
    private readonly Dictionary<string, Candidate> candidates = new(StringComparer.Ordinal);
    private sealed record Candidate(LocalDestination Stop, long At, long? ExpiresAt, bool Pending);
    private int orders;
    private readonly List<Estimate> estimates = [];

    // Keep only comparable totals, never the solver's geometry or a proposed itinerary.
    private sealed record Estimate(int Order, HashSet<string> Stops, bool Connected, bool Conditional,
        double? Seconds, long? Copper, Prefix? BeforeGap);

    private sealed record Prefix(int ThroughOrdinal, string[] Tail, double Seconds, long? Copper);

    private static Prefix? BeforeGap(TravelOption selected, NavigationRoute route, JsonArray ids)
    {
        if (selected.Connected || selected.FirstBlockedAdviceStep is not int blocked || blocked <= 2
            || route.CompletedStops < blocked - 1) return null;
        // The leg approaching the gap may itself be several minutes long. Exclude all of it.
        var legs = route.Legs.TakeWhile(leg => leg.AdviceStep < blocked).ToArray();
        if (legs.Length == 0) return null;
        return new(blocked - 1, ids.Skip(blocked - 2).Select(id => id!.GetValue<string>()).ToArray(),
            legs.Sum(l => l.Edge.Seconds + l.WaitSeconds),
            legs.Any(l => l.Edge.CostCopper < 0) ? null : legs.Sum(l => l.Edge.CostCopper));
    }

    private static object? ComparePrefixes(Prefix? current, Prefix? previous)
    {
        // Equal full sets plus the same endpoint and onward sequence imply equal visits up to the gap.
        if (current == null || previous == null || !current.Tail.SequenceEqual(previous.Tail)) return null;
        return new { current.ThroughOrdinal, secondsChange = current.Seconds - previous.Seconds,
            copperChange = current.Copper - previous.Copper };
    }

    private AdviceTravelLookup(CharacterState state, PlayerMapSnapshot origin, long now)
    {
        this.state = state;
        this.origin = origin;
        this.now = now;
        pin = RouteSources.CapturePin(state);
    }

    internal static JsonObject Definition() => JsonSerializer.SerializeToNode(new
    {
        type = "function", name = Name,
        description = "Compare a proposed journey before finalizing travel advice. Use only travelId values in this turn's sessionBrief.reusableDestinations and questAreas.observedStops, in intended order. Up to three orders. No plan changes, coordinates or new research.",
        inputSchema = new
        {
            type = "object", additionalProperties = false, required = new[] { "stops" },
            properties = new { stops = new { type = "array", minItems = 1, maxItems = MainAdvice.Capacity,
                items = new { type = "string", minLength = 1, maxLength = 32 } } }
        }
    }, Protocol.Json)!.AsObject();

    internal const string Guidance = """
        Choose useful actions for the player's weighted goals and available session first. Respect hard constraints, requested steps, prerequisites and quest phases. Keep pending phases conditional. Before finalizing a trip call compare_travel with its travelIds in visit order. If independent visits allow a meaningful alternative, compare a second order of the same stops that groups nearby work. Preserve distinct actions and dependencies. Prefer a connected, affordable journey with less travel including waits when outcomes are equivalent. Explain a worthwhile detour in the relevant action's tip. Never drop useful work just because a path is incomplete or a different trip is faster.
        Check that the chosen order matches the final destination bindings. Map stop ordinals back to actions, including multiple stops per action. Put each approachCheck and fare check in its own visit's action. A floor change at an entrance can block the following visit. Keep untimed city returns optional. Never claim savings for gaps, omitted visits or unknown costs. Flight means learned taxi. PersonalFlight requires local departure evidence. Never infer access from mounts, class or a public route. Travel IDs are temporary, never destination keys. A preview cannot establish arrival, completion, new pins or replace required research.
        """;

    // Bind only destinations already offered by the assessment contract. A new turn
    // issues new handles, even if an old tool definition is reused on the thread.
    internal static AdviceTravelLookup? Bind(CharacterState state, long now, JsonObject payload)
    {
        if (!state.NavigationOptions.Enabled || !RouteSources.Available(state)
            || SqliteKnowledgeStore.ClientKey(state) is not {} client || state.CharacterId == ObservationEngine.GeneralChat
            || state.Preferences.IsBankAlt || !state.Preferences.LlmRequestsEnabled) return null;
        if (state.Telemetry?.Data?["clientKey"] is {} source && source.ToString() != client) return null;
        var origin = PlayerMapSnapshot.From(state, now);
        if (origin.Position is not { Valid:true } || origin.ObservedAt <= 0 || origin.ObservedAt > now
            || origin.MapId is not (> 0 and < 1_000_000_000)) return null;

        var lookup = new AdviceTravelLookup(state, origin, now);
        var scope = Guid.NewGuid().ToString("N")[..10];
        void BindStop(JsonObject row, Candidate candidate)
        {
            var id = scope + "-" + (lookup.candidates.Count + 1);
            lookup.candidates.Add(id, candidate);
            row["travelId"] = id;
        }
        if (payload["sessionBrief"]?["reusableDestinations"] is JsonArray { Count: > 0 } reusable)
        {
            var entries = ResearchMapPins.VerifiedEntries(state, now).ToDictionary(e => e.Location.Id, StringComparer.Ordinal);
            var pins = ResearchMapPins.Evidence(state, now).ToDictionary(p => p.Id, StringComparer.Ordinal);
            foreach (var row in reusable.OfType<JsonObject>())
            {
                if (row["key"]?.GetValue<string>() is not {} key || !entries.TryGetValue(key, out var proof)
                    || !pins.TryGetValue(key, out var pin) || pin.Geometry is not ("Point" or "Area")) continue;
                var pending = !MapRelevance.Includes(pin, state);
                if (pending && !MapRelevance.IncludesAdviceTurnIn(pin, state)) continue;
                var stop = LocalNavigationPlanner.ResearchedStop(0, QuestMapLocations.Resolve(state, pin));
                BindStop(row, new(stop, proof.ResearchedAt, proof.ExpiresAt, pending));
            }
        }
        if (payload["questAreas"]?["observedStops"] is JsonArray { Count: > 0 } observed
            && state.MapObservation is { ObservedAt: > 0 } map && map.ObservedAt <= now
            && (map.Data?["clientKey"] is not {} mapClient || mapClient.ToString() == client))
        {
            var markers = QuestMapLocations.UniqueMarkers(state);
            foreach (var row in observed.OfType<JsonObject>())
            {
                var requirement = new StepQuestRequirement(row["questId"]!.GetValue<int>(), row["phase"]!.GetValue<string>());
                if (!markers.TryGetValue(requirement, out var marker) || marker.MapId != row["mapId"]!.GetValue<int>()
                    || marker.MapId >= 1_000_000_000) continue;
                BindStop(row, new(LocalNavigationPlanner.ObservedStop(state, 0, requirement, marker),
                    map.ObservedAt, marker.MarkerExpiry, false));
            }
        }
        return lookup.candidates.Count == 0 ? null : lookup;
    }

    internal object Compare(JsonObject arguments, CancellationToken token)
    {
        if (arguments.Count != 1 || arguments["stops"] is not JsonArray { Count: > 0 and <= MainAdvice.Capacity } ids)
            throw new ArgumentException();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<Candidate>();
        foreach (var id in ids)
        {
            if (id is not JsonValue literal || !literal.TryGetValue<string>(out var key)
                || !seen.Add(key) || !candidates.TryGetValue(key, out var candidate)) throw new ArgumentException();
            ordered.Add(candidate);
        }
        if (orders >= MaxOrders) return new { error = "Travel comparison limit reached. Use the existing estimates." };
        orders++;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(40));
        try
        {
            using var generation = pin();
            var stops = ordered.Select((c, i) => c.Stop with { AdviceStep = i + 1 }).ToList();
            var result = TravelComparison.Evaluate(state, origin, now, limit.Token, out var plan, stops);
            limit.Token.ThrowIfCancellationRequested();
            if (result.Profile is not {} profile) return new { error = "Local travel unavailable." };
            var selected = result.Selected;
            var approach = TravelStepChecks.Approach(plan, selected.FirstBlockedAdviceStep, selected.Gaps);
            var current = new Estimate(orders, seen, selected.Connected, selected.Conditional,
                selected.TotalSeconds, selected.TotalCopper, BeforeGap(selected, plan.Route, ids));
            var sameStops = estimates.Where(e => e.Stops.SetEquals(seen)).Select(e => new
            {
                previousOrder = e.Order, previousConnected = e.Connected, previousConditional = e.Conditional,
                secondsChange = current.Seconds - e.Seconds, copperChange = current.Copper - e.Copper,
                beforeGapOnly = ComparePrefixes(current.BeforeGap, e.BeforeGap)
            }).ToArray();
            estimates.Add(current);
            return new
            {
                order = current.Order, sameStops,
                profile.ClientKey, profile.Revision, profile.EvaluatedAt, profile.PositionObservedAt,
                profile.SpendableCopper, profile.ReservedCopper, profile.Mobility,
                serviceAccess = new { profile.HasSourcedBindLanding, readyPortalAbilities = profile.ReadyPortalAbilities.Take(8) },
                stops = ordered.Select((c, i) => new { ordinal = i + 1, travelId = ids[i]!.GetValue<string>(),
                    c.Pending, evidenceAt = c.At, c.ExpiresAt,
                    approachCheck = approach.Step == i + 1 ? approach.Text : null,
                    checkFare = selected.Segments.Any(s => s.AdviceStep == i + 1 && s.FareCopper == null),
                    modes = selected.Segments.Where(s => s.AdviceStep == i + 1).Select(s => s.Mode).Distinct() }),
                selected = Summary(result.Selected), alternatives = result.Alternatives.Select(Summary),
                cityReturnWithoutLandingTime = result.UncostedReturn is {} city ? new { ordinal = city.AdviceStep, city.MapId } : null,
                interpretation = "Estimates for the supplied stops only. Ordinals start at one. sameStops changes are this order minus each previous order for identical visits. Negative means less. beforeGapOnly compares travel through that ordinal only, never the whole trip. Missing differences are unknown. Totals include waits and exclude gameplay. Unknown fares are not free. Walking may include swimming. A city-only return has no timed landing."
            };
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        { return new { error = "Local route data unavailable. Treat this journey as unknown." }; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return new { error = "Local travel time limit reached. Treat this journey as unknown." }; }
    }

    private static object Summary(TravelOption option) => new
    {
        option.Variant, option.Connected, option.Conditional, firstBlockedOrdinal = option.FirstBlockedAdviceStep,
        option.Gaps, option.TotalSeconds, option.ExtraSeconds, option.WaitSeconds, option.TotalCopper, option.KnownCopper,
        option.HasUnknownFare, option.EstimatedMinimumCopper, option.EstimatedMaximumCopper,
        modes = option.Segments.Select(s => s.Mode).Distinct(), swimming = option.Segments.Any(s => s.IncludesSwimming)
    };
}
