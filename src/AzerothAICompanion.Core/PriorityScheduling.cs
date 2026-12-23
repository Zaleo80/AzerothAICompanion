using System.Text.Json;

namespace AzerothAICompanion.Core;

/// <summary>A bounded one-way notice. It never substitutes for the corresponding validated context.</summary>
public sealed record PriorityEventNotice(int SchemaVersion, string Type, string CharacterId, string SessionId,
    long Sequence, string Kind, long EventAt, long ObservedAt, long ContextRevision)
{
    public static PriorityEventNotice Read(VisualContextPacket page, long now)
    {
        if (!page.Fresh(now) || page.IsDelta || page.PageCount != 1
            || VisualLocationPacket.Checksum(page.Payload) != page.TransferHash)
            throw new ProtocolException("Invalid priority event frame.");
        var value = JsonSerializer.Deserialize<PriorityEventNotice>(VisualContextCompression.Decode(page.Payload,page.Encoding), Protocol.Json)
            ?? throw new ProtocolException("Missing priority event notice.");
        if (value.SchemaVersion != 4 || value.Type != "event" || string.IsNullOrWhiteSpace(value.CharacterId)
            || value.CharacterId.Length > 200 || string.IsNullOrWhiteSpace(value.SessionId) || value.SessionId.Length > 200
            || value.Sequence <= 0 || value.ContextRevision <= 0 || value.EventAt <= 0 || value.EventAt > value.ObservedAt
            || value.ObservedAt != page.ObservedAt || VisualLocationPacket.HashCharacter(value.CharacterId) != page.CharacterHash
            || !PriorityScheduling.IsPriority(value.Kind)) throw new ProtocolException("Invalid priority event identity or revision.");
        return value;
    }
}

public static class PriorityScheduling
{
    public const string PendingContextStatus = "Waiting for complete context";
    public const string PendingContextExplanation = "Previously received changes still need matching complete character context. "
        + "This is a pending status, not a new game event. Keep WoW visible so context can finish arriving. "
        + "If it remains stuck, a manual UI reload saves a fresh character snapshot.";
    public const int SettleSeconds = 3, MaximumSettleSeconds = 15, QuestQuietSeconds = 15, MinimumRequestInterval = 30, RequestsPerHour = 20;
    // Only a genuinely new major event (or an independently authorized navigation ticket) changes this
    // identity. Imports, changed timestamps, movement and routine bag events cannot restart failed work.
    public static string BatchFingerprint(CharacterState state) =>
        state.ChecklistRefresh is { } ticket && !SessionScheduling.HasWork(state)
            && state.PendingAutomaticRefresh?.Question == ChecklistPlanning.Question
        ? NavigationNetworks.Fingerprint(state.CharacterId + ":checklist:" + ticket.Key)
        : NavigationNetworks.Fingerprint(JsonSerializer.Serialize(new
    {
        state.CharacterId,
        events = SessionScheduling.Events(state)
            .Select(entry => new { entry.SessionId, entry.Event.Sequence, entry.Event.Kind })
            .OrderBy(entry => entry.SessionId, StringComparer.Ordinal).ThenBy(entry => entry.Sequence),
        navigation = SessionScheduling.HasWork(state) ? null : state.NavigationRefresh
    }, Protocol.Json));
    // A login may reveal an interrupted assessment of an earlier logout. Retain the
    // events and the interrupted ID for the next real assessment, without replaying
    // that session boundary solely because fresh packets resumed.
    public static bool DeferredLogout(CharacterState state) =>
        state.UncertainBatchId is not null && state.DeferredLogoutFingerprint is {} deferred
        && state.ChecklistRefresh is null && state.NavigationRefresh is null && deferred == BatchFingerprint(state)
        && SqliteKnowledgeStore.ClientKey(state) is {} client
        && SqliteKnowledgeStore.ClientKey(state with {Sections=state.AssessedSections})==client;

    internal static bool SupersededLogout(CharacterState state)
    {
        if (DeferredLogout(state)) return true;
        if (state.UncertainBatchId is null || state.UncertainWorkKind != AdviceWorkKind.Advice
            || state.AssessedAt <= 0 || state.ChecklistRefresh is not null || state.NavigationRefresh is not null
            || state.Strategy.PendingPresentation is not null || string.IsNullOrWhiteSpace(state.Advice.NextSteps)
            || state.LastAutomaticAttemptAt <= state.AssessedAt || FailedBatchUnchanged(state)) return false;
        var events = state.PendingEvents.Where(h=>IsPriority(h.Event.Kind)).ToList();
        if (events.Count==0 || events.Any(h=>h.Event.Kind!="session_ended" || h.SessionId==state.SessionId)) return false;
        var lastEnd=events.Max(e=>e.Event.ObservedAt);
        if (!state.History.Any(h=>h.SessionId==state.SessionId && h.Event.Kind=="session_loaded"
                && h.Event.ObservedAt>lastEnd)
            || PlayerObjectives.PlanChanged(state)) return false;
        if (SqliteKnowledgeStore.ClientKey(state) is not {} client
            || SqliteKnowledgeStore.ClientKey(state with {Sections=state.AssessedSections})!=client) return false;
        foreach (var key in new[]{"quests","completedQuests","equipment","equipmentSets","talents","professions","spells","legacy"})
            if (!ObservationComparison.Equivalent(key,state.AssessedSections.GetValueOrDefault(key),state.Sections.GetValueOrDefault(key))) return false;
        var before=state.AssessedSections.GetValueOrDefault("character");
        var after=state.Sections.GetValueOrDefault("character");
        return before is {Status:"available",Data:not null} && after is {Status:"available",Data:not null}
            && new[]{"level","faction","classToken","specialization"}.All(k=>before.Data[k]?.ToString()==after.Data[k]?.ToString())
            && NextStepChecklist.Current(state,state.ImportedAt).Any(c=>c.CompletedAt is null);
    }

    public static bool FailedBatchUnchanged(CharacterState state) => state.FailedAdviceBatchFingerprint is { } failed
        && failed == BatchFingerprint(state);
    public static string FailedBatchMessage(CharacterState state) => state.UncertainBatchId is null
        ? "" : "Request paused · ChatGPT → Recovery";
    public static bool IsQuestLifecycle(string kind) => kind is "quest_accepted" or "quest_turned_in" or "quest_removed";
    public static bool IsQuestChange(string kind) => IsQuestLifecycle(kind)
        || kind is "quest_objectives_completed" or "quest_objectives_reopened";
    // Login marks the character as loaded without authorizing another assessment of saved context.
    public static bool IsCharacterLifecycle(string kind) => kind is "session_started" or "session_loaded" or "session_ended";

    // The disk snapshot cannot tell a logout from the first half of a reload.
    public static bool IsUnloadedSnapshot(CharacterState state) => state.History
        .Where(h => h.SessionId == state.SessionId && IsCharacterLifecycle(h.Event.Kind))
        .MaxBy(h => h.Event.Sequence)?.Event.Kind == "session_ended";

    // Wire priority controls delivery. SessionScheduling separately authorizes advice.
    public static bool IsPriority(string kind) => kind is "level_changed" or "equipment_changed"
        or "quest_accepted" or "quest_turned_in" or "quest_removed" or "quest_objectives_completed" or "quest_objectives_reopened"
        or "recipe_learned" or "spell_learned" or "specialization_changed" or "mount_acquired"
        or "professions_milestone" or "reputation_milestone" or "talent_points_earned" or "talent_points_available"
        or "talent_points_changed" or "legacy_points_earned" or "legacy_points_available" or "legacy_points_changed"
        or "legacy_challenge_completed" or "hearthstone_bind_changed" or "hearthstone_used"
        or "session_started" or "session_ended";

    public static bool ContextPending(CharacterState state) => state.QuestContextRevision > state.CollectorRevision
        || state.PriorityNotice is { } notice
        && (notice.SessionId != state.SessionId || state.CollectorRevision < notice.ContextRevision
            || !state.History.Any(h => h.SessionId == notice.SessionId && h.Event.Sequence == notice.Sequence && h.Event.Kind == notice.Kind));

    public static bool HasRecentContext(CharacterState state, long now) =>
        !IsUnloadedSnapshot(state) && now - state.ExportedAt <= 300;

    public static string QueueStatus(CharacterState state,long now)
    {
        if(!state.Preferences.LlmRequestsEnabled)return "AI requests disabled for this character";
        var profile=GoalPreferences.Effective(state);
        if(profile.Companion==CompanionMode.OnDemand)return "Advice awaiting manual update · ChatGPT → Update advice";
        if(GoalPreferences.Muted(profile,state,now))return "Companion muted";
        if(!HasRecentContext(state,now))return "Advice needs fresh character data · Check /ai status in WoW";
        return "";
    }

    public static string Status(CharacterState state, long now) => !state.Preferences.LlmRequestsEnabled ? "AI requests disabled for this character"
        : state.Preferences.NeedsOnboarding ? "Character setup pending"
        : ContextPending(state) ? PendingContextStatus
        : DeferredLogout(state) ? "Following current steps"
        : FailedBatchUnchanged(state) ? FailedBatchMessage(state)
        : state.UncertainBatchId is not null ? state.UncertainWorkKind == AdviceWorkKind.Navigation
            ? "Navigation research paused; recovery required" : "Advice paused; recovery required"
        : state.AutomaticAttempts.Count(at => at > now - 3600 && at <= now) >= RequestsPerHour ? "Automatic advice paused; hourly budget reached"
        : ChecklistPlanning.LocalProgress(state) ? "Following current steps"
        : SessionScheduling.HasWork(state) ? "Context ready; advice queued or updating"
        : state.PendingAutomaticRefresh?.Question == NavigationRequests.Question ? "Advice current; route research queued"
        : state.PendingAutomaticRefresh is not null ? "Context ready; advice queued"
        : "No pending advice changes";

    public static bool Ready(CharacterState state, long now)
    {
        if (IsUnloadedSnapshot(state) || FailedBatchUnchanged(state) || ContextPending(state) || state.AutomaticAttempts.Count(at => at > now - 3600 && at <= now) >= RequestsPerHour) return false;
        var priority = SessionScheduling.Events(state);
        if (state.Preferences.IsBankAlt && priority.Count==0) return false;
        var navigation = priority.Count == 0 && state.NavigationRefresh is not null
            && state.PendingAutomaticRefresh?.Question == NavigationRequests.Question;
        if (!state.Preferences.IsBankAlt && ChecklistPlanning.LocalProgress(state)) return false;
        if (priority.Count==0 && !SessionScheduling.AllowsTicket(state,navigation
            ? state.NavigationRefresh!.CreatedAt : state.ChecklistRefresh?.FirstPendingAt ?? 0)) return false;
        if (priority.Count == 0 && !navigation && !(state.PendingAutomaticRefresh?.Question == ChecklistPlanning.Question
            && ChecklistPlanning.Pending(state, now))) return false;
        if (state.ChecklistRefresh is { } ticket && now - ticket.LastPendingAt < QuestQuietSeconds
            && (priority.Count == 0 && !navigation || priority.Count > 0 && priority.All(h => IsQuestChange(h.Event.Kind)))) return false;
        if (priority.Count>1 && priority.All(e=>e.Event.Kind=="equipment_changed")
            && now-priority.Max(e=>e.ReceivedAt>0 ? e.ReceivedAt : state.LastPendingAt ?? now)<QuestQuietSeconds)
            return false;
        var quests = priority.Where(h => IsQuestChange(h.Event.Kind) || IsCharacterLifecycle(h.Event.Kind)).ToList();
        if (quests.Count > 0 && now - quests.Max(h => h.ReceivedAt > 0 ? h.ReceivedAt : state.LastPendingAt ?? now) < QuestQuietSeconds)
            return false; // Continuous hub interactions never force a request in the middle of the burst.
        var first = priority.Count > 0 ? priority.Min(h => h.ReceivedAt > 0 ? h.ReceivedAt : state.FirstPendingAt ?? now)
            : state.PendingAutomaticRefresh!.FirstPendingAt;
        var last = priority.Count > 0 ? priority.Max(h => h.ReceivedAt > 0 ? h.ReceivedAt : state.LastPendingAt ?? now)
            : state.PendingAutomaticRefresh!.LastPendingAt;
        return now - state.LastAutomaticAttemptAt >= MinimumRequestInterval
            && (now - last >= SettleSeconds || now - first >= MaximumSettleSeconds);
    }
}
