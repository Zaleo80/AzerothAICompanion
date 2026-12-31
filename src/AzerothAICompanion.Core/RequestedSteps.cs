using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record StepEdit(string Action, string Id, string Text, string SourceQuote,
    bool RequiresDestination, string PinKey, int QuestId, string Phase, int AfterStep = 0);

public sealed record RequestedStep(string Id, string Text, string SourceQuote, long AddedAt,
    bool RequiresDestination, ResearchKnowledge? Destination, StepQuestRequirement? Requirement,
    int AfterSuggested = 0);

/// <summary>Character-owned commitments survive replacement of the advisor's suggested itinerary.</summary>
public static class RequestedSteps
{
    public const int Maximum = 10;
    public const int CombinedMaximum = MainAdvice.Capacity + Maximum;

    internal static JsonNode Schema() => JsonNode.Parse("""
        {"type":"array","maxItems":10,"items":{"type":"object","additionalProperties":false,
        "properties":{"action":{"type":"string","enum":["Add","Cancel","Complete"]},
        "id":{"type":"string"},"text":{"type":"string"},"sourceQuote":{"type":"string"},
        "requiresDestination":{"type":"boolean"},"pinKey":{"type":"string"},"questId":{"type":"integer"},
        "phase":{"type":"string","enum":["Pickup","Objective","TurnIn"]},
        "afterStep":{"type":"integer","minimum":0,"maximum":20}},
        "required":["action","id","text","sourceQuote","requiresDestination","pinKey","questId","phase","afterStep"]}}
        """)!;

    public static object Context(CharacterState state, long now)
    {
        var pins = WithDestinations(state, [], now);
        return state.RequestedSteps.Select((step,index) => new
        {
            step.Id, number = RequestNumber(state, index), step.AfterSuggested, step.Text, step.RequiresDestination, step.Requirement,
            destination = pins.Where(pin => pin.Id == step.Destination?.Location.Id)
                .Select(pin => new { pin.Name, pin.MapId, pin.SourceUrl, step.Destination!.ExpiresAt }).FirstOrDefault()
        });
    }

    // Only an already authorized assessment can supply a replacement for missing evidence.
    internal static List<RequestedStep> BindMissing(CharacterState captured, CharacterState current, Recommendation answer, long now)
    {
        if (captured.RequestedSteps.Count == 0 || current.RequestedSteps.Count == 0 || !answer.WebResearchPerformed)
            return current.RequestedSteps;
        var pins = WithDestinations(captured, [], now);
        var incoming = ResearchMapPins.FromAnswer(captured, answer, now);
        return current.RequestedSteps.Select(step =>
        {
            if (!step.RequiresDestination || !captured.RequestedSteps.Any(old => old.Id == step.Id)
                || pins.Any(pin => pin.Id == step.Destination?.Location.Id)) return step;
            var matches = incoming.Where(entry => entry.Location.ItineraryKey == step.Id).ToList();
            return matches is [var match] && match.Location.MapId < 1_000_000_000 && match.Location.Geometry is "Point" or "Area"
                && MapRelevance.Includes(match.Location, current) ? step with { Destination = match } : step;
        }).ToList();
    }

    internal static (CharacterState State, string Notice) Apply(CharacterState current, CharacterState captured,
        string question, List<StepEdit> edits, List<MapPoi>? pins, long now)
    {
        if (edits.Count == 0) return (current, "");
        var rejected = (current, "\n\nNext steps unchanged. Please specify the action or existing requested step in character Chat.");
        if (current.CharacterId == ObservationEngine.GeneralChat || current.CharacterId != captured.CharacterId
            || current.SessionId != captured.SessionId || edits.Count > Maximum) return rejected;
        var active = current.RequestedSteps.ToList();
        var original = ProgressionItineraries.For(captured).Actions;
        if (edits.Any(edit => edit?.Action == "Add") && (Text(current) != Text(captured)
            || !current.RequestedSteps.Select(s => s.Id).SequenceEqual(captured.RequestedSteps.Select(s => s.Id))))
            return (current, "\n\nNext steps changed while I was answering. Please confirm the action against the updated plan.");
        var additions = new List<(int Gap, RequestedStep Step)>();
        var notices = new List<string>();
        var incoming = pins is { Count: > 0 } ? ChatMapAnnotations.Merge(current, pins, now) : [];
        var existing = ChatMapAnnotations.Read(captured, now);
        foreach (var edit in edits)
        {
            if (edit is null || string.IsNullOrWhiteSpace(edit.SourceQuote) || edit.SourceQuote.Length > 2000
                || !question.Contains(edit.SourceQuote, StringComparison.Ordinal)) return rejected;
            if (edit.Action is "Cancel" or "Complete")
            {
                if (edit.AfterStep != 0 || edit.Text != "" || edit.PinKey != "" || edit.RequiresDestination || edit.QuestId != 0
                    || edit.Phase != "Objective") return rejected;
                var old = active.Find(step => step.Id == edit.Id);
                if (old is null || !captured.RequestedSteps.Any(step => step.Id == edit.Id)) return rejected;
                active.Remove(old);
                notices.Add((edit.Action == "Cancel" ? "Cancelled" : "Completed") + " — " + old.Text);
                continue;
            }
            if (edit.Action != "Add" || edit.AfterStep < 0 || edit.AfterStep > original.Count
                || edit.Id != "" || string.IsNullOrWhiteSpace(edit.Text)
                || edit.Text.Length > 500 || edit.Text.Any(char.IsControl) || edit.Text.IndexOfAny(['☐', '☑', '\u2028', '\u2029']) >= 0 || edit.PinKey is not { Length: <= 200 }
                || edit.QuestId < 0 || edit.Phase is not ("Pickup" or "Objective" or "TurnIn")) return rejected;
            var text = edit.Text.Trim();
            if (string.IsNullOrWhiteSpace(AdviceFormat.DisplayText(text))) return rejected;
            if (active.Concat(additions.Select(add => add.Step)).Any(step => string.Equals(step.Text, text, StringComparison.OrdinalIgnoreCase)))
            {
                notices.Add("Already in Next steps — " + text);
                continue;
            }
            if (active.Count + additions.Count >= Maximum) return (current, "\n\nNext steps unchanged. Complete or cancel a requested step first (10 active requests maximum).");
            ResearchKnowledge? destination = null;
            if (edit.RequiresDestination && edit.PinKey.Length > 0)
            {
                var matches = incoming.Where(entry => pins?.Any(pin => pin.Id == entry.Location.Id
                    && pin.ItineraryKey == edit.PinKey) == true)
                    .Concat(existing.Where(entry => entry.Location.Id == edit.PinKey)).ToList();
                if (matches is [var match] && match.Location.MapId < 1_000_000_000 && match.Location.Geometry is "Point" or "Area"
                    && MapRelevance.Includes(match.Location, current with { ChatMapReferences = [..incoming, ..existing] })) destination = match;
            }
            var before = original.Take(edit.AfterStep).Count(action => captured.RequestedSteps.Any(s => s.Id == action.Id));
            additions.Add((edit.AfterStep, new("requested:" + Guid.NewGuid().ToString("N"), text, edit.SourceQuote, now,
                edit.RequiresDestination, destination, edit.QuestId > 0 ? new(edit.QuestId, edit.Phase) : null,
                edit.AfterStep - before)));
        }
        // Existing requests keep their relative order. Equal gaps preserve the provider's execution order.
        var suggestedCount = original.Count - captured.RequestedSteps.Count;
        var ordered = additions.Count == 0 ? active : active.Select(step =>
                (Gap: original.FindIndex(action => action.Id == step.Id) + 1,
                 Step: step with { AfterSuggested = Math.Min(suggestedCount, step.AfterSuggested) }))
            .Concat(additions).OrderBy(entry => entry.Gap).Select(entry => entry.Step).ToList();
        var updated = current with { RequestedSteps = ordered };
        foreach (var (_, step) in additions)
            notices.Add($"Added to Next steps — {RequestNumber(updated, ordered.IndexOf(step))}. {step.Text}" +
                (step.RequiresDestination && step.Destination is null ? " (destination unverified)" : ""));
        return (NextStepChecklist.Refresh(updated, now), "\n\n" + string.Join("\n", notices));
    }

    internal static List<MapPoi> WithDestinations(CharacterState state, List<MapPoi> ordinary, long? now)
    {
        var destinations=Destinations(state,now);
        return destinations.Count==0 ? ordinary : destinations.Select(entry=>entry.Location)
            .Concat(ordinary).DistinctBy(pin=>pin.Id).ToList();
    }

    internal static List<ResearchKnowledge> Destinations(CharacterState state,long? now)
    {
        if (state.RequestedSteps.Count==0) return [];
        var entries = state.RequestedSteps.Select(step => step.Destination).OfType<ResearchKnowledge>().ToList();
        if (entries.Count == 0) return [];
        if (now is long at)
            entries = ChatMapAnnotations.Read(state with { ChatMapReferences = entries }, at);
        var scoped = state with { ChatMapReferences = entries };
        return entries.Where(entry => entry.Location.MapId < 1_000_000_000 && MapRelevance.Includes(entry.Location, scoped))
            .Select(entry=>entry with {Location=entry.Location with { NextStep=true,ItineraryKey=null }}).ToList();
    }

    public static string Text(CharacterState state) => state.RequestedSteps.Count == 0
        ? state.Advice.NextSteps : ProgressionItineraries.For(state).Text;

    // Store gaps in the suggested itinerary so cancelling a request never moves another across a suggestion.
    // Legacy requests have gap zero. If a replacement plan is shorter, clamp to its last available gap.
    internal static int RequestNumber(CharacterState state, int index) => index + 1 +
        Math.Clamp(state.RequestedSteps[index].AfterSuggested, 0,
            Math.Min(MainAdvice.Limit(state), MainAdvice.Actions(state.Advice.NextSteps).Count));

    public static int DisplayNumber(IReadOnlyList<RequestedStep> requests, int suggestion) =>
        suggestion + requests.Count(step => step.AfterSuggested < suggestion);

    internal static ProgressionItinerary Combine(CharacterState state, ProgressionItinerary suggested)
    {
        if (state.RequestedSteps.Count == 0) return suggested;
        var actions = state.RequestedSteps.Select((step,index) => new ItineraryAction(step.Id, RequestNumber(state, index),
            step.Text, step.Requirement is null ? [] : [step.Requirement], step.Requirement is null,
            step.Destination is null ? [] : [step.Destination.Location.Id], [], "", [], step.RequiresDestination)).ToList();
        actions.AddRange(suggested.Actions.Take(MainAdvice.Limit(state)).Select(action =>
            action with { Number = DisplayNumber(state.RequestedSteps, action.Number) }));
        return new(actions.OrderBy(action => action.Number).ToList());
    }
}
