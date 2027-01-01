using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

[JsonConverter(typeof(JsonStringEnumConverter<ObjectiveStatus>))]
public enum ObjectiveStatus { Proposed, Accepted, Active, Blocked, Paused, Completed, Abandoned }

public sealed record ObjectiveSource(string Kind, string ReferenceId, string OriginalText, long RecordedAt)
{
    public string SourceQuote { get; init; } = "";
}
public sealed record ObjectiveCriterion(string Id, string Description, string Kind = "Manual", int QuestId = 0, string Phase = "")
{
    public string Target { get; init; } = "";
    public long Minimum { get; init; } = 1;
}
public sealed record ObjectiveEvidence(string CriterionId, string ClientKey, string SessionId, long ObservedAt,
    string SourceId, string ContentHash)
{
    public NetworkProof? Network { get; init; }
}
public sealed record ArchivedObjectiveEvidence(ObjectiveCriterion Criterion, ObjectiveEvidence Evidence);
public sealed record ObjectiveDefinition(string Title, string Description = "", string ParentId = "",
    List<string>? Dependencies = null, List<ObjectiveCriterion>? Criteria = null, int Priority = 0,
    List<string>? Constraints = null, string Scope = "character", string Category = "General")
{
    public bool Mandatory { get; init; }
    public string Timing { get; init; } = "Both";
    public string Role { get; init; } = "";
    public string Investment { get; init; } = "Unspecified";
    public string Journey { get; init; } = "Character";
    public ActivityPlan? Activity { get; init; }
    public bool PartialCatalogue { get; init; }
    public long ExpectedCopper { get; init; }
    public int CostEveryDays { get; init; }
    public bool Maintain { get; init; }
    public int RepeatHours { get; init; }
}
public sealed record PlayerObjective(string Id, string CharacterId, ObjectiveDefinition Definition, ObjectiveSource Source,
    ObjectiveStatus Status, long CreatedAt, long UpdatedAt)
{
    public long Revision { get; init; } = 1;
    public long AcceptedAt { get; init; }
    public long CompletedAt { get; init; }
    public long? ResetAt { get; init; }
    public int? CompletedLevelCap { get; init; }
    public List<CompletedCycle> Cycles { get; init; } = [];
    public string CompletionSource { get; init; } = "";
    public string BlockingReason { get; init; } = "";
    public string BlockKind { get; init; } = "";
    public string SessionId { get; init; } = "";
    public long ExpiresAt { get; init; }
    public string CriteriaClientKey { get; init; } = "";
    public string CurrentSourceReferenceId { get; init; } = "";
    public bool FollowsSource { get; init; } = true;
    public string TrackedGoalTitle { get; init; } = "";
    public List<ObjectiveEvidence> Evidence { get; init; } = [];
    public List<ArchivedObjectiveEvidence> ArchivedEvidence { get; init; } = [];
}
public sealed record ObjectiveJournalEntry(string ObjectiveId, string Action, long RecordedAt, string Reason,
    ObjectiveStatus Status, ObjectiveDefinition Definition);
public sealed record ObjectiveLedger
{
    public int SchemaVersion { get; init; } = 1;
    public long Revision { get; init; }
    public List<PlayerObjective> Items { get; init; } = [];
    public List<ObjectiveJournalEntry> RecentChanges { get; init; } = [];
}
public sealed record ObjectiveCommand(string Action, string ObjectiveId, ObjectiveDefinition? Definition = null, string Reason = "");
public sealed record ObjectiveProgress(int SatisfiedCriteria, int Criteria, int CompletedChildren, int Children, bool Qualitative);

/// <summary>Character-owned intentions and their lifecycle. No request, gameplay action or memory mutation is performed here.</summary>
public static class PlayerObjectives
{
    public const int Capacity = 256;
    private static bool Open(PlayerObjective objective) => objective.Status is not (ObjectiveStatus.Completed or ObjectiveStatus.Abandoned);
    private static IEnumerable<string> Dependencies(PlayerObjective objective) => objective.Definition.Dependencies ?? [];
    private static IEnumerable<ObjectiveCriterion> Criteria(PlayerObjective objective) => objective.Definition.Criteria ?? [];
    public static string SourceReference(PlayerObjective objective) => objective.CurrentSourceReferenceId.Length > 0
        ? objective.CurrentSourceReferenceId : objective.Source.ReferenceId;
    public static bool InScope(PlayerObjective objective, CharacterState state, long now) => objective.CharacterId == state.CharacterId
        && (objective.Definition.Scope == "character" || objective.SessionId == state.SessionId && objective.ExpiresAt > now
            && !state.History.Any(entry => entry.SessionId == objective.SessionId && entry.Event.Kind == "session_ended"
                && entry.Event.ObservedAt >= objective.CreatedAt));

    public static string EditToken(CharacterState state) => NavigationNetworks.Fingerprint(JsonSerializer.Serialize(
        new { state.CharacterId, state.SessionId, state.Objectives, Memory = PlayerMemory.Fingerprint(state) }, Protocol.Json));

    public static void Validate(CharacterState state)
    {
        var ledger = state.Objectives;
        if (ledger is null || ledger.SchemaVersion != 1 || ledger.Revision < 0 || ledger.Items is null
            || ledger.Items.Count > Capacity || ledger.RecentChanges is null || ledger.RecentChanges.Count > 256)
            throw new ProtocolException("Invalid objective ledger.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var objective in ledger.Items)
        {
            if (objective is null || objective.Id is null || !Regex.IsMatch(objective.Id, @"^objective:[a-zA-Z0-9-]{1,80}$")
                || !ids.Add(objective.Id) || objective.CharacterId != state.CharacterId || objective.Definition is null
                || objective.Source is null || objective.Source.Kind is not ("Player" or "PlayerMemory" or "Onboarding")
                || objective.Source.ReferenceId is null || objective.Source.ReferenceId.Length > 200
                || objective.Source.OriginalText is not { Length: > 0 and <= 8000 } || objective.Source.RecordedAt < 0
                || objective.Source.SourceQuote is null || objective.Source.SourceQuote.Length > 4000
                || objective.Source.SourceQuote.Length > 0 && !objective.Source.OriginalText.Contains(objective.Source.SourceQuote, StringComparison.Ordinal)
                || !Enum.IsDefined(objective.Status) || objective.Revision < 1 || objective.CreatedAt < 0 || objective.UpdatedAt < objective.CreatedAt
                || objective.AcceptedAt < 0 || objective.CompletedAt < 0 || objective.BlockingReason is null || objective.BlockingReason.Length > 2000
                || objective.BlockKind is not ("" or "Dependencies" or "Player" or "Source" or "Session")
                || objective.CompletionSource is not ("" or "Manual" or "Observed") || objective.CriteriaClientKey is null
                || objective.CriteriaClientKey.Length > 150 || objective.SessionId is null || objective.SessionId.Length > 200
                || objective.CurrentSourceReferenceId is null || objective.CurrentSourceReferenceId.Length > 200
                || objective.TrackedGoalTitle is null || objective.TrackedGoalTitle.Length > 200
                || objective.Definition.Scope == "session" && (objective.SessionId.Length == 0 || objective.ExpiresAt <= objective.CreatedAt)
                || objective.Definition.Scope == "character" && (objective.ExpiresAt != 0 || objective.SessionId.Length != 0)
                || objective.Status == ObjectiveStatus.Completed && (objective.CompletedAt <= 0 || objective.CompletionSource.Length == 0)
                || objective.Evidence is null || objective.Evidence.Count > 16 || objective.ArchivedEvidence is null
                || objective.ArchivedEvidence.Count > 256)
                throw new ProtocolException("Invalid objective identity, ownership, lifecycle or provenance.");
            ValidateDefinition(objective.Definition);
            if (objective.Cycles is null || objective.Cycles.Any(c => c is null || c.CompletedAt <= 0 ||
                c.Source is not ("Manual" or "Observed") || c.Evidence is null || c.Definition is null))
                throw new ProtocolException("Invalid progression history.");
            if (objective.ArchivedEvidence.Any(entry => entry is null || entry.Criterion is null || entry.Evidence is null
                || entry.Criterion.Id != entry.Evidence.CriterionId || entry.Evidence.ObservedAt <= 0
                || entry.Evidence.ContentHash is not { Length: 64 } || string.IsNullOrWhiteSpace(entry.Evidence.ClientKey)
                || string.IsNullOrWhiteSpace(entry.Evidence.SessionId) || string.IsNullOrWhiteSpace(entry.Evidence.SourceId)))
                throw new ProtocolException("Invalid archived objective evidence.");
            var criteria = Criteria(objective).ToDictionary(criterion => criterion.Id, StringComparer.Ordinal);
            if (objective.Evidence.Any(proof => proof is null || !criteria.ContainsKey(proof.CriterionId)
                || criteria[proof.CriterionId].Kind == "Manual" || proof.ObservedAt < objective.AcceptedAt
                || proof.ClientKey != objective.CriteriaClientKey || string.IsNullOrWhiteSpace(proof.SessionId)
                || proof.SourceId is not { Length: > 0 and <= 300 } || proof.ContentHash is not { Length: 64 })
                || objective.Evidence.Select(proof => proof.CriterionId).Distinct(StringComparer.Ordinal).Count() != objective.Evidence.Count)
                throw new ProtocolException("Invalid objective completion evidence.");
        }
        var indexed = ledger.Items.ToDictionary(objective => objective.Id, StringComparer.Ordinal);
        foreach (var objective in ledger.Items)
            if (objective.Definition.ParentId.Length > 0 && !indexed.ContainsKey(objective.Definition.ParentId)
                || Dependencies(objective).Any(id => !indexed.ContainsKey(id)))
                throw new ProtocolException("Objective parents and dependencies must belong to this character.");
        var visiting = new HashSet<string>(); var visited = new HashSet<string>();
        void Visit(string id)
        {
            if (visited.Contains(id)) return;
            if (!visiting.Add(id)) throw new ProtocolException("Objective hierarchy and prerequisites contain a cycle.");
            // A parent's completion depends on its children, in addition to its explicit prerequisites.
            foreach (var next in Dependencies(indexed[id]).Concat(ledger.Items.Where(item => item.Definition.ParentId == id).Select(item => item.Id))) Visit(next);
            visiting.Remove(id); visited.Add(id);
        }
        foreach (var id in ids) Visit(id);
        foreach (var entry in ledger.RecentChanges)
        {
            if (entry is null || !ids.Contains(entry.ObjectiveId) || entry.RecordedAt <= 0 || !Enum.IsDefined(entry.Status)
                || string.IsNullOrWhiteSpace(entry.Action) || entry.Action.Length > 100 || entry.Reason is null || entry.Reason.Length > 2000 || entry.Definition is null)
                throw new ProtocolException("Invalid objective change history.");
            ValidateDefinition(entry.Definition);
        }
        if (ledger.Items.Where(item => SourceReference(item).Length > 0).GroupBy(SourceReference).Any(group => group.Count() > 1))
            throw new ProtocolException("A stated goal already has an objective. Edit that objective instead.");
    }

    public static void ValidateDefinition(ObjectiveDefinition definition)
    {
        ActivityReview.Validate(definition);
        if (!ProgressionOverview.Journeys.Contains(definition.Journey) || definition.ExpectedCopper is < 0 or > 1_000_000_000_000 || definition.CostEveryDays is < 0 or > 3650
            || definition.CostEveryDays > 0 && definition.ExpectedCopper == 0
            || definition.Role is null || definition.Role.Length > 100 || !DevelopmentReview.Investments.Contains(definition.Investment)
            || definition.Timing is not ("Both" or "EndGame" or "Levelling")
            || definition.RepeatHours is < 0 or > 8760
            || definition.Maintain && (definition.RepeatHours != 0 || definition.Criteria is not { Count: > 0 }
                || definition.Criteria.Any(c => c is null || c.Kind is not ("Gold" or "FreeSlots" or "CarriedItem" or "CraftStock" or "Durability" or "ReputationStanding" or "SlotItem" or "SlotLevel" or "SlotEnchant" or "EquipmentSet")))
            || definition.Title is null || string.IsNullOrWhiteSpace(definition.Title) || definition.Title.Length > 200
            || definition.Description is null || definition.Description.Length > 4000 || definition.ParentId is null || definition.ParentId.Length > 100
            || definition.Scope is not ("character" or "session") || definition.Priority is < 0 or > 100
            || string.IsNullOrWhiteSpace(definition.Category) || definition.Category.Length > 100
            || definition.Dependencies?.Count > 32 || (definition.Dependencies ?? []).Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 100)
            || (definition.Dependencies ?? []).Distinct(StringComparer.Ordinal).Count() != (definition.Dependencies?.Count ?? 0)
            || definition.Criteria?.Count > 16 || (definition.Criteria ?? []).Any(criterion => criterion is null
                || criterion.Id is null || !Regex.IsMatch(criterion.Id, @"^[a-zA-Z0-9-]{1,80}$")
                || string.IsNullOrWhiteSpace(criterion.Description) || criterion.Description.Length > 1000
                || !ProgressionEvidence.Valid(criterion)
                || criterion.Kind == "QuestPhase" && (criterion.QuestId <= 0 || criterion.Phase is not ("Pickup" or "Objective" or "TurnIn"))
                || criterion.Phase is null || criterion.Kind == "Manual" && (criterion.QuestId != 0 || criterion.Phase.Length != 0))
            || (definition.Criteria ?? []).Select(criterion => criterion.Id).Distinct(StringComparer.Ordinal).Count() != (definition.Criteria?.Count ?? 0)
            || definition.Constraints?.Count > 16 || (definition.Constraints ?? []).Any(text => string.IsNullOrWhiteSpace(text) || text.Length > 1000))
            throw new ProtocolException("Invalid objective title, scope, priorities, prerequisites, constraints or criteria.");
    }

    // Migration creates proposals from explicit goal sources only, preserving unknown original dates.
    // It never parses mixed notes, accepts ambitions or assigns a gameplay strategy.
    public static CharacterState Reconcile(CharacterState state, long now)
    {
        Validate(state);
        if (state.CharacterId == ObservationEngine.GeneralChat) return state;
        var sources = StrategicPlanning.StatedIntentions(state, now).Where(source => source.Scope == "goal").ToDictionary(source => source.Id);
        var items = state.Objectives.Items.ToList(); var changed = false;
        var weightedProfile = GoalPreferences.Effective(state);
        foreach (var source in sources.Values)
        {
            var linked = items.FindIndex(item => SourceReference(item) == source.Id);
            if (linked >= 0)
            {
                var previous = items[linked]; var goal = weightedProfile.Goals.FirstOrDefault(value => "weighted:" + value.Id == source.Id);
                // Follow phase edits only for the generated cap criterion. Preserve custom criteria.
                if (goal is not null && Open(previous) && previous.FollowsSource && previous.Evidence.Count == 0
                    && (goal.Timing == "ReachCap" && !Criteria(previous).Any()
                        || goal.Timing != "ReachCap" && previous.Definition.Criteria is [{ Id: "cap", Kind: "MaximumLevel" }]))
                {
                    previous = previous with
                    {
                        Definition = previous.Definition with { Criteria = goal.Timing == "ReachCap"
                            ? [new("cap", "Reach maximum character level", "MaximumLevel")] : null },
                        UpdatedAt = Math.Max(now, previous.UpdatedAt), Revision = previous.Revision + 1
                    };
                    items[linked] = previous;
                    changed = true;
                }
                if (goal is not null && Open(previous) && previous.TrackedGoalTitle.Length > 0 && goal.Title != previous.TrackedGoalTitle)
                {
                    items[linked] = previous with { TrackedGoalTitle = goal.Title, Definition = previous.Definition.Title == previous.TrackedGoalTitle
                        ? previous.Definition with { Title = goal.Title } : previous.Definition, UpdatedAt = Math.Max(now, previous.UpdatedAt), Revision = previous.Revision + 1 };
                    changed = true;
                }
                continue;
            }
            // A second goal can explicitly share an existing character objective. Keep a
            // single evidence ledger and leave the owning definition and its source intact.
            if (weightedProfile.Goals.Any(g => "weighted:" + g.Id == source.Id && g.ObjectiveId.Length > 0 &&
                items.Any(o => o.Id == g.ObjectiveId && o.CharacterId == state.CharacterId && o.Definition.Scope == "character"))) continue;
            if (items.Count >= Capacity) continue;
            var id = "objective:" + NavigationNetworks.Fingerprint(state.CharacterId + ":" + source.Id)[..32].ToLowerInvariant();
            var title = Regex.Replace(source.Text, @"\s+", " ").Trim();
            if (title.Length > 200) title = title[..197] + "...";
            var memory = state.PlayerMemory.FirstOrDefault(entry => entry.Id == source.Id);
            var profile = GoalPreferences.Effective(state);
            var weighted = profile.Goals.FirstOrDefault(goal => "weighted:" + goal.Id == source.Id);
            var suggestion = profile.Suggestions.FirstOrDefault(value => value.Id == weighted?.Id);
            var detail = suggestion?.Description is { Length: > 0 } description ? description : weighted?.OriginalText is { Length: > 0 } original ? original : source.Text;
            var definition = new ObjectiveDefinition(weighted?.Title ?? title, detail.Length > 4000 ? detail[..4000] : detail)
                { Mandatory = suggestion?.Kind == "MandatoryObjective",
                    Criteria = weighted?.Timing == "ReachCap" ? [new("cap", "Reach maximum character level", "MaximumLevel")] : null };
            items.Add(new(id, state.CharacterId, definition,
                new ObjectiveSource(source.Id.StartsWith("profile:", StringComparison.Ordinal) ? "Onboarding" : "PlayerMemory", source.Id,
                    memory?.SourceText ?? source.Text, source.CreatedAt) { SourceQuote = memory?.SourceQuote ?? "" },
                ObjectiveStatus.Proposed, source.CreatedAt, source.CreatedAt) { TrackedGoalTitle = weighted?.Title ?? "" }); changed = true;
        }
        var indexed = items.ToDictionary(item => item.Id);
        foreach (var original in items.ToArray())
        {
            var objective = original;
            if (!Open(objective)) continue;
            if (!InScope(objective, state, now) && objective.BlockKind != "Session")
                objective = objective with { Status = ObjectiveStatus.Paused, BlockKind = "Session", BlockingReason = "This session objective has expired or its session ended." };
            else if (objective.FollowsSource && SourceReference(objective).Length > 0 && !sources.ContainsKey(SourceReference(objective))
                && objective.BlockKind != "Source")
                objective = objective with { Status = objective.Status == ObjectiveStatus.Proposed ? ObjectiveStatus.Abandoned : ObjectiveStatus.Paused,
                    BlockKind = "Source", BlockingReason = "The original goal was superseded or retired. Review this definition before explicitly resuming it as your chosen objective." };
            else if (objective.Status is ObjectiveStatus.Accepted or ObjectiveStatus.Active
                || objective.Status == ObjectiveStatus.Blocked && objective.BlockKind == "Dependencies")
            {
                var waiting = Dependencies(objective).Select(id => indexed[id]).Where(item => item.Status != ObjectiveStatus.Completed).ToList();
                objective = objective with { Status = waiting.Count == 0 ? ObjectiveStatus.Active : ObjectiveStatus.Blocked,
                    BlockKind = waiting.Count == 0 ? "" : "Dependencies", BlockingReason = waiting.Count == 0 ? "" : "Waiting for: " + string.Join(", ", waiting.Take(6).Select(item => item.Definition.Title))
                        + (waiting.Count > 6 ? " and " + (waiting.Count - 6) + " more prerequisites." : "") };
            }
            if (objective.Status != original.Status || objective.BlockKind != original.BlockKind || objective.BlockingReason != original.BlockingReason)
            {
                objective = objective with { UpdatedAt = Math.Max(now, original.UpdatedAt), Revision = original.Revision + 1 };
                items[items.FindIndex(item => item.Id == objective.Id)] = objective; indexed[objective.Id] = objective; changed = true;
            }
        }
        return changed ? state with { Objectives = state.Objectives with { Revision = state.Objectives.Revision + 1, Items = items } } : state;
    }

    public static CharacterState Apply(CharacterState state, ObjectiveCommand command, long now)
    {
        state = Reconcile(state, now);
        if (state.CharacterId == ObservationEngine.GeneralChat || now <= 0 || command is null || command.Reason is null || command.Reason.Length > 2000)
            throw new ProtocolException("Select a character and provide a valid objective change.");
        var items = state.Objectives.Items.ToList(); var index = items.FindIndex(item => item.Id == command.ObjectiveId);
        PlayerObjective objective;
        if (command.Action == "Create")
        {
            if (index >= 0 || items.Count >= Capacity || command.Definition is null) throw new ProtocolException("The objective cannot be added.");
            ValidateDefinition(command.Definition);
            objective = new(command.ObjectiveId, state.CharacterId, Copy(command.Definition),
                new("Player", "", command.Definition.Title + (command.Definition.Description.Length > 0 ? "\n" + command.Definition.Description : ""), now), ObjectiveStatus.Proposed, now, now)
            { SessionId = command.Definition.Scope == "session" ? state.SessionId : "", ExpiresAt = command.Definition.Scope == "session" ? now + PlayerMemory.MaximumSessionSeconds : 0 };
            items.Add(objective); index = items.Count - 1;
        }
        else
        {
            if (index < 0) throw new ProtocolException("This objective does not belong to the selected character.");
            objective = items[index];
            if (!Open(objective) && !(command.Action == "Reopen" && objective.Status == ObjectiveStatus.Completed)) throw new ProtocolException("Completed or abandoned objectives are retained as history. Add a new objective for new work.");
            var status = objective.Status;
            switch (command.Action)
            {
                case "Edit" when command.Definition is not null:
                    ValidateDefinition(command.Definition);
                    if (command.Definition.Scope != objective.Definition.Scope) throw new ProtocolException("An objective's scope is fixed; create a separate session objective instead.");
                    objective = objective with { Definition = Copy(command.Definition) };
                    // Criteria changes require fresh evidence; title/priority/hierarchy edits retain original proof.
                    if (JsonSerializer.Serialize(objective.Definition.Criteria, Protocol.Json) != JsonSerializer.Serialize(items[index].Definition.Criteria, Protocol.Json))
                    {
                        var archived = objective.ArchivedEvidence.Concat(objective.Evidence.Select(proof =>
                            new ArchivedObjectiveEvidence(Criteria(items[index]).Single(criterion => criterion.Id == proof.CriterionId), proof))).ToList();
                        if (archived.Count > 256) throw new ProtocolException("This objective's evidence history is full. Create a new objective for new criteria.");
                        objective = objective with { Evidence = [], ArchivedEvidence = archived,
                            AcceptedAt = objective.AcceptedAt == 0 ? 0 : now, CriteriaClientKey = SqliteKnowledgeStore.ClientKey(state) ?? "" };
                    }
                    break;
                case "Reopen" when status == ObjectiveStatus.Completed && InScope(objective, state, now):
                    objective = ProgressionEvidence.Reopen(objective, SqliteKnowledgeStore.ClientKey(state) ?? "", now);
                    break;
                case "Accept" when status == ObjectiveStatus.Proposed:
                    objective = objective with { Status = ObjectiveStatus.Accepted, AcceptedAt = now, CriteriaClientKey = SqliteKnowledgeStore.ClientKey(state) ?? "" }; break;
                case "Pause" when status is ObjectiveStatus.Accepted or ObjectiveStatus.Active or ObjectiveStatus.Blocked:
                    objective = objective with { Status = ObjectiveStatus.Paused, BlockingReason = command.Reason, BlockKind = "Player" }; break;
                case "Resume" when status is ObjectiveStatus.Paused or ObjectiveStatus.Blocked:
                    if (!InScope(objective, state, now)) throw new ProtocolException("This session objective has expired. Create a new session objective for a new intention.");
                    objective = objective with { Status = ObjectiveStatus.Accepted, BlockingReason = "", BlockKind = "",
                        FollowsSource = objective.BlockKind == "Source" ? false : objective.FollowsSource }; break;
                case "Block" when status == ObjectiveStatus.Active && !string.IsNullOrWhiteSpace(command.Reason):
                    objective = objective with { Status = ObjectiveStatus.Blocked, BlockingReason = command.Reason, BlockKind = "Player" }; break;
                case "Complete" when status == ObjectiveStatus.Active:
                    if (items.Any(item => item.Definition.ParentId == objective.Id && item.Status is not (ObjectiveStatus.Completed or ObjectiveStatus.Abandoned)))
                        throw new ProtocolException("Complete the child objectives before completing this parent.");
                    objective = objective with { Status = ObjectiveStatus.Completed, CompletedAt = now, ResetAt = ActivityReview.NextReset(state, objective, now), CompletionSource = "Manual", BlockingReason = "", BlockKind = "",
                        CompletedLevelCap = Criteria(objective).Any(c => c.Kind == "MaximumLevel") ? GameplayProgression.Context(state).MaximumLevel : null }; break;
                case "Abandon": objective = objective with { Status = ObjectiveStatus.Abandoned, BlockingReason = command.Reason, BlockKind = "" }; break;
                default: throw new ProtocolException("This objective lifecycle transition is not permitted.");
            }
            objective = objective with { Revision = objective.Revision + 1, UpdatedAt = Math.Max(now, objective.UpdatedAt) };
            items[index] = objective;
        }
        var updated = state with { Objectives = state.Objectives with { Revision = state.Objectives.Revision + 1, Items = items,
            RecentChanges = [.. state.Objectives.RecentChanges.Append(new(objective.Id, command.Action, now, command.Reason, objective.Status, objective.Definition)).TakeLast(256)] },
            ProviderResponseId = null, RequestsSinceRefresh = 0 };
        Validate(updated);
        return Reconcile(updated, now);
    }

    private static ObjectiveDefinition Copy(ObjectiveDefinition definition) => definition with
    { Dependencies = definition.Dependencies?.ToList(), Criteria = definition.Criteria?.ToList(), Constraints = definition.Constraints?.ToList() };

    // Saving a different prose field versions the whole onboarding profile. Rebind an unchanged
    // effective goal to that new reference without replacing its objective or renewing its source.
    // Only follow confirmed changes to the profile-derived description. Preserve independent edits
    // and the original source, criteria, evidence and lifecycle of the accepted objective.
    internal static CharacterState RefreshGoalDescriptions(CharacterState before, CharacterState after, long now)
    {
        var oldProfile = GoalPreferences.Effective(before);
        var newProfile = GoalPreferences.Effective(after);
        if (!newProfile.StructuredSelectionConfirmed) return after;
        var items = after.Objectives.Items.ToList();
        var changed = false;
        foreach (var goal in newProfile.Goals.Where(g => !g.Rejected))
        {
            var old = oldProfile.Goals.FirstOrDefault(g => g.Id == goal.Id && !g.Rejected);
            if (old is null) continue;
            var index = items.FindIndex(item => Open(item) && item.FollowsSource && SourceReference(item) == "weighted:" + goal.Id);
            if (index < 0) continue;
            var item = items[index];
            var previous = oldProfile.Suggestions.FirstOrDefault(s => s.Id == goal.Id)?.Description;
            var current = newProfile.Suggestions.FirstOrDefault(s => s.Id == goal.Id)?.Description;
            if (string.IsNullOrWhiteSpace(current) || current == previous || current == item.Definition.Description
                || (item.Definition.Description != previous && item.Definition.Description != old.OriginalText)) continue;
            items[index] = item with { Definition = item.Definition with { Description = current },
                UpdatedAt = Math.Max(now, item.UpdatedAt), Revision = item.Revision + 1 };
            changed = true;
        }
        return changed ? after with { Objectives = after.Objectives with { Items = items, Revision = after.Objectives.Revision + 1 } } : after;
    }

    public static CharacterState RebindUnchangedProfileGoal(CharacterState before, CharacterState after, long now)
    {
        PlanningIntention? ProfileGoal(CharacterState state) => StrategicPlanning.StatedIntentions(state, now)
            .FirstOrDefault(intention => intention.Scope == "goal" && (intention.Id.StartsWith("profile:", StringComparison.Ordinal)
                || state.PlayerMemory.Any(entry => entry.Id == intention.Id && entry.ProfileField == "goals")));
        var oldGoal = ProfileGoal(before); var newGoal = ProfileGoal(after);
        if (oldGoal is null || newGoal is null || oldGoal.Id == newGoal.Id || oldGoal.Text != newGoal.Text) return after;
        var items = after.Objectives.Items.Select(objective => SourceReference(objective) == oldGoal.Id
            ? objective with { CurrentSourceReferenceId = newGoal.Id } : objective).ToList();
        // This is a source alias, not a new intention, lifecycle change or progress observation.
        return after with { Objectives = after.Objectives with { Items = items } };
    }

    public static ObjectiveProgress Progress(CharacterState state, PlayerObjective objective) => new(
        objective.Evidence.Count, Criteria(objective).Count(), state.Objectives.Items.Count(item => item.Definition.ParentId == objective.Id && item.Status == ObjectiveStatus.Completed),
        state.Objectives.Items.Count(item => item.Definition.ParentId == objective.Id && item.Status != ObjectiveStatus.Abandoned), !Criteria(objective).Any() || Criteria(objective).Any(criterion => criterion.Kind == "Manual"));

    // Only the import path supplies freshly admitted, deduplicated events with their original client/export identity.
    public static CharacterState Observe(CharacterState state, IReadOnlyList<HistoricalEvent> fresh, string sourceId, long now)
    {
        state = Reconcile(state, now);
        var client = SqliteKnowledgeStore.ClientKey(state);
        var items = state.Objectives.Items.ToList(); var changed = false;
        for (var index = 0; index < items.Count; index++)
        {
            var objective = items[index];
            if (client is not null && ProgressionEvidence.Due(state, objective, sourceId, now))
            {
                var due = objective.ResetAt ?? (objective.Definition.RepeatHours > 0
                    ? objective.CompletedAt + 3600L * objective.Definition.RepeatHours : now);
                var reopened = ProgressionEvidence.Reopen(objective, client, now);
                changed = true;
                // The first export after a reset can already contain the new completion.
                if (due <= now && objective.CriteriaClientKey == client && Criteria(objective).Any(c =>
                    c.Kind is "Encounter" or "DungeonReward" or "PvPMatch" or "QuestPhase"))
                    objective = items[index] = reopened with { AcceptedAt = due };
                else
                {
                    items[index] = reopened;
                    continue;
                }
            }
            var capOnly = objective.Definition.Criteria is [{ Kind: "MaximumLevel" }];
            var networkOnly = objective.Definition.Criteria is [{ Kind: "FlightNetwork" }];
            if (client is not null && (capOnly || networkOnly) && objective.CriteriaClientKey != client && objective.Evidence.Count == 0
                && objective.Status == ObjectiveStatus.Active && (networkOnly || GameplayProgression.Context(state).Mode is not null))
            {
                objective = objective with { CriteriaClientKey = client, Revision = objective.Revision + 1 };
                items[index] = objective;
                changed = true;
            }
            if (!capOnly && !GameplayProgression.Applicable(state, objective)) continue;
            if (!(objective.Status == ObjectiveStatus.Active || objective.Status == ObjectiveStatus.Blocked && objective.BlockKind == "Dependencies")
                || !InScope(objective, state, now) || objective.CriteriaClientKey != client) continue;
            var proofs = objective.Evidence.ToList();
            foreach (var criterion in Criteria(objective).Where(criterion => criterion.Kind == "QuestPhase" && proofs.All(proof => proof.CriterionId != criterion.Id)))
            {
                var observed = fresh.Where(entry => entry.SessionId == state.SessionId && entry.Event.ObservedAt >= objective.AcceptedAt
                    && entry.Event.Key == criterion.QuestId.ToString() && (entry.Event.Kind == "quest_turned_in"
                        || criterion.Phase == "Pickup" && entry.Event.Kind == "quest_accepted"
                        || criterion.Phase == "Objective" && entry.Event.Kind == "quest_objectives_completed"))
                    .OrderBy(entry => entry.Event.ObservedAt).ThenBy(entry => entry.Event.Sequence).FirstOrDefault();
                if (observed is null) continue;
                proofs.Add(new(criterion.Id, client!, observed.SessionId, observed.Event.ObservedAt, sourceId,
                    NavigationNetworks.Fingerprint(JsonSerializer.Serialize(observed.Event, Protocol.Json))));
            }
            // Current conditions must hold together. Keep event proofs across imports, never
            // accumulate stock, equipped items or money from mutually incompatible snapshots.
            foreach (var criterion in Criteria(objective).Where(c => c.Kind is not ("Manual" or "QuestPhase")))
            {
                var old = proofs.FirstOrDefault(p => p.CriterionId == criterion.Id);
                if (criterion.Kind is "Encounter" or "DungeonReward" or "PvPMatch")
                {
                    if (old is null && ActivityReview.EventProof(state, criterion, fresh, sourceId, objective.AcceptedAt, now) is { } observed)
                        proofs.Add(observed);
                    continue;
                }
                var current = ProgressionEvidence.Check(state, criterion, sourceId, objective.AcceptedAt, now).Proof;
                // Reconfirm the condition, but retain the first proof. Routine timestamps and
                // unrelated changes within a section must not invalidate an in-flight assessment.
                if (old is not null && (current is not null && (criterion.Kind != "FlightNetwork" || old.ContentHash == current.ContentHash)
                    || criterion.Kind is "Flight" or "AccountLegacy" or "LegacyChallenge" or "VisitMap" or "VisitSubzone"
                        or "QuestHistory" or "CollectedItem" or "Title" or "Companion" or "Recipe" or "Mount" or "ProfessionMastery")) continue;
                if (old is not null) proofs.Remove(old);
                if (current is not null) proofs.Add(current);
            }
            if (proofs.SequenceEqual(objective.Evidence)) continue;
            items[index] = objective with { Evidence = proofs, UpdatedAt = Math.Max(now, objective.UpdatedAt), Revision = objective.Revision + 1 }; changed = true;
        }
        // Children/prerequisites may finish in any insertion order. Resolve at most one pass per node.
        for (var pass = 0; pass < items.Count; pass++)
        {
            var settled = Reconcile(state with { Objectives = state.Objectives with { Items = items } }, now);
            if (settled.Objectives != state.Objectives && !ReferenceEquals(settled.Objectives.Items, items))
            { items = settled.Objectives.Items.ToList(); changed = true; }
            var completed = false;
            for (var index = 0; index < items.Count; index++)
            {
                var objective = items[index];
                if (objective.Status != ObjectiveStatus.Active || objective.Definition.PartialCatalogue || !Criteria(objective).Any() || objective.CriteriaClientKey != client
                    || (!GameplayProgression.Applicable(state, objective) && objective.Definition.Criteria is not [{ Kind: "MaximumLevel" }])
                    || Criteria(objective).Any(criterion => criterion.Kind == "Manual" || objective.Evidence.All(proof => proof.CriterionId != criterion.Id))
                    || items.Any(item => item.Definition.ParentId == objective.Id && item.Status != ObjectiveStatus.Abandoned
                        && (item.Status != ObjectiveStatus.Completed || item.CompletionSource != "Observed"))) continue;
                var completedAt = objective.Evidence.Select(proof => proof.ObservedAt).Concat(items
                    .Where(item => item.Definition.ParentId == objective.Id && item.Status == ObjectiveStatus.Completed).Select(item => item.CompletedAt)).Max();
                items[index] = objective with { Status = ObjectiveStatus.Completed, CompletedAt = completedAt, ResetAt = ActivityReview.NextReset(state, objective, completedAt),
                    CompletedLevelCap = Criteria(objective).Any(c => c.Kind == "MaximumLevel") ? GameplayProgression.Context(state).MaximumLevel : null,
                    CompletionSource = "Observed", UpdatedAt = Math.Max(now, objective.UpdatedAt), Revision = objective.Revision + 1 };
                changed = true; completed = true;
            }
            if (!completed) break;
        }
        return Reconcile(changed ? state with { Objectives = state.Objectives with { Revision = state.Objectives.Revision + 1, Items = items } } : state, now);
    }

    public static object Context(CharacterState state, long now) => new
    {
        state.Objectives.SchemaVersion, state.Objectives.Revision,
        Items = state.Objectives.Items.Select(objective => new { objective.Id, objective.Definition, objective.Status,
            Source = new { objective.Source.Kind, objective.Source.ReferenceId, objective.Source.RecordedAt,
                TextHash = NavigationNetworks.Fingerprint(objective.Source.OriginalText), CurrentReferenceId = SourceReference(objective) },
            objective.AcceptedAt, objective.UpdatedAt, objective.CompletedAt, objective.ResetAt, objective.CompletionSource, objective.BlockingReason,
            objective.CriteriaClientKey, objective.FollowsSource, Progression = GameplayProgression.ObjectiveState(state, objective), Applicable = GameplayProgression.Applicable(state, objective), CompletedCycles = objective.Cycles.Count,
            objective.ExpiresAt, InScope = InScope(objective, state, now), Progress = Progress(state, objective), objective.Evidence }).ToList()
    };

    public static bool PlanChanged(CharacterState state)
    {
        if (state.Advice.StrategicReview?.IntentSnapshot is { } snapshot
            && (snapshot.Intentions.Any(i => i.ObjectiveId.Length > 0) || state.Objectives.Items.Any(item => item.Status != ObjectiveStatus.Proposed))
            && snapshot.ObjectiveRevision != state.Objectives.Revision) return true;
        if (state.Strategy.Plan is not { } plan) return false;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (plan.ContextRevision == StrategicOrchestrator.PlanningRevision(state, now)) return false;

        // A newly remembered, additive preference informs the next assessment without
        // suspending the accepted journey. Require an exact match on every other input.
        var additions = state.PlayerMemory.Where(entry => entry.CreatedAt > plan.CreatedAt
            && entry.Scope == "durable" && entry.Status == "active" && entry.ProfileField.Length == 0
            && entry.Replaces.Count == 0 && entry.ExpiresAt == 0).ToList();
        if (additions.Count == 0) return true;
        var previous = state with
        {
            PlayerMemory = state.PlayerMemory.Except(additions).ToList(),
            PlayerNotes = state.PlayerNotes.Where(note => note.CreatedAt <= plan.CreatedAt
                || !additions.Any(entry => entry.SourceText == note.Text)).ToList()
        };
        return plan.ContextRevision != StrategicOrchestrator.PlanningRevision(previous, now);
    }

    public static IReadOnlyList<string> StepGoals(CharacterState state, int number)
    {
        var action = ProgressionItineraries.For(state).Actions.FirstOrDefault(item => item.Number == number);
        if (action?.ObjectiveIds is not { Count: > 0 } ids || state.Advice.StrategicReview?.IntentSnapshot is not { } snapshot
            || snapshot.CharacterId != state.CharacterId) return [];
        return snapshot.Intentions.Where(intention => ids.Contains(intention.ObjectiveId) && intention.ObjectiveTitle.Length > 0)
            .Select(intention => intention.ObjectiveTitle).Distinct().ToList();
    }
}
