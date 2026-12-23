using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>Session markers carry observations. Dedicated bank alts review stock on login. Other characters can review the plan on reload.</summary>
internal static class SessionScheduling
{
    internal static List<HistoricalEvent> Events(CharacterState state)
    {
        var pending=state.PendingEvents;
        var latest=pending.LastOrDefault(h=>h.SessionId==state.SessionId && PriorityScheduling.IsCharacterLifecycle(h.Event.Kind));
        if (latest?.Event.Kind=="session_ended") return [];
        var login=pending.LastOrDefault(h=>h.SessionId==state.SessionId && h.Event.Kind=="session_loaded");
        if (state.Preferences.IsBankAlt)
            return latest?.Event is { Kind:"session_loaded", Key:"login" } ? [latest] : [];
        return pending.Where(h=>(PriorityScheduling.IsPriority(h.Event.Kind)
                || h.Event.Kind=="mailbox_opened" && state.Preferences.BankAlt?.HasBankAlt==true
                    && h.SessionId==state.SessionId)
            && (login is null || h.SessionId==state.SessionId && h.Event.Sequence>login.Event.Sequence)
            && (!PriorityScheduling.IsCharacterLifecycle(h.Event.Kind)
                || h.Event.Kind=="session_started" && h.SessionId==state.SessionId
                && h.Event.Sequence==state.ReloadReviewSequence)).ToList();
    }

    internal static bool HasWork(CharacterState state) => Events(state).Count>0;

    // Evaluate a reload once on import. Later polling, movement and bag changes
    // must not turn a previously quiet reload into an inference request.
    internal static CharacterState Observe(CharacterState state,List<HistoricalEvent> fresh)
    {
        var marker=fresh.Where(h=>PriorityScheduling.IsCharacterLifecycle(h.Event.Kind)).MaxBy(h=>h.Event.Sequence);
        if (marker is null) return state;
        var reset=state with {ReloadReviewSequence=null,PendingAutomaticRefresh=null};
        if (marker.Event.Kind!="session_started" || marker.Event.Key!="reload"
            || state.FailedAdviceBatchFingerprint is not null || state.UncertainBatchId is not null
            || PriorityScheduling.IsUnloadedSnapshot(state)) return reset;
        if (HasWork(reset) || !NeedsReview(reset)) return reset;
        return reset with {ReloadReviewSequence=marker.Event.Sequence};
    }

    private static bool NeedsReview(CharacterState state)
    {
        if (state.AssessedAt<=0 || state.AssessedSections.Count==0 || PlayerObjectives.PlanChanged(state)
            || ChecklistPlanning.DueWindow(state,state.ImportedAt) is not null) return true;
        var before=state.AssessedSections;
        var after=state.Sections;
        if (SqliteKnowledgeStore.ClientKey(state)!=SqliteKnowledgeStore.ClientKey(state with {Sections=before})) return true;
        if (before.GetValueOrDefault("character")?.Data is {} old && after.GetValueOrDefault("character")?.Data is {} current
            && new[]{"level","faction","classToken","specialization"}.Any(k=>current[k] is not null
                && !JsonNode.DeepEquals(old[k],current[k]))) return true;
        // Tooltip refreshes, wear and repairs can change the item payload without
        // changing equipment. Compare supported slot identities and variants only.
        if (after.GetValueOrDefault("equipment") is {Status:"available",Data:{} gear}
            && gear["slots"] is JsonArray slots
            && before.GetValueOrDefault("equipment")?.Data?["slots"] is JsonArray priorSlots)
        {
            foreach (var slot in slots.OfType<JsonObject>())
            {
                var oldSlot=priorSlots.OfType<JsonObject>()
                    .FirstOrDefault(s=>s["slot"]?.ToString()==slot["slot"]?.ToString());
                if (oldSlot is null) continue;
                if (slot["empty"]?.ToString()=="true" && oldSlot["itemId"] is not null
                    || slot["itemId"] is {} id && (id.ToString()!=oldSlot["itemId"]?.ToString()
                        || oldSlot["link"] is {} link && slot["link"] is {} next && link.ToString()!=next.ToString())) return true;
            }
        }
        foreach (var name in new[]{"quests","completedQuests","talents","legacy","spells"})
        {
            if (after.GetValueOrDefault(name) is not {Status:"available",Data:not null} value) continue;
            var prior=before.GetValueOrDefault(name);
            if (name=="quests" ? !ObservationComparison.NavigationQuestsEquivalent(prior,value)
                : !ObservationComparison.Equivalent(name,prior,value)) return true;
        }
        return false;
    }

    internal static bool AllowsTicket(CharacterState state,long createdAt)
    {
        var login=state.History.LastOrDefault(h=>h.SessionId==state.SessionId && h.Event.Kind=="session_loaded");
        return login is null || createdAt>login.Event.ObservedAt;
    }
}
