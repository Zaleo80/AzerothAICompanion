using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

/// <summary>An accepted quest or a retained recommendation does not establish player activity.</summary>
public static class QuestActions
{
    public static bool Failed(JsonNode? quest) => quest?["failed"] is JsonValue flag && flag.TryGetValue<bool>(out var value) && value;
    public static bool Ready(JsonNode? quest) => !Failed(quest)
        && (quest?["complete"]?.ToString() == "true" || quest?["readyToTurnIn"]?.ToString() == "true");

    // Display observed counters only. A partial counter cannot confirm a step or a turn-in.
    public static IEnumerable<string> Progress(CharacterState state, ItineraryAction action)
    {
        var objectives = action.Requirements.Where(r => r.Phase == "Objective").Select(r => r.QuestId).ToHashSet();
        if (objectives.Count == 0) yield break;
        foreach (var quest in Active(state).OfType<JsonObject>())
        {
            if (Number(quest["id"]) is not int id || Failed(quest) || !objectives.Contains(id)
                || quest["objectives"] is not JsonArray rows) continue;
            foreach (var row in rows.OfType<JsonObject>())
            {
                if (Number(row["numRequired"]) is not int total || total <= 0
                    || Number(row["numFulfilled"]) is not int count || count < 0 || count >= total
                    || row["finished"]?.ToString() == "true"
                    || row["text"] is not JsonValue text || !text.TryGetValue<string>(out var label)) continue;
                label = Regex.Replace(label, @"^\s*\d+\s*/\s*\d+\s*|\s*:?\s*\d+\s*/\s*\d+\s*$", "").Trim();
                if (label.Length is > 0 and <= 100 && !label.Any(char.IsControl) && label.IndexOfAny(['☐','☑']) < 0)
                    yield return $"{label} {count}/{total}";
            }
        }
    }

    public static bool HasObservedProgress(JsonNode? quest) => !Failed(quest) && quest?["objectives"] is JsonArray rows
        && rows.OfType<JsonObject>().Any(row => Number(row["numFulfilled"])>0 || row["finished"]?.ToString()=="true");

    private static (int Quantity,string Item,bool Remaining)? ItemRequirement(JsonNode? quest)
    {
        if(quest?["objectives"] is not JsonArray rows) return null;
        foreach(var row in rows.OfType<JsonObject>())
        {
            if(row["type"]?.ToString()!="item" || Number(row["numRequired"]) is not >0
                || row["finished"]?.ToString()=="true") continue;
            var required=Number(row["numRequired"])!.Value;
            var current=Number(row["numFulfilled"]);
            var remaining=current is >=0 ? required-current.Value : required;
            if(remaining<=0 || row["text"] is not JsonValue text || !text.TryGetValue<string>(out var name)) continue;
            name=Regex.Replace(name,@"^\s*\d+\s*/\s*\d+\s*|\s*:?\s*\d+\s*/\s*\d+\s*$","").Trim();
            if(name.Length is >0 and <=250) return (remaining,name,current is >=0);
        }
        return null;
    }
    private static string Label(JsonObject row) => Regex.Replace(row["text"]?.ToString()??"",
        @"^\s*\d+\s*/\s*\d+\s*|\s*:?\s*\d+\s*/\s*\d+\s*$","").Trim();

    // Display only. Preserve the original action and its confirmation key for history and details.
    public static string? CompletedObjectiveLabel(CharacterState state, NextStepCheck? check)
    {
        if(check is not {CompletedAt:not null,CompletionSource:"Observed",ManualOnly:false,
            Requirements:[{Phase:"Objective"} requirement]} || PriorityScheduling.ContextPending(state)) return null;
        var quest=Active(state).OfType<JsonObject>().FirstOrDefault(q=>Number(q["id"])==requirement.QuestId);
        if(quest?["title"] is not JsonValue title || !title.TryGetValue<string>(out var name)
            || name.Length is 0 or >150 || name.Any(char.IsControl) || name.IndexOfAny(['[',']','☑','☐'])>=0
            || !Ready(quest)) return null;
        var label=$"[{name}] · Objectives complete";
        if(quest["objectives"] is not JsonArray {Count:1} rows || rows[0] is not JsonObject row
            || Number(row["numRequired"]) is not int total || total<=0 || Number(row["numFulfilled"])!=total
            || row["finished"]?.ToString()=="false" || row["text"] is not JsonValue) return label;
        var objective=Label(row);
        return objective.Length is >0 and <=100 && !objective.Any(char.IsControl) && objective.IndexOfAny(['[',']','☑','☐'])<0
            ? $"[{name}] · {total}/{total} {objective}" : label;
    }

    private static IEnumerable<string> Remaining(JsonNode? quest)
    {
        if(quest?["objectives"] is not JsonArray rows) yield break;
        foreach(var row in rows.OfType<JsonObject>())
        {
            if(Number(row["numRequired"]) is not int total || Number(row["numFulfilled"]) is not int count
                || count<0 || count>=total || row["finished"]?.ToString()=="true" || row["text"] is not JsonValue) continue;
            var name=Label(row);
            if(name.Length is >0 and <=250 && !name.Any(char.IsControl) && name.IndexOfAny(['☐','☑'])<0)
                yield return $"{total-count} × {name}";
        }
    }

    // Compare matching counters only. A gain establishes neither location nor intent.
    public static bool AdvancedSinceAssessment(CharacterState state,JsonNode? quest)
    {
        if(Failed(quest) || Number(quest?["id"]) is not int id || id<=0 || quest?["objectives"] is not JsonArray rows
            || state.AssessedSections.GetValueOrDefault("quests") is not {Status:"partial" or "available",Data:{} data} prior
            || state.Sections.GetValueOrDefault("quests") is not {Status:"partial" or "available"} current
            || current.ObservedAt<=prior.ObservedAt || data["active"] is not JsonArray active
            || active.OfType<JsonObject>().FirstOrDefault(q=>Number(q["id"])==id)?["objectives"] is not JsonArray before)
            return false;
        foreach(var row in rows.OfType<JsonObject>())
        {
            if(Number(row["numFulfilled"]) is not int count || count<=0
                || Number(row["numRequired"]) is not int required || required<count) continue;
            var label=Label(row);
            if(label.Length==0) continue;
            var matches=before.OfType<JsonObject>().Where(old=>old["type"]?.ToString()==row["type"]?.ToString()
                && Number(old["numRequired"])==required && Label(old)==label).Take(2).ToList();
            if(matches.Count==1 && Number(matches[0]["numFulfilled"]) is int previous && previous>=0 && previous<count)
                return true;
        }
        return false;
    }

    public static IEnumerable<string> DeferredProgress(CharacterState state)
    {
        var deferred=state.Advice.JourneyReview?.Quests.Where(q=>q.Role=="Deferred").Select(q=>q.QuestId).ToHashSet();
        if(deferred is null || PriorityScheduling.ContextPending(state)) yield break;
        foreach(var quest in Active(state).OfType<JsonObject>())
        {
            if(Number(quest["id"]) is not int id || !deferred.Contains(id) || !AdvancedSinceAssessment(state,quest)
                || quest["title"] is not JsonValue text || !text.TryGetValue<string>(out var title)
                || title.Length is 0 or >150 || title.Any(char.IsControl)) continue;
            if(quest["readyToTurnIn"]?.ToString()=="true") yield return title+" · Ready to turn in";
            else if(Remaining(quest).Any()) yield return ObjectiveAction(quest,title);
        }
    }

    // An item counter establishes a requirement, not whether the player should craft, loot,
    // gather or buy it. Gameplay interpretation belongs to the context-driven advisor.
    public static string ObjectiveAction(JsonNode? quest,string title)
    {
        if (Failed(quest)) return $"Failed attempt · {title}";
        var remaining=Remaining(quest).ToArray();
        if(remaining.Length>0) return $"Remaining for {title}: "+string.Join(" · ",remaining);
        return ItemRequirement(quest) is { } target
        ? $"{(target.Remaining ? "Remaining" : "Quest requirement")} for {title}: {target.Quantity} × {target.Item}"
        : HasItemObjective(quest) ? "Quest objective: "+title : "Complete "+title;
    }

    public static bool IsRequirementOnly(ObjectiveStep step,CharacterState? state) => step.Phase=="Objective"
        && !step.Action.StartsWith("Prepare a group",StringComparison.Ordinal)
        && HasItemObjective(Active(state).FirstOrDefault(q=>Number(q?["id"])==step.QuestId));

    private static bool HasItemObjective(JsonNode? quest) => quest?["objectives"] is JsonArray rows
        && rows.OfType<JsonObject>().Any(row=>row["type"]?.ToString()=="item");

    public static string StepLabel(ObjectiveStep step,CharacterState? state)
    {
        if(step.Phase!="Objective" || step.Action.StartsWith("Prepare a group",StringComparison.Ordinal)) return step.Action;
        return ObjectiveAction(Active(state).FirstOrDefault(q=>Number(q?["id"])==step.QuestId),step.Title);
    }

    // Old persisted advice is rendered neutrally without rewriting historical provider receipts.
    public static string NeutralAdvice(string advice,CharacterState? state)
    {
        foreach(var quest in Active(state).OfType<JsonObject>())
        {
            if(HasObservedProgress(quest) || quest["title"] is not JsonValue value || !value.TryGetValue<string>(out var title)) continue;
            var pattern=@"\b(?<verb>Ga\s+verder\s+met|Continue(?:\s+with)?)\s+(?:\*\*)?"+Regex.Escape(title)+@"(?:\*\*)?(?![\p{L}\p{N}])";
            advice=Regex.Replace(advice,pattern,match=>
            {
                var dutch=match.Groups["verb"].Value.StartsWith("Ga",StringComparison.OrdinalIgnoreCase);
                if(ItemRequirement(quest) is { } target)
                {
                    var label=dutch ? (target.Remaining ? "Resterend" : "Questvereiste")
                        : (target.Remaining ? "Remaining" : "Quest requirement");
                    return $"{label} {(dutch?"voor":"for")} **{title}**: **{target.Quantity} × {target.Item}**";
                }
                return $"{(dutch?"Voltooi":"Complete")} **{title}**";
            },RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
        }
        return advice;
    }
    internal static string? TurnInConflict(CharacterState state, ProgressionItinerary? itinerary)
    {
        if (itinerary is not { Structured: true }) return null;
        var notReady = Active(state).Where(quest => quest?["readyToTurnIn"]?.ToString() == "false" &&
            quest?["complete"]?.ToString() == "false").Select(quest => Number(quest?["id"])).OfType<int>().ToHashSet();
        var invalid = itinerary.Actions.FirstOrDefault(action => string.IsNullOrWhiteSpace(action.Condition) &&
            action.Requirements.Any(requirement => requirement.Phase == "TurnIn" && notReady.Contains(requirement.QuestId)));
        return invalid is null ? null : $"Step {invalid.Number} asks for an immediate turn-in before the quest log marks it ready. Objective counters alone do not establish readiness. Make the turn-in conditional on the quest log or omit it and retain independent actions.";
    }

    internal static bool FullCountersUnconfirmed(JsonNode? quest) =>
        !Failed(quest) && quest?["readyToTurnIn"]?.ToString() == "false" &&
        quest["complete"]?.ToString() == "false" && quest["objectives"] is JsonArray { Count: > 0 } rows &&
        rows.All(row => row is JsonObject objective && Number(objective["numRequired"]) is > 0 and var required &&
            Number(objective["numFulfilled"]) == required) &&
        rows.Any(row => row?["finished"]?.ToString() == "false");

    internal static string? EvidenceConflict(CharacterState state, Recommendation answer)
    {
        if (TurnInConflict(state, answer.Advice?.Itinerary) is { } turnIn) return turnIn;
        if (answer.Advice?.Itinerary is not { Structured: true } itinerary ||
            answer.StrategyResponse?.Opportunities is not { Count: > 0 } opportunities) return null;
        var unconfirmed = Active(state).Where(FullCountersUnconfirmed)
            .Select(quest => Number(quest?["id"])).OfType<int>().ToHashSet();
        if (unconfirmed.Count == 0) return null;
        var committed = opportunities.Where(opportunity => opportunity is { AdviceStep: > 0 } &&
            (opportunity.RequiredItems is { Count: > 0 } || opportunity.CostCopper > 0))
            .Select(opportunity => opportunity.AdviceStep).ToHashSet();
        foreach (var action in itinerary.Actions.Where(action => committed.Contains(action.Number) &&
                     string.IsNullOrWhiteSpace(action.Condition)))
            if (action.Requirements.FirstOrDefault(requirement =>
                requirement.Phase == "Objective" && unconfirmed.Contains(requirement.QuestId)) is { } requirement)
                return $"Step {action.Number} commits resources to quest {requirement.QuestId} without a condition. " +
                    "Its objective counters are full, but the quest log does not confirm completion or readiness.";
        return null;
    }

    internal static IEnumerable<int> ReadyIds(CharacterState state) => Active(state)
        .Where(Ready).Select(quest => Number(quest?["id"])).OfType<int>().Where(id => id > 0);

    internal static IEnumerable<JsonNode?> Active(CharacterState? state) => state?.Sections.GetValueOrDefault("quests")
        is {Status:"available" or "partial",Data:{ } data} && data["active"] is JsonArray rows ? rows : [];
    private static int? Number(JsonNode? value) => value is JsonValue node && node.TryGetValue<int>(out var number)?number:null;
}
