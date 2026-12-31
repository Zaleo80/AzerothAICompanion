using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record ObjectiveStep(int QuestId,string Title,string Phase,int? MapId,string? PinId,string Action,
    string Reason,List<string> Combine);
public sealed record ObjectivePlan(List<ObjectiveStep> Steps,long UpdatedAt)
{
    public static ObjectivePlan Empty => new([],0);

    public IEnumerable<ObjectiveStep> NumberedSteps(CharacterState? state) =>
        state is { AssessedAt: > 0 } && NextStepChecklist.UsesLocalPlan(state)
            ? ObservedSteps(state).Take(MainAdvice.Limit(state))
            : Steps.Where(step => !QuestActions.IsRequirementOnly(step, state)).Take(MainAdvice.Limit(state));

    // Keep the existing objective order and player limits. An empty assessment
    // may expose local work only when its matching game marker is still usable.
    internal IEnumerable<ObjectiveStep> ObservedSteps(CharacterState state)
    {
        var markers = QuestMapLocations.UniqueMarkers(state);
        foreach (var step in Steps)
        {
            if (step.Phase is not ("Objective" or "TurnIn")
                || !markers.TryGetValue(new(step.QuestId, step.Phase), out var marker)
                || ObjectivePlanner.IsOpportunistic(state, step.QuestId)
                || ObjectivePlanner.IsSuggestedForAbandonment(state, step.QuestId)
                || QuestActions.IsRequirementOnly(step, state)) continue;
            yield return step with { MapId = marker.MapId, PinId = marker.Id };
        }
    }
}

/// <summary>Deterministic local objective selection. Never manufactures destinations or walkable paths.</summary>
public static class ObjectivePlanner
{
    public static bool IsOpportunistic(CharacterState state,int questId) =>
        state.OpportunisticQuestIds.Contains(questId) && !state.PreferredObjectiveOrder.Contains(questId);

    public static bool IsSuggestedForAbandonment(CharacterState state,int questId) =>
        state.SuggestedAbandonQuestIds.Contains(questId) && !state.PreferredObjectiveOrder.Contains(questId)
        && !state.OpportunisticQuestIds.Contains(questId);

    public static CharacterState ApplySelection(CharacterState state, Recommendation answer)
    {
        if(answer.Advice is not { } advice || !new[]{advice.NextSteps,advice.Quests,advice.Professions,advice.Gear, advice.Inventory}
            .Any(text=>!string.IsNullOrWhiteSpace(text))) return state;
        var primary=answer.PlannedQuestIds ?? state.PreferredObjectiveOrder;
        var opportunities=answer.OpportunisticQuestIds ?? state.OpportunisticQuestIds;
        var reviewed=!string.IsNullOrWhiteSpace(advice.Quests) && advice.Quests.Trim()!="[clear]"
            && answer.WebResearchPerformed && answer.Sources.Any(source=>
            Uri.TryCreate(source.Url,UriKind.Absolute,out var uri) && uri.Scheme is "https" or "http");
        var abandon=answer.AbandonQuestIds is {Count:0} || reviewed
            ? answer.AbandonQuestIds ?? state.SuggestedAbandonQuestIds : state.SuggestedAbandonQuestIds;
        return state with {PreferredObjectiveOrder=primary,
            OpportunisticQuestIds=opportunities.Where(id=>!primary.Contains(id)).ToList(),
            SuggestedAbandonQuestIds=abandon.Where(id=>!primary.Contains(id) && !opportunities.Contains(id)).ToList()};
    }

    public static CharacterState Refresh(CharacterState state,long now)
    {
        if(state.Sections.GetValueOrDefault("quests") is not {Status:"available" or "partial",Data:{ } data}
            || data["active"] is not JsonArray active) return state;
        // Clear a suggestion only after a complete log confirms removal. It never completes a quest.
        if(state.Sections["quests"].Status=="available" && state.SuggestedAbandonQuestIds.Count>0)
        {
            var retained=state.SuggestedAbandonQuestIds.Where(id=>active.Any(row=>
                row?["id"] is JsonValue value && value.TryGetValue<int>(out var observed) && observed==id)).ToList();
            if(!retained.SequenceEqual(state.SuggestedAbandonQuestIds)) state=state with {SuggestedAbandonQuestIds=retained};
        }
        var points=ResearchMapPins.ForPlan(state,now)
            .Concat(PlayerMapSnapshot.From(state).Points).Where(p=>p.Valid && MapRelevance.Includes(p,state)).ToList();
        var candidates=new List<(ObjectiveStep Step,MapPoi? Pin,bool Suitable)>();
        var grouped=state.Preferences.GroupMode=="Group" || state.Preferences.GroupMode=="Observed"
            && state.Sections.GetValueOrDefault("party") is {Status:"available" or "partial",Data:{ } party}
            && party["grouped"] is JsonValue groupedValue && groupedValue.TryGetValue<bool>(out var inGroup) && inGroup;
        var currentMap=state.Sections.GetValueOrDefault("zone")?.Data?["mapId"]?.ToString();
        foreach(var row in active)
        {
            if(row?["id"] is not JsonValue value || !value.TryGetValue<int>(out var id)) continue;
            var title=row["title"]?.ToString()??"Quest";
            var assessed=QuestDifficulty.Assess(points.FirstOrDefault(p=>p.QuestId==id)
                ?? new("quest:"+id,1,title,"Quest",0,0,"Quest log",QuestId:id),state);
            var playerLevel=state.Sections.GetValueOrDefault("character")?.Data?["level"]?.GetValue<int>();
            var selected=state.PreferredObjectiveOrder.Contains(id);
            // The provider determines an objective's role from context. Background progress must
            // not become a required local step solely because its quest is active or ready.
            if(QuestActions.Failed(row) || IsOpportunistic(state,id) || IsSuggestedForAbandonment(state,id)) continue;
            var groupCandidate=(grouped || selected && state.Preferences.GroupMode!="Solo") && assessed.RequiresGroup
                && assessed.Level is >0 && playerLevel is >0 && assessed.Level<=playerLevel+1;
            var challenge=state.Preferences.AllowChallenging && assessed.Difficulty==QuestDifficulty.Band.Challenging;
            if(!assessed.ReadyToTurnIn && (!assessed.GroupKnown || !groupCandidate && !challenge
                && assessed.Difficulty is not (QuestDifficulty.Band.Easy or QuestDifficulty.Band.Suitable))) continue;
            var phase=assessed.ReadyToTurnIn?"TurnIn":"Objective";
            var pin=points.FirstOrDefault(p=>p.QuestId==id && p.QuestPhase==phase);
            var map=pin?.MapId;
            var combine=map is null ? [] : points.Where(p=>p.MapId==map && p.QuestId is null
                && p.Category is "Mining" or "Herbalism" or "Trainer" or "Vendor")
                .Select(p=>p.Name).Distinct().Take(3).ToList();
            var step=new ObjectiveStep(id,title,phase,map,pin?.Id,
                phase=="TurnIn"?"Turn in "+title:groupCandidate?"Prepare a group for "+title:QuestActions.ObjectiveAction(row,title),
                pin is null?"Destination needs research":phase=="TurnIn"?"Objectives complete":groupCandidate?"Check group role and readiness":"Quest level fits; check actual enemies and readiness",combine);
            candidates.Add((step,pin,assessed.Difficulty==QuestDifficulty.Band.Suitable));
        }
        // Keep the explicit order. Group only eligible fallback stops, without tracking movement.
        var focus=state.Plan.Steps.FirstOrDefault();
        var areas=QuestAreas.Group(candidates.Where(c=>c.Pin is not null).Select(c=>c.Pin!).Distinct())
            .OrderByDescending(area=>area[0].MapId.ToString()==currentMap)
            .ThenByDescending(area=>area.Count)
            .ThenByDescending(area=>focus is not null && area.Any(p=>p.QuestId==focus.QuestId && p.QuestPhase==focus.Phase))
            .ThenByDescending(area=>area.Any(p=>p.QuestPhase=="TurnIn"))
            .ThenBy(area=>area.Min(p=>p.QuestId))
            .SelectMany((area,index)=>area.Select(p=>(Pin:p,Index:index)))
            .ToDictionary(item=>item.Pin,item=>item.Index);
        // Resolve eligibility before applying the limit, including on the first plan
        // after an empty assessment. An unlocated hand-in must not take the last slot.
        var localMarkers = state.AssessedAt > 0 && NextStepChecklist.CanUseLocalPlan(state)
            ? QuestMapLocations.UniqueMarkers(state) : null;
        var sorted=candidates.OrderByDescending(c => localMarkers?.ContainsKey(new(c.Step.QuestId, c.Step.Phase)) == true)
            .ThenBy(c=>
            {
                var index=state.PreferredObjectiveOrder.IndexOf(c.Step.QuestId);
                return index>=0 ? index : int.MaxValue;
            })
            .ThenBy(c=>c.Pin is null ? int.MaxValue : areas[c.Pin])
            .ThenByDescending(c=>c.Suitable)
            .ThenByDescending(c=>c.Step.QuestId==focus?.QuestId && c.Step.Phase==focus.Phase)
            .ThenBy(c=>c.Step.QuestId).ToList();
        // Item-only facts appear separately and do not consume numbered action slots.
        var limit = MainAdvice.Limit(state);
        var actions = 0;
        var requirements = 0;
        var steps = new List<ObjectiveStep>();
        foreach (var candidate in sorted)
        {
            if (QuestActions.IsRequirementOnly(candidate.Step, state))
            {
                if (++requirements > limit) continue;
            }
            else if (++actions > limit) continue;
            steps.Add(candidate.Step);
        }
        if(System.Text.Json.JsonSerializer.Serialize(steps,Protocol.Json)==System.Text.Json.JsonSerializer.Serialize(state.Plan.Steps,Protocol.Json)) return state;
        return state with {Plan=new(steps,now)};
    }
}
