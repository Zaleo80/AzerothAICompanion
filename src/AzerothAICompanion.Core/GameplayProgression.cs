namespace AzerothAICompanion.Core;

public sealed record GameplayContext(string? Mode, int? MaximumLevel)
{
    [System.Text.Json.Serialization.JsonIgnore] public bool Retail { get; init; }
    public string Guidance => Mode switch
    {
        "EndGame" => "Ignore XP, next-level preparation and outlevelling. Reassess missed training, lasting rewards, story, gear, role, mastery, cost and access. Never assume raid or PvP intent.",
        "Levelling" when Retail => "Compare available current Retail objectives with the player's goals, observed level, phase, access and equipment. Verify scaling, campaign requirements and travel before suggesting another region.",
        "Levelling" => """
            Weigh XP, useful upcoming unlocks and equipment replacement lifetime against player interests.
            Compare remaining local opportunities with other regions as suitable quests thin out or become
            outlevelled. A short log alone does not establish local exhaustion. For candidate regions by
            level, consult the guide matching the observed faction when relevant:
            Alliance https://classicwowforever.com/leveling-guide/alliance/
            Horde https://classicwowforever.com/leveling-guide/horde/
            Treat routes as suggestions. Verify build applicability, prerequisites, access and unfinished
            quests against current sources and character evidence. Weigh travel cost and remaining story
            or rewards. If moving is worthwhile, explain why now and name a grounded first stop.
            """,
        _ => "Cap unverified. Do not infer completion or phase."
    };
}
public sealed record GoalProgress(string Id, string State, int PlanningWeight)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? RecordedOccurrences { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? LastOccurrenceAt { get; init; }
}

/// <summary>Derived per assessment. Never write the normalized balance back into a profile.</summary>
public static class GameplayProgression
{
    public static readonly IReadOnlyList<string> Timings = Array.AsReadOnly(new[] { "Both", "Levelling", "EndGame", "ReachCap" });

    public static GameplayContext Context(CharacterState state)
    {
        if (SqliteKnowledgeStore.ClientKey(state) is not null && state.Sections.GetValueOrDefault("character") is { Status: "available" or "partial", Data: { } data }
            && int.TryParse(data["level"]?.ToString(), out var n)
            && int.TryParse(data["maximumLevel"]?.ToString(), out var cap)
            && n > 0 && n <= cap && cap <= 1000)
            return new(n == cap ? "EndGame" : "Levelling", cap) { Retail = GameProduct.Retail(state) };
        return new(null, null);
    }

    private static string Status(string timing, GameplayContext context) => timing switch
    {
        "Both" => "Active",
        "ReachCap" => context.Mode switch { "EndGame" => "Completed", "Levelling" => "Active", _ => "Unknown" },
        _ when context.Mode is null => "Unknown",
        _ => context.Mode == timing ? "Active" : "Deferred"
    };

    public static bool Applicable(CharacterState state, PlayerObjective objective)
    {
        var context = Context(state);
        // A shared objective can remain useful after one of its goals has ended.
        var linked = GoalPreferences.Effective(state).Goals.Where(g => Linked(g, objective)).ToList();
        return Status(objective.Definition.Timing, context) == "Active"
            && (linked.Count == 0 || linked.Any(g => !g.Rejected && Status(g.Timing, context) == "Active"));
    }

    internal static bool Linked(WeightedGoal goal, PlayerObjective objective) =>
        PlayerObjectives.SourceReference(objective) == "weighted:" + goal.Id ||
        goal.ObjectiveId.Length > 0 && goal.ObjectiveId == objective.Id && objective.Definition.Scope == "character";

    // One explicit shared target supersedes a generated proposal for this goal. Never derive
    // completion from other activities merely because they contributed to the same goal.
    internal static PlayerObjective? Primary(CharacterState state, WeightedGoal goal) =>
        state.Objectives.Items.FirstOrDefault(o => o.CharacterId == state.CharacterId &&
            o.Id == goal.ObjectiveId && o.Definition.Scope == "character") ??
        state.Objectives.Items.FirstOrDefault(o => o.CharacterId == state.CharacterId &&
            PlayerObjectives.SourceReference(o) == "weighted:" + goal.Id);

    public static string ObjectiveState(CharacterState state, PlayerObjective item)
    {
        if (item.Status == ObjectiveStatus.Completed)
            return item.Definition.Maintain ? "Maintenance" : item.Definition.RepeatHours > 0 || item.Definition.Activity?.Reset is "Daily" or "Weekly" ? "Repeatable" : "Completed";
        if (item.Status is ObjectiveStatus.Abandoned or ObjectiveStatus.Paused or ObjectiveStatus.Proposed)
            return item.Status.ToString();
        if (!Applicable(state, item)) return Context(state).Mode is null ? "Unknown" : "Deferred";
        if (item.Status == ObjectiveStatus.Blocked) return "Blocked";
        if (item.Definition.PartialCatalogue && item.Evidence.Count > 0 && item.Evidence.Count == item.Definition.Criteria?.Count)
            return "All listed entries confirmed · scope incomplete";
        if (item.Evidence.Count > 0) return "In progress";
        return item.Cycles.Count > 0 ? "Reopened" : "Available";
    }

    public static List<GoalProgress> Balance(CharacterState state)
    {
        var context = Context(state);
        var goals = GoalPreferences.Effective(state).Goals;
        var rows = goals.Select(goal =>
        {
            var linked = Primary(state, goal);
            var status = goal.Rejected ? "Excluded" : Status(goal.Timing, context);
            if (!goal.Rejected && linked is not null && linked.Status != ObjectiveStatus.Proposed && !GoalTypes.Continues(goal, linked))
            {
                if (linked.Status is ObjectiveStatus.Paused or ObjectiveStatus.Completed or ObjectiveStatus.Abandoned)
                    status = ObjectiveState(state, linked);
                else if (status == "Active") status = Status(linked.Definition.Timing, context);
            }
            var progress = new GoalProgress(goal.Id, status, status == "Active" ? goal.Weight : 0);
            if (goal.GoalType != "Habit" || linked == null) return progress;
            var completed = linked.Cycles.Select(c => c.CompletedAt)
                .Append(linked.Status == ObjectiveStatus.Completed ? linked.CompletedAt : 0).Where(t => t > 0).ToArray();
            return progress with { RecordedOccurrences = completed.Length, LastOccurrenceAt = completed.Length == 0 ? null : completed.Max() };
        }).ToList();
        var sum = rows.Sum(row => row.PlanningWeight);
        if (sum == 0) return rows;
        // Largest remainder, stable tie order. Even a locked goal only scales in this projection.
        var scaled = rows.Select(row => row with { PlanningWeight = row.PlanningWeight * GoalPreferences.Total / sum }).ToList();
        foreach (var index in Enumerable.Range(0, rows.Count)
            .OrderByDescending(i => rows[i].PlanningWeight * GoalPreferences.Total % sum)
            .Take(GoalPreferences.Total - scaled.Sum(row => row.PlanningWeight)))
            scaled[index] = scaled[index] with { PlanningWeight = scaled[index].PlanningWeight + 1 };
        return scaled;
    }

    public static GoalPreferenceProfile Planning(CharacterState state)
    {
        var profile = GoalPreferences.Effective(state);
        var active = Balance(state).Where(row => row.State == "Active").ToDictionary(row => row.Id);
        return profile with
        {
            Goals = profile.Goals.Where(g => active.ContainsKey(g.Id)).Select(g => g with { Weight = active[g.Id].PlanningWeight }).ToList(),
            Focus = profile.Focus is { } focus && active.ContainsKey(focus.GoalId) ? focus : null
        };
    }


}
