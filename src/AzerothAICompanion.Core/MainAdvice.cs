using System.Text.Json;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

/// <summary>Presentation bounds and destination identity, without selecting gameplay strategies.</summary>
public static class MainAdvice
{
    public const int MaximumSteps = 5;
    public const int Capacity = 10;
    public static int Limit(CharacterState? state) => Math.Clamp(state?.Preferences.MaximumNextSteps ?? MaximumSteps, 1, Capacity);
    public static int DisplayLimit(CharacterState state) => Limit(state) + state.RequestedSteps.Count;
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
            foreach (var (step, number) in state.Plan.Steps.Take(Limit(state)).Where(step => !QuestActions.IsRequirementOnly(step, state))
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
