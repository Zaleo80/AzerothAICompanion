using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record SessionWindow(string SessionId, long StartedAt, long EndsAt, string Commitments);

public sealed record ActivityPlan
{
    public string Kind { get; init; } = "Other";
    public string Reset { get; init; } = "None";
    public string Feedback { get; init; } = "Unknown";
    public string Notes { get; init; } = "";
    public string LockName { get; init; } = "";
    public int Difficulty { get; init; }
    public long? StartsAt { get; init; }
    public long? EndsAt { get; init; }
    public Dictionary<string,string> Readiness { get; init; } = [];
    public Dictionary<string,int> Minutes { get; init; } = [];
}

public sealed record SavedLock(string Name, int Difficulty, long ObservedAt, long ExpiresAt, bool? Raid);
public sealed record ActivityStatus(string ObjectiveId, int? TotalMinutes, string Timing, string Finance,
    string[] Preparation, string[] Unconfirmed, long? PossibleLockUntil, int FailedAttempts);

public static class ActivityReview
{
    public static readonly string[] Kinds = ["Dungeon", "Raid", "Outdoor", "Solo", "PvP", "Mastery", "Social", "Maintenance", "Other"];
    public static readonly string[] Dimensions = ["Access", "Abilities", "Equipment", "Supplies", "Knowledge", "Group", "Risk"];
    public static readonly string[] Stages = ["Travel", "Preparation", "Group formation", "Activity", "Return"];
    public static readonly string[] Ratings = ["Unknown", "Ready", "Needs work", "Not applicable"];
    public static readonly string[] Feedback = ["Unknown", "Learning", "Too difficult", "Comfortable", "Too easy", "Confident"];
    public static readonly string[] Resets = ["None", "Daily", "Weekly"];

    public static void Validate(ObjectiveDefinition definition)
    {
        if (definition.Activity is not { } a) return;
        if (!Kinds.Contains(a.Kind) || !Feedback.Contains(a.Feedback) || !Resets.Contains(a.Reset)
            || a.Notes is null || a.Notes.Length > 1000 || a.LockName is null || a.LockName.Length > 200
            || a.Difficulty is < 0 or > 10000 || a.StartsAt is <= 0 or > 253402300799 || a.EndsAt is <= 0 or > 253402300799
            || a.EndsAt <= a.StartsAt || a.Readiness is null || a.Minutes is null
            || a.Readiness.Any(p => !Dimensions.Contains(p.Key) || !Ratings.Contains(p.Value))
            || a.Minutes.Any(p => !Stages.Contains(p.Key) || p.Value is < 0 or > 10080))
            throw new ProtocolException("Check the activity type, time window, estimates and readiness.");
        if (a.Reset != "None" && (definition.Maintain || definition.RepeatHours > 0))
            throw new ProtocolException("Choose one recurrence method per objective.");
    }

    internal static bool ValidTarget(string value) => value.Split(':') is [var id, var difficulty]
        && int.TryParse(id, out var i) && i > 0 && int.TryParse(difficulty, out var d) && d >= 0 && value == $"{i}:{d}";

    private static bool Supported(HistoricalEvent entry, string? client) =>
        client is not null && entry.Event.Current is JsonObject row && row["client"] is JsonObject source
        && CraftPlanning.Client(source) == client;

    internal static ObjectiveEvidence? EventProof(CharacterState state, ObjectiveCriterion criterion,
        IReadOnlyList<HistoricalEvent> fresh, string sourceId, long since, long now)
    {
        var client = SqliteKnowledgeStore.ClientKey(state);
        foreach (var entry in fresh)
        {
            var e = entry.Event;
            if (entry.SessionId != state.SessionId || e.ObservedAt < since || e.ObservedAt > now + 300 ||
                !Supported(entry, client) || e.Current is not JsonObject row) continue;
            var source = row["sourceEvent"]?.ToString();
            var matches = criterion.Kind switch
            {
                "Encounter" => e.Kind == "encounter_result" && source == "ENCOUNTER_END"
                    && e.Key == criterion.Target && criterion.Target == $"{row["encounterId"]}:{row["difficultyId"]}"
                    && row["success"] is JsonValue success && success.TryGetValue<int>(out var value) && value == 1,
                "DungeonReward" => e.Kind == "dungeon_completed" && source == "LFG_COMPLETION_REWARD"
                    && row["instanceType"]?.ToString() == "party" && e.Key == criterion.Target
                    && criterion.Target == $"{row["instanceId"]}:{row["difficultyId"]}",
                "PvPMatch" => e.Kind == "match_finished" && source == "PVP_MATCH_COMPLETE" && e.Key == "pvp",
                _ => false
            };
            if (matches) return new(criterion.Id, client!, entry.SessionId, e.ObservedAt, sourceId,
                NavigationNetworks.Fingerprint(JsonSerializer.Serialize(e, Protocol.Json)));
        }
        return null;
    }

    public static SessionWindow? Window(CharacterState state, long now) =>
        state.Strategy.SessionWindow is { } w && w.SessionId == state.SessionId && w.StartedAt <= now && now < w.EndsAt
        && !state.History.Any(h => h.SessionId == w.SessionId && h.Event.Kind == "session_ended" && h.Event.ObservedAt >= w.StartedAt)
        ? w : null;

    private static ObservedSection? Calendar(CharacterState state) =>
        state.Sections.GetValueOrDefault("activities") is { Status: "available" or "partial", Data: not null } section ? section : null;

    internal static long? NextReset(CharacterState state, PlayerObjective item, long completedAt)
    {
        var cycle = item.Definition.Activity?.Reset;
        if (cycle is not ("Daily" or "Weekly") || Calendar(state) is not { } section
            || section.ObservedAt <= 0 || section.ObservedAt > completedAt + 300
            || !long.TryParse(section.Data![cycle == "Daily" ? "dailySeconds" : "weeklySeconds"]?.ToString(), out var seconds)
            || seconds <= 0 || seconds > (cycle == "Daily" ? 90000 : 608400)) return null;
        var due = section.ObservedAt + seconds;
        return due > completedAt ? due : null;
    }

    public static List<SavedLock> Locks(CharacterState state, long now)
    {
        if (Calendar(state) is not { } section || section.ObservedAt > now + 300) return [];
        List<SavedLock> result = [];
        foreach (var row in CraftPlanning.Rows(section.Data!["locks"]).Take(64))
        {
            if (row["locked"]?.ToString() != "true" || row["name"]?.ToString() is not { Length: > 0 and <= 200 } name
                || !int.TryParse(row["difficulty"]?.ToString(), out var difficulty) || difficulty < 0
                || !long.TryParse(row["resetSeconds"]?.ToString(), out var seconds) || seconds is <= 0 or > 31536000
                || section.ObservedAt + seconds <= now) continue;
            result.Add(new(name, difficulty, section.ObservedAt, section.ObservedAt + seconds,
                row["raid"] is JsonValue flag && flag.TryGetValue<bool>(out var raid) ? raid : null));
        }
        return result;
    }

    private static IEnumerable<HistoricalEvent> CurrentOutcomes(CharacterState state)
    {
        var lastEnd = state.History.LastOrDefault(h => h.SessionId == state.SessionId && h.Event.Kind == "session_ended");
        return Outcomes(state).Where(h => h.SessionId == state.SessionId &&
            (lastEnd is null || h.Event.Sequence > lastEnd.Event.Sequence));
    }

    private static IEnumerable<HistoricalEvent> Outcomes(CharacterState state)
    {
        var client = SqliteKnowledgeStore.ClientKey(state);
        return state.History.Where(h => h.Event.Kind is "encounter_result" or "player_death" or "player_recovery"
            or "match_finished" or "dungeon_completed" && Supported(h, client));
    }

    public static List<ActivityStatus> Assess(CharacterState state, long now)
    {
        var window = Window(state, now);
        var funds = StrategicResources.Capture(state, now).SpendableCopper;
        var locks = Locks(state, now);
        var failures = CurrentOutcomes(state).Where(h => h.Event.Kind == "encounter_result"
            && h.Event.Current?["success"]?.ToString() == "0").ToLookup(h => h.Event.Key);
        List<ActivityStatus> checks = [];
        foreach (var item in state.Objectives.Items.Where(o => o.Definition.Activity != null
            && o.Status is ObjectiveStatus.Active or ObjectiveStatus.Blocked && PlayerObjectives.InScope(o, state, now)
            && GameplayProgression.Applicable(state, o)))
        {
            var a = item.Definition.Activity!;
            int? total = Stages.All(a.Minutes.ContainsKey) && a.Minutes["Activity"] > 0 ? a.Minutes.Values.Sum() : null;
            var start = Math.Max(now, a.StartsAt ?? now);
            var end = Math.Min(window?.EndsAt ?? long.MaxValue, a.EndsAt ?? long.MaxValue);
            var timing = a.EndsAt <= now ? "Window closed" : start >= end ? "Outside session" :
                start + a.Minutes.Values.Sum() * 60L > end ? "Insufficient time" :
                a.StartsAt > now ? "Scheduled later" : total is null || end == long.MaxValue ? "Unknown" : "Fits estimate";
            var price = item.Definition.ExpectedCopper;
            var finance = price == 0 || funds is null ? "Unknown" : price > funds ? "Shortfall" : "Within spendable funds";
            var locked = locks.Where(l => l.Name.Equals(a.LockName, StringComparison.OrdinalIgnoreCase) && a.Difficulty == l.Difficulty)
                .Select(l => (long?)l.ExpiresAt).Max();
            var attempts = (item.Definition.Criteria ?? []).Where(c => c.Kind == "Encounter").Select(c => c.Target)
                .Distinct().Sum(id => failures[id].Count(h => h.Event.ObservedAt >= item.AcceptedAt));
            checks.Add(new(item.Id, total, timing, finance,
                Dimensions.Where(d => a.Readiness.GetValueOrDefault(d) == "Needs work").ToArray(),
                Dimensions.Where(d => a.Readiness.GetValueOrDefault(d, "Unknown") == "Unknown").ToArray(), locked, attempts));
        }
        return checks;
    }

    public static object Summary(CharacterState state, long now)
    {
        var session = Window(state, now);
        var recent = CurrentOutcomes(state).TakeLast(100).ToList();
        return new
        {
            session, remainingSeconds = session?.EndsAt - now, readiness = Assess(state, now).Take(16),
            locks = Locks(state, now).Take(12), observedAt = Calendar(state)?.ObservedAt,
            honor = Calendar(state)?.Data?["honor"], honorLevel = Calendar(state)?.Data?["honorLevel"],
            deaths = recent.Count(h => h.Event.Kind == "player_death"),
            recentOutcomes = recent.TakeLast(8).Select(h => new { h.Event.Kind, h.Event.Key, h.Event.ObservedAt, success = h.Event.Current?["success"] }),
            policy = """
                In activityReadiness reconcile player assessments with observed abilities, gear, supplies, access/attunement,
                money, group, encounter knowledge, risk and time. Respect PvP exclusions. Never presume raid interest.
                Distinguish entry, boss success, dungeon reward, full clear, loot, helping others and player mastery.
                Check remaining eligible rewards, quests and roles. Verify saved locks and actual reset applicability.
                Expiry never proves access. Research outdoor, solo, PvP rank and seasonal opportunities only where relevant.
                Budget preparation, travel, grouping, activity and return together within remainingSeconds. Count each duration once. Respect stated commitments, group waits,
                roleplay and deadlines. Prefer preparation if the activity cannot fit. Reassess difficulty, alternatives and
                recovery using feedback and comparable attempts. Death or failure cannot prove poor skill, cause or dislike.
                Query events and activities for evidence. A finished match proves no personal victory.
                """
        };
    }

    public static string Describe(CharacterState state, long now)
    {
        var text = new StringBuilder();
        static string Time(long at) => DateTimeOffset.FromUnixTimeSeconds(at).ToLocalTime().ToString("g");
        if (Window(state, now) is { } session) text.AppendLine($"Until {Time(session.EndsAt)} · {session.Commitments}");
        else text.AppendLine("No active session limit.");
        text.AppendLine("Activity estimates combine player ratings and observed resources. Unknowns require review.");
        foreach (var check in Assess(state, now))
        {
            var item = state.Objectives.Items.Single(o => o.Id == check.ObjectiveId);
            var plan = item.Definition.Activity!;
            text.AppendLine().AppendLine($"{item.Definition.Title} · {plan.Kind} · {item.Definition.Role} · {plan.Feedback}")
                .AppendLine($"{check.Timing} · {check.TotalMinutes?.ToString() ?? "?"} min · finance {check.Finance}")
                .AppendLine(string.Join(" · ", Dimensions.Select(d => $"{d} {plan.Readiness.GetValueOrDefault(d, "Unknown")}")));
            if (plan.Notes.Length > 0) text.AppendLine(plan.Notes);
            if (check.FailedAttempts > 0) text.AppendLine($"Unsuccessful attempts this session · {check.FailedAttempts}");
            if (check.PossibleLockUntil is { } expires) text.AppendLine("Matching saved lock until " + Time(expires));
        }
        text.AppendLine().AppendLine("Recurring objectives");
        foreach (var item in state.Objectives.Items.Where(o => o.Status == ObjectiveStatus.Completed &&
            (o.Definition.RepeatHours > 0 || o.Definition.Activity?.Reset is "Daily" or "Weekly")))
        {
            var due = item.Definition.RepeatHours > 0 ? item.CompletedAt + item.Definition.RepeatHours * 3600L : item.ResetAt;
            text.AppendLine($"{item.Definition.Title} · " + (due is null ? "Reset unknown" : due <= now ? "Due for review" : Time(due.Value)));
        }
        text.AppendLine().AppendLine("Observed saved locks · missing entries do not prove availability");
        foreach (var row in Locks(state, now)) text.AppendLine($"{row.Name} · difficulty {row.Difficulty} · until {Time(row.ExpiresAt)}");
        var data = Calendar(state)?.Data;
        text.AppendLine().AppendLine($"Honor {data?["honor"]?.ToString() ?? "?"} / {data?["honorMax"]?.ToString() ?? "?"} · Honor level {data?["honorLevel"]?.ToString() ?? "?"}");
        text.AppendLine("Recent observations on this build");
        foreach (var row in Outcomes(state).TakeLast(50).Reverse())
        {
            var e = row.Event;
            var label = e.Kind switch
            {
                "encounter_result" => e.Current?["success"]?.ToString() == "1" ? "Encounter won" : "Encounter attempt",
                "dungeon_completed" => "Dungeon reward", "match_finished" => "Match finished",
                "player_death" => "Death", _ => "Recovery"
            };
            text.AppendLine($"{Time(e.ObservedAt)} · {label} · {e.Current?["name"]} {e.Key}");
        }
        return text.ToString();
    }
}
