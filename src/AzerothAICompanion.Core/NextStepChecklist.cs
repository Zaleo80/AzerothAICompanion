using System.Text.Json.Nodes;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed record StepQuestRequirement(int QuestId, string Phase);
public sealed record StepCompletionDefinition(int AdviceStep, List<StepQuestRequirement> Requirements, bool ManualOnly = true);
public sealed record NextStepCheck(string Key, int Number, string Text, long CreatedAt,
    List<StepQuestRequirement> Requirements, bool ManualOnly=false, long? CompletedAt=null, string? CompletionSource=null);

/// <summary>Plan-scoped confirmations, separate from immutable advice and actual quest observations.</summary>
public static class NextStepChecklist
{
    internal static JsonNode Schema() => JsonNode.Parse("""
        {"type":"array","items":{"type":"object","additionalProperties":false,"properties":{
          "adviceStep":{"type":"integer"},"manualOnly":{"type":"boolean"},
          "requirements":{"type":"array","items":{"type":"object","additionalProperties":false,
            "properties":{"questId":{"type":"integer"},"phase":{"type":"string","enum":["Pickup","Objective","TurnIn"]}},
            "required":["questId","phase"]}}},"required":["adviceStep","requirements","manualOnly"]}}
        """)!;

    internal static List<StepCompletionDefinition>? ReadDefinitions(JsonNode? value, string nextSteps)
    {
        if(value is null)return null; // Compatibility with already retained advice and older providers.
        var definitions=value.Deserialize<List<StepCompletionDefinition>>(Protocol.Json);
        var numbers=MainAdvice.Actions(nextSteps).Select(action=>action.Number).ToHashSet();
        if(definitions is null||definitions.Count!=numbers.Count||definitions.Any(definition=>definition is null
            ||!numbers.Contains(definition.AdviceStep)||definition.Requirements is null||definition.Requirements.Count>32
            ||definition.Requirements.Any(requirement=>requirement is null||requirement.QuestId<=0
                ||requirement.Phase is not ("Pickup" or "Objective" or "TurnIn")))
            ||definitions.Select(definition=>definition.AdviceStep).Distinct().Count()!=definitions.Count)
            throw new ProtocolException("The provider returned invalid next-step confirmation criteria.");
        return definitions;
    }
    public static string Key(CharacterState state,int number,string text)
    {
        if (state.RequestedSteps.Count > 0)
        {
            var suggestion = number;
            for (var index = 0; index < state.RequestedSteps.Count; index++)
            {
                var position = RequestedSteps.RequestNumber(state, index);
                if (position == number) return state.RequestedSteps[index].Id;
                if (position < number) suggestion--;
            }
            return Key(state with { RequestedSteps = [] }, suggestion, text);
        }
        return NavigationNetworks.Fingerprint(
            state.CharacterId+":"+ProgressionItineraries.ConfirmationScope(state)+":"+number
            +(ProgressionItineraries.For(state).Structured?"":":"+text.Trim()));
    }
    public static List<NextStepCheck> Current(CharacterState state,long now)
    {
        var result=new List<NextStepCheck>();
        var actions = ProgressionItineraries.For(state).Actions;
        if (actions.Count == 0 && UsesLocalPlan(state))
        {
            foreach (var step in state.Plan.NumberedSteps(state))
            {
                var key = LocalKey(state, step);
                var manual = step.QuestId <= 0 || step.Phase is not ("Pickup" or "Objective" or "TurnIn");
                Add(key, result.Count + 1, QuestActions.StepLabel(step, state),
                    manual ? [] : [new(step.QuestId, step.Phase)], manual, state.Plan.UpdatedAt);
            }
            return result;
        }
        foreach(var action in actions.Take(MainAdvice.DisplayLimit(state)))
        {
            var key=Key(state,action.Number,action.Text);
            Add(key, action.Number, action.Text, action.Requirements, action.ManualOnly,
                state.RequestedSteps.Find(step => step.Id == key)?.AddedAt ?? state.AssessedAt);
        }
        return result;

        void Add(string key, int number, string text, List<StepQuestRequirement> requirements, bool manual, long created)
        {
            var check=state.NextStepChecks.FirstOrDefault(entry=>entry.Key==key);
            if(check?.CompletedAt is null)
            {
                check=new(key,number,text,check?.CreatedAt??(created>0?created:now),
                    requirements.Distinct().ToList(),manual||requirements.Count==0);
            }
            check=check with{Number=number,Text=text};
            if(check.CompletedAt is null && !check.ManualOnly && check.Requirements.Count>0
                && check.Requirements.All(requirement=>Confirmed(state,check,requirement)))
                check=check with{CompletedAt=now,CompletionSource="Observed"};
            result.Add(check);
        }
    }

    internal static bool UsesLocalPlan(CharacterState state) => state.Plan.Steps.Count > 0 && CanUseLocalPlan(state);

    internal static bool CanUseLocalPlan(CharacterState state) =>
        !state.Preferences.IsBankAlt && state.RequestedSteps.Count == 0
        && (string.IsNullOrWhiteSpace(state.Advice.NextSteps) || state.Advice.NextSteps.Trim() == "[clear]")
        && !PriorityScheduling.ContextPending(state);

    private static string LocalKey(CharacterState state, ObjectiveStep step) => NavigationNetworks.Fingerprint(
        $"{state.CharacterId}:local:{state.Plan.UpdatedAt}:{step.QuestId}:{step.Phase}");

    internal static CharacterState ReplaceLocalPlan(CharacterState previous, CharacterState updated, long now)
    {
        if (previous.Plan == updated.Plan || !UsesLocalPlan(previous)) return updated;
        // A turn-in can remove its own row in this same import. Confirm it before
        // replacing the list, and carry only unchanged quest phases to the new revision.
        var saved = Refresh(previous, now).NextStepChecks;
        var retained = new List<NextStepCheck>();
        foreach (var step in updated.Plan.NumberedSteps(updated))
        {
            var oldKey = LocalKey(previous, step);
            var key = LocalKey(updated, step);
            if (oldKey != key && saved.FirstOrDefault(check => check.Key == oldKey) is { } check)
                retained.Add(check with { Key = key });
        }
        return updated with { NextStepChecks = [..retained, ..saved] };
    }

    // Older advice has no explicit per-action criteria. Rebind its existing structured quest
    // phases and literal entity references as evidence arrives; never freeze an early empty plan.
    // Keep an unresolved reference or a non-quest interaction manual, independently of conjunctions.
    internal static StepCompletionDefinition LegacyDefinition(CharacterState state,int number,string text,NextStepCheck? previous)
    {
        var matching=state.NavigationNetwork is { } graph&&graph.AdviceFingerprint==NavigationNetworks.Fingerprint(state.Advice.NextSteps)
            ?graph.Stops.Where(stop=>stop.AdviceStep==number).ToList():[];
        if(matching.Count>0)return new(number,matching.Where(stop=>stop.QuestId>0)
            .Select(stop=>new StepQuestRequirement(stop.QuestId,stop.QuestPhase)).Distinct().ToList(),matching.Any(stop=>stop.QuestId==0));
        var requirements=previous?.Requirements.ToList()??[];
        var plain=AdviceFormat.DisplayText(text);
        foreach(var step in state.Plan.Steps.Where(step=>step.QuestId>0&&!string.IsNullOrWhiteSpace(step.Title)
            &&plain.Contains(step.Title,StringComparison.OrdinalIgnoreCase)))
            if(!requirements.Any(requirement=>requirement.QuestId==step.QuestId))requirements.Add(new(step.QuestId,step.Phase));
        var manual=false;
        var labels=Regex.Matches(text,@"\[([^\]\r\n]+)\]").Select(match=>match.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var assessed=QuestRows(state.AssessedSections.GetValueOrDefault("quests")).ToList();
        var quests=assessed.Concat(QuestRows(state.Sections.GetValueOrDefault("quests"))).DistinctBy(row=>row["id"]?.ToString()).ToList();
        foreach(var label in labels)
        {
            var pins=state.AdviceMapPins.Where(pin=>pin.Valid&&pin.NextStep&&pin.Geometry!="Path"
                &&string.Equals(pin.Name,label,StringComparison.OrdinalIgnoreCase)).ToList();
            if(pins.Count>0)
            {
                manual|=pins.Any(pin=>pin.QuestId is not >0);
                requirements.AddRange(pins.Where(pin=>pin.QuestId>0).Select(pin=>new StepQuestRequirement(pin.QuestId!.Value,pin.QuestPhase)));
                continue;
            }
            var known=quests.Where(row=>string.Equals(row["title"]?.ToString(),label,StringComparison.OrdinalIgnoreCase)).ToList();
            if(known.Count!=1||!int.TryParse(known[0]["id"]?.ToString(),out var questId)){manual=true;continue;}
            if(requirements.Any(requirement=>requirement.QuestId==questId))continue;
            // A newly observed acceptance can bind an older conditional pickup by its exact title.
            if(!assessed.Any(row=>row["id"]?.ToString()==questId.ToString()))requirements.Add(new(questId,"Pickup"));
            else
            {
                var phases=state.AdviceMapPins.Where(pin=>pin.NextStep&&pin.QuestId==questId).Select(pin=>pin.QuestPhase).Distinct().ToList();
                if(phases.Count==1)requirements.Add(new(questId,phases[0]));else manual=true;
            }
        }
        return new(number,requirements.Distinct().ToList(),manual||requirements.Count==0);
    }

    private static IEnumerable<JsonNode> QuestRows(ObservedSection? section) =>
        section is {Status:"available" or "partial",Data:{ } data}&&data["active"] is JsonArray active
            ?active.OfType<JsonObject>():[];
    private static bool Confirmed(CharacterState state,NextStepCheck check,StepQuestRequirement requirement)
    {
        bool Event(string kind)=>state.History.Any(entry=>entry.Event.Kind==kind && entry.Event.ObservedAt>=check.CreatedAt
            && entry.Event.Key==requirement.QuestId.ToString());
        if(requirement.Phase=="TurnIn")return Event("quest_turned_in");
        if(Event("quest_turned_in"))return true;
        if(requirement.Phase=="Pickup"&&Event("quest_accepted"))return true;
        var progress=state.History.Where(entry=>entry.Event.Key==requirement.QuestId.ToString()
            &&entry.Event.ObservedAt>=check.CreatedAt&&entry.Event.Kind is "quest_objectives_completed" or "quest_objectives_reopened")
            .OrderByDescending(entry=>entry.Event.ObservedAt).ThenByDescending(entry=>entry.Event.Sequence).FirstOrDefault();
        if(requirement.Phase=="Objective"&&progress is not null
            &&(state.Sections.GetValueOrDefault("quests")?.ObservedAt??0)<=progress.Event.ObservedAt)
            return progress.Event.Kind=="quest_objectives_completed"
                && !(state.Sections.GetValueOrDefault("quests") is { } log && log.ObservedAt == progress.Event.ObservedAt
                    && QuestRows(log).Any(row => row["id"]?.ToString() == requirement.QuestId.ToString() && QuestActions.Failed(row)));
        if(state.Sections.GetValueOrDefault("quests") is not {Status:"available" or "partial",Data:{ } data} section
            || section.ObservedAt<check.CreatedAt || data["active"] is not JsonArray active)return false;
        var quest=active.FirstOrDefault(row=>row?["id"]?.ToString()==requirement.QuestId.ToString());
        if(requirement.Phase=="Pickup")return quest is not null;
        return QuestActions.Ready(quest);
    }
    internal static bool PhaseConfirmed(CharacterState state,int questId,string phase,long since)
        =>Confirmed(state,new("",0,"",since,[]),new(questId,phase));
    public static CharacterState Refresh(CharacterState state,long now)
    {
        var current=Current(state,now);var keys=current.Select(entry=>entry.Key).ToHashSet();
        if (state.RequestedSteps.Any(step => current.Any(check => check.Key == step.Id && check.CompletedAt.HasValue)))
        {
            var remaining = state.RequestedSteps.Where(step => !current.Any(check => check.Key == step.Id && check.CompletedAt.HasValue)).ToList();
            return Refresh(state with { RequestedSteps = remaining, NextStepChecks = [..current, ..state.NextStepChecks.Where(entry => !keys.Contains(entry.Key))] }, now);
        }
        return state with{NextStepChecks=[..current,..state.NextStepChecks.Where(entry=>!keys.Contains(entry.Key)).TakeLast(100)]};
    }
    public static CharacterState Set(CharacterState state,string key,bool complete,long now)
    {
        var checks=Current(state,now);var index=checks.FindIndex(entry=>entry.Key==key);
        if(index<0)throw new ProtocolException("This checklist item belongs to a previous plan. Refresh the displayed next steps.");
        if(checks[index].CompletionSource=="Observed"&&!complete)throw new ProtocolException("Game-confirmed completion cannot be undone by changing the checklist.");
        if(checks[index].CompletionSource=="Observed")return Refresh(state,now);
        checks[index]=checks[index] with{CompletedAt=complete?now:null,CompletionSource=complete?"Manual":null};
        var keys=checks.Select(entry=>entry.Key).ToHashSet();
        if (state.RequestedSteps.Any(step => step.Id == key))
            return Refresh(state with { NextStepChecks = [..checks, ..state.NextStepChecks.Where(entry => !keys.Contains(entry.Key))] }, now);
        return ChecklistPlanning.ManualChange(state with{NextStepChecks=[..checks,..state.NextStepChecks.Where(entry=>!keys.Contains(entry.Key)).TakeLast(100)]},now);
    }
}
