using System.Text.Json;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

internal enum AdviceLocationAvailability
{
    Current, PickupIfOffered, PickupAfterPrerequisites, TurnInWhenReady, ObjectiveAfterPickup, TurnInAfterPickup,
    FlightMasterIfAccessible
}

/// <summary>Presentation bounds and destination identity, without selecting gameplay strategies.</summary>
public static class MainAdvice
{
    public const int MaximumSteps = 7;
    public const int Capacity = 10;
    public static int Limit(CharacterState? state) => Math.Clamp(state?.Preferences.MaximumNextSteps ?? MaximumSteps, 1, Capacity);
    public static int DisplayLimit(CharacterState state) => Limit(state) + state.RequestedSteps.Count;
    internal static string LocationLabel(AdviceLocationAvailability availability, bool approximate = false) => availability switch
    {
        AdviceLocationAvailability.PickupIfOffered => "Quest pickup if offered",
        AdviceLocationAvailability.PickupAfterPrerequisites => "Quest pickup after preceding steps, if offered",
        AdviceLocationAvailability.TurnInWhenReady => "Turn-in when ready",
        AdviceLocationAvailability.ObjectiveAfterPickup => approximate ? "Quest area after accepting" : "After accepting the quest",
        AdviceLocationAvailability.TurnInAfterPickup => "Turn-in after accepting and completing the quest",
        AdviceLocationAvailability.FlightMasterIfAccessible => "Flight master if accessible",
        _ => approximate ? "Quest area" : "Location"
    };
    public static List<(int Number, string Text)> Actions(string text) => Regex.Matches(text, @"(?m)^\s*(\d+)[.)]\s+([^\r\n]+)")
        .Select(match => (int.TryParse(match.Groups[1].Value, out var number) ? number : 0, match.Groups[2].Value)).ToList();

    public static void Validate(string text, int maximum = MaximumSteps)
    {
        var actions = Actions(text);
        if (actions.Count > maximum || actions.Where((action, index) => action.Number != index + 1).Any())
            throw new ProtocolException($"Advice must contain at most {maximum} consecutive main next steps. Pending changes are retained.");
    }

    public static Dictionary<string, int> StepNumbers(CharacterState? state)
    {
        var result = new Dictionary<string, int>();
        if (state is null) return result;
        if (state.RequestedSteps.Count == 0 && (string.IsNullOrWhiteSpace(state.Advice.NextSteps) || state.Advice.NextSteps.Trim() == "[clear]"))
        {
            if (PriorityScheduling.ContextPending(state)) return result;
            foreach (var (step, number) in state.Plan.NumberedSteps(state)
                .Select((step, index) => (step, index + 1)))
                if (step.PinId is not null) result.TryAdd(step.PinId, number);
            return result;
        }
        var pins = ResearchMapPins.PlanIdentity(state);
        foreach (var action in ProgressionItineraries.For(state).Actions.Take(DisplayLimit(state)))
        {
            foreach (var pin in DestinationPins(state, action.Number, action.Text, pins))
                result.TryAdd(pin.Id, action.Number);
            var definition = new StepCompletionDefinition(action.Number,action.Requirements,action.ManualOnly);
            foreach (var step in state.Plan.Steps.Where(step => step.PinId is not null && pins.All(pin => pin.Id != step.PinId)
                && !string.IsNullOrWhiteSpace(step.Title) &&
                (definition is { Requirements.Count: > 0 }
                    ? definition.Requirements.Any(requirement => requirement.QuestId == step.QuestId && requirement.Phase == step.Phase)
                    : Regex.IsMatch(AdviceFormat.DisplayText(action.Text), @"(?<![\p{L}\p{N}])" + Regex.Escape(step.Title) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                        || Regex.IsMatch(action.Text, @"(?:quest=|quest/)" + step.QuestId + @"(?!\d)"))))
                result.TryAdd(step.PinId!, action.Number);
        }
        return result;
    }

    internal static IReadOnlyDictionary<int, List<(MapPoi Point, bool Approximate, AdviceLocationAvailability Availability)>> StepLocations(CharacterState state, long now)
    {
        var result = new Dictionary<int, List<(MapPoi, bool, AdviceLocationAvailability)>>();
        if (state.Preferences.IsBankAlt) return result;
        var pins = ResearchMapPins.ForLocalPlan(state, now).Where(pin => pin.Valid && pin.NextStep
            && pin.Geometry is "Point" or "Area").ToList();
        var observed = QuestMapLocations.UniqueMarkers(state);
        var checks = NextStepChecklist.Current(state, now).Where(check => check.CompletedAt is null).ToList();
        var itinerary = ProgressionItineraries.For(state);
        var actions = itinerary.Actions.Take(DisplayLimit(state)).ToList();
        if (actions.Count == 0)
        {
            foreach (var check in checks)
                if (check.Requirements is [var requirement] && observed.TryGetValue(requirement, out var point))
                    result[check.Number] = [(point, requirement.Phase == "Objective", AdviceLocationAvailability.Current)];
            return result;
        }
        return ProjectLocations(state, itinerary, actions, pins, observed, checks.Select(check => check.Number).ToHashSet(),
            number => PlanLinks.Selected(state, now).Where(row => row.Number == number).SelectMany(row => row.Members));
    }

    // Project the proposed actions before adding player-inserted steps. Use the
    // same eligibility, conditional phases and map frames as the UI.
    internal static HashSet<int> MissingDestinations(CharacterState captured, Recommendation draft, long now)
    {
        if (captured.Preferences.IsBankAlt || draft.Advice?.Itinerary is not { Structured: true } itinerary
            || !itinerary.Actions.Any(a => a.RequiresDestination)) return [];
        var state = captured with
        {
            Research = ResearchMapPins.AppliedResearch(captured, captured, draft, now),
            Advice = draft.Advice with { NextSteps = itinerary.Text },
            AdviceMapPins = ResearchMapPins.AppliedPins(captured, draft),
            RequestedSteps = [], AssessedSections = captured.Sections
        };
        var pins = ResearchMapPins.ForLocalPlan(state, now).Where(p => p.Valid && p.NextStep
            && p.Geometry is "Point" or "Area").ToList();
        var members = (draft.StrategyResponse?.Opportunities ?? []).ToLookup(o => o.AdviceStep);
        var pending = itinerary.Actions.Select(a => a.Number).ToHashSet();
        // A replay of the same journey can include a completed objective whose
        // old pin is now correctly hidden. Keep its confirmation and return leg.
        if (captured.Advice.Itinerary is { Structured: true }
            && ProgressionItineraries.ConfirmationScope(captured with { RequestedSteps = [] }) == ProgressionItineraries.ConfirmationScope(state))
            pending.ExceptWith(NextStepChecklist.Current(state, now).Where(c => c.CompletedAt != null).Select(c => c.Number));
        var shown = ProjectLocations(state, itinerary, itinerary.Actions, pins, QuestMapLocations.UniqueMarkers(state),
            pending, number => members[number]);
        var missing = draft.UnresolvedDestinationSteps.Where(pending.Contains).ToHashSet();
        foreach (var action in itinerary.Actions.Where(a => a.RequiresDestination && pending.Contains(a.Number)))
        {
            var points = shown.GetValueOrDefault(action.Number)?.Select(item => item.Point).ToArray() ?? [];
            if (!HasDestinations(action, points)) missing.Add(action.Number);
        }
        return missing;
    }

    internal static bool HasDestinations(ItineraryAction action, IReadOnlyList<MapPoi> points) =>
        (action.DestinationKeys.Count == 0 ? action.Requirements.Count > 0
            : ProgressionItineraries.CompleteBindings(action, points))
        && action.Requirements.All(r => points.Any(pin => pin.QuestId == r.QuestId && pin.QuestPhase == r.Phase));

    private static Dictionary<int, List<(MapPoi Point, bool Approximate, AdviceLocationAvailability Availability)>> ProjectLocations(
        CharacterState state, ProgressionItinerary itinerary, List<ItineraryAction> actions, List<MapPoi> pins,
        Dictionary<StepQuestRequirement, MapPoi> observed, HashSet<int> pendingNumbers,
        Func<int, IEnumerable<StrategicOpportunity>> members)
    {
        var result = new Dictionary<int, List<(MapPoi, bool, AdviceLocationAvailability)>>();
        var maps = NavigationLocations.ReferenceMaps(state);
        bool NamedMap(MapPoi pin) => maps.Any(map => map.MapId == pin.MapId && !string.IsNullOrWhiteSpace(map.Name));
        var pendingActions = actions.Where(action => pendingNumbers.Contains(action.Number))
            .Select(action => action.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var action in actions)
        {
            if (!pendingNumbers.Contains(action.Number)) continue;
            var pendingPrerequisite = action.DependsOn.Any(pendingActions.Contains);
            var selected = ProgressionItineraries.DestinationPins(action, pins);
            var locations = new List<(MapPoi Point, bool Approximate, AdviceLocationAvailability Availability)>();
            foreach (var pin in selected)
            {
                if (!NamedMap(pin) || pin.QuestId is > 0 && action.Requirements.Count > 0
                    && !ResearchMapPins.MatchesPhase(action, pin)) continue;
                var availability = AdviceLocationAvailability.Current;
                if (!MapRelevance.Includes(pin, state))
                {
                    if (!itinerary.Structured || !action.RequiresDestination)
                        continue;
                    if (IncludesFlightLearningLocation(state, action, pin, members))
                        availability = AdviceLocationAvailability.FlightMasterIfAccessible;
                    else if (!ResearchMapPins.MatchesPhase(action, pin))
                        continue;
                    else if (MapRelevance.IncludesAdviceTurnIn(pin, state))
                        availability = AdviceLocationAvailability.TurnInWhenReady;
                    else if (!string.IsNullOrWhiteSpace(action.Condition) && pin.QuestId is int questId
                        && MapRelevance.IncludesAdviceAfterPickup(pin, state)
                        && HasPlannedPickup(action, questId, actions, pins, state))
                        availability = pin.QuestPhase == "TurnIn" ? AdviceLocationAvailability.TurnInAfterPickup
                            : AdviceLocationAvailability.ObjectiveAfterPickup;
                    else continue;
                }
                if (pin is { QuestPhase: "Pickup", QuestId: > 0 })
                {
                    if (pendingPrerequisite)
                        availability = AdviceLocationAvailability.PickupAfterPrerequisites;
                    else if (!observed.TryGetValue(new(pin.QuestId.Value, "Pickup"), out var offer) || offer.MapId != pin.MapId)
                        availability = AdviceLocationAvailability.PickupIfOffered;
                }
                locations.Add((pin, pin.Geometry == "Area", availability));
            }
            foreach (var requirement in action.Requirements.Distinct())
                if (!locations.Any(location => location.Point.QuestId == requirement.QuestId && location.Point.QuestPhase == requirement.Phase)
                    && observed.TryGetValue(requirement, out var point) && NamedMap(point))
                    locations.Add((point, requirement.Phase == "Objective",
                        requirement.Phase == "Pickup" && pendingPrerequisite
                            ? AdviceLocationAvailability.PickupAfterPrerequisites : AdviceLocationAvailability.Current));
            if (locations.Count > 0) result[action.Number] = locations;
        }
        return result;
    }

    private static bool IncludesFlightLearningLocation(CharacterState state, ItineraryAction action, MapPoi pin,
        Func<int, IEnumerable<StrategicOpportunity>> members)
    {
        if (pin.Category != "Flight" || pin.QuestId is > 0 || !string.IsNullOrWhiteSpace(pin.Faction)
            || !action.ManualOnly || string.IsNullOrWhiteSpace(action.Condition))
            return false;
        var target = members(action.Number)
            .Where(member => member.DestinationKeys.Contains(pin.Id)
                || pin.ItineraryKey is { Length: > 0 } key && member.DestinationKeys.Contains(key))
            .SelectMany(member => member.OutcomeCriteria)
            .Where(outcome => outcome.Kind == "Flight" && outcome.Amount == 1)
            .Select(outcome => outcome.Target).Distinct(StringComparer.Ordinal).Take(2).ToArray();
        if (target is not [var flightId]) return false;

        // The current-build map observation identifies the flight master and faction.
        // Use it only to check presentation eligibility for this already sourced point.
        var flight = TravelEvidence.Merge(state).Flights.Find(entry => entry.Id == flightId);
        return flight is { Undiscovered: true, Evidence: "MapHint" or "TaxiWindow", Faction: "Alliance" or "Horde" or "Neutral" }
            && flight.SourceClientKey == SqliteKnowledgeStore.ClientKey(state)
            && MapRelevance.Includes(pin with { Faction = flight.Faction }, state)
            && (pin.Name.Equals(flight.Name, StringComparison.OrdinalIgnoreCase)
                || FlightReferences.MatchesStation(state, flight, pin));
    }

    private static bool HasPlannedPickup(ItineraryAction action, int questId, List<ItineraryAction> actions,
        List<MapPoi> pins, CharacterState state)
    {
        var dependencies = action.DependsOn.ToHashSet(StringComparer.Ordinal);
        for (var index = actions.IndexOf(action) - 1; index >= 0; index--)
        {
            var earlier = actions[index];
            if (!dependencies.Remove(earlier.Id)) continue;
            if (earlier.RequiresDestination && earlier.Requirements.Contains(new(questId, "Pickup"))
                && ProgressionItineraries.DestinationPins(earlier, pins).Any(pin =>
                    pin.QuestId == questId && pin.QuestPhase == "Pickup" && MapRelevance.Includes(pin, state)))
                return true;
            dependencies.UnionWith(earlier.DependsOn);
        }
        return false;
    }

    public static string DestinationKey(CharacterState state)
    {
        var pins = ResearchMapPins.PlanIdentity(state).Where(pin => pin.Valid && pin.NextStep && pin.Geometry == "Point").ToList();
        var actions = ProgressionItineraries.For(state).Actions.Take(DisplayLimit(state)).Select(action =>
        {
            var destinations = DestinationPins(state, action.Number, action.Text, pins)
                .OrderBy(pin => pin.MapId).ThenBy(pin => pin.X).ThenBy(pin => pin.Y).ThenBy(pin => pin.QuestId).ThenBy(pin => pin.QuestPhase)
                .Select(pin => new { pin.MapId, pin.X, pin.Y, pin.QuestId, pin.QuestPhase }).Distinct().ToList();
            // Citation targets are evidence metadata, not changed destination intent. An
            // unresolved later action must not renew research just because its source URL changed.
            return new { action.Number, Destinations = destinations, Unresolved = destinations.Count == 0 ? AdviceFormat.DisplayText(action.Text).Trim() : "" };
        });
        return NavigationNetworks.Fingerprint(JsonSerializer.Serialize(actions, Protocol.Json));
    }

    public static bool NamesDestination(string action, MapPoi pin) =>
        Regex.IsMatch(AdviceFormat.DisplayText(action), @"(?<![\p{L}\p{N}])" + Regex.Escape(pin.Name) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool MatchesDestination(string action, MapPoi pin) => NamesDestination(action, pin)
        || pin.QuestId > 0 && Regex.IsMatch(action, @"(?:quest=|quest/)" + pin.QuestId + @"(?!\d)");

    public static List<MapPoi> DestinationPins(CharacterState state, int number, string action, IEnumerable<MapPoi> candidates)
        => ProgressionItineraries.DestinationPins(state,number,candidates);

    internal static List<MapPoi> LegacyDestinationPins(CharacterState state,int number,string action,IEnumerable<MapPoi> candidates)
    {
        var matches = candidates.Where(pin => MatchesDestination(state, number, action, pin)).ToList();
        var named = matches.Where(pin => NamesDestination(action, pin)).ToList();
        // Different requirements of one quest can share a phase. An explicitly named location
        // selects that stop rather than every objective area for the same quest/phase.
        return matches.Where(pin => pin.QuestId is not > 0
            || !named.Any(other => other.QuestId == pin.QuestId && other.QuestPhase == pin.QuestPhase)
            || named.Contains(pin)).ToList();
    }

    private static bool MatchesDestination(CharacterState state, int number, string action, MapPoi pin)
    {
        var definition = state.Advice.StepCompletion?.FirstOrDefault(entry => entry.AdviceStep == number);
        // A shared quest name/URL cannot bind an objective and its return to every quest phase.
        if (pin.QuestId is > 0 && definition is { Requirements.Count: > 0 })
            return definition.Requirements.Any(requirement => requirement.QuestId == pin.QuestId && requirement.Phase == pin.QuestPhase);
        return MatchesDestination(action, pin) || state.Plan.Steps.Any(step => step.QuestId == pin.QuestId
            && step.Phase == pin.QuestPhase && !string.IsNullOrWhiteSpace(step.Title)
            && MatchesDestination(action, pin with { Name = step.Title }));
    }
}
