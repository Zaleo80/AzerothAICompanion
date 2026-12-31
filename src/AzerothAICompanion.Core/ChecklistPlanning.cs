namespace AzerothAICompanion.Core;

/// <summary>Plan progress is a reason to look ahead, never a veto on unrelated gameplay changes.</summary>
public static class ChecklistPlanning
{
    public const string Question = "Extend the current journey around unfinished steps. Preserve their order when useful, account for pending changes and plan ahead toward the player's goals.";

    private static string? Window(CharacterState state, List<NextStepCheck> checks)
    {
        var times = checks.Where(c => c.CompletedAt.HasValue).Select(c => c.CompletedAt!.Value).Order().ToArray();
        if (times.Length == 0) return null;
        var left = checks.Count - times.Length;
        // A shrinking reserve relative to work already done. Fast progress can move the
        // window forward after the midpoint, but simultaneous confirmations give no rate.
        var span = times[^1] - times[0];
        var fast = span > 0 && left <= times.Length
            && span * left <= PriorityScheduling.MinimumRequestInterval * (times.Length - 1);
        if (left * left > times.Length && !fast) return null;
        var scope = NextStepChecklist.UsesLocalPlan(state)
            ? NavigationNetworks.Fingerprint(string.Join(":", checks.Select(check => check.Key)))
            : ProgressionItineraries.ConfirmationScope(state);
        return scope + (left == 0 ? ":finished" : ":extend");
    }

    public static bool LocalProgress(CharacterState state)
    {
        var events = SessionScheduling.Events(state);
        if (EquipmentProgress.Local(state,events)) return true;
        if (events.Count == 0 || events.Any(h => h.SessionId != state.SessionId || h.Event.Kind is not
            ("quest_accepted" or "quest_objectives_completed" or "quest_turned_in" or "quest_removed"))
            || state.AssessedAt <= 0 || PlayerObjectives.PlanChanged(state)
            || state.UncertainBatchId is not null || state.Strategy.PendingPresentation is not null) return false;
        var checks = NextStepChecklist.Current(state, state.ImportedAt);
        if (checks.Count == 0 || checks.All(c => c.CompletedAt.HasValue)) return false;
        foreach (var entry in events)
        {
            var change = entry.Event;
            if (change.Kind == "quest_removed" && !events.Any(h => h.Event.Kind == "quest_turned_in"
                && h.Event.Key == change.Key)) return false;
            var phase = change.Kind switch { "quest_accepted" => "Pickup", "quest_objectives_completed" => "Objective", _ => "TurnIn" };
            if (checks.Any(c => c.CompletedAt.HasValue && change.ObservedAt >= c.CreatedAt
                && c.Requirements.Any(r => r.Phase == phase && r.QuestId.ToString() == change.Key))) continue;
            // A confirmed component of a compound step or readiness for an already
            // planned turn-in does not complete the entire action.
            if (!checks.Any(c=>!c.ManualOnly && !c.CompletedAt.HasValue && change.ObservedAt>=c.CreatedAt
                && c.Requirements.Any(r=>r.QuestId.ToString()==change.Key
                    && (r.Phase==phase || phase=="Objective" && r.Phase=="TurnIn")
                    && NextStepChecklist.PhaseConfirmed(state,r.QuestId,phase,c.CreatedAt)))) return false;
        }
        return Window(state, checks) is not { } key || key == state.AssessedChecklistWindow;
    }

    public static string? DueWindow(CharacterState state, long now)
    {
        if (state.Strategy.PendingPresentation is not null) return null;
        var key = Window(state, NextStepChecklist.Current(state, now));
        return key == state.AssessedChecklistWindow ? null : key;
    }

    public static CharacterState ManualChange(CharacterState state, long now)
    {
        var key = DueWindow(state, now);
        return state with { ChecklistRefresh = key is null ? null : new(key, Question, now, now) };
    }

    public static bool Pending(CharacterState state, long now) =>
        state.ChecklistRefresh is { } ticket && ticket.Key == DueWindow(state, now);
}
