using System.Text;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// A comparison is a local view of two independent snapshots. It is never part of a character
// record, request snapshot, resource ledger or automatic completion decision.
public static class ProgressionOverview
{
    public static readonly string[] Journeys = ["Character", "Alternate character", "Account ambition", "Support another character"];

    private static string Date(long value) => value is > 0 and <= 253402300799
        ? DateTimeOffset.FromUnixTimeSeconds(value).LocalDateTime.ToString("g") : "unknown";
    private static JsonObject? Data(CharacterState state, string name) =>
        state.Sections.GetValueOrDefault(name) is { Status: "available" or "partial", Data: { } data } ? data : null;

    internal static string Trends(CharacterState state, long now)
    {
        var text = new StringBuilder();
        var pattern = PlayTrends.Read(state, now);
        var interests = GameplayInterests.Current(state, now).ToList();
        if (interests.Count > 0)
        {
            text.AppendLine().AppendLine(GameplayInterests.Source);
            foreach (var item in interests)
                text.AppendLine("  " + GameplayInterests.Summary(item) + (item.Origin == "Player" ? " · edited" : " · from your description"));
        }
        var avoided = ActivityPreferences.Resolve(state, now, preview: true)
            .Where(item => item.Source != GameplayInterests.Source).ToList();
        if (avoided.Count > 0)
        {
            text.AppendLine().AppendLine("Prefer to avoid");
            foreach (var item in avoided)
            {
                var suggestion = item.Days > 0 && GoalPreferences.Effective(state).Adaptation == PreferenceAdaptation.Suggest;
                var subject = item.Examples is { Length: > 0 } ? string.Join(" / ", item.Examples) : item.Element;
                text.AppendLine($"  {subject} · {item.Source}" + (item.Days > 0 ? $" · {item.Days} days" : "")
                    + (suggestion ? " · suggestion only" : " · optional tips only"));
            }
        }
        if (pattern.Goals.Count > 0 || pattern.TypicalMinutes != null)
        {
            text.AppendLine().AppendLine(GoalPreferences.Effective(state).Adaptation == PreferenceAdaptation.Suggest
                ? "Suggested goals from recent play (inactive)" : "Learned goals from recent play (secondary priorities)");
            foreach (var goal in pattern.Goals)
                text.AppendLine($"  {goal.Title} · {goal.GoalType} · {goal.Days} days · relevance {goal.Relevance}/100 · {string.Join(", ", goal.Sources)}");
            if (pattern.TypicalMinutes is int minutes)
                text.AppendLine($"  Median login to logout or reload · {minutes} min");
        }
        return text.ToString();
    }
    public static string Describe(CharacterState state, long now)
    {
        var mode = GameplayProgression.Context(state);
        var text = new StringBuilder();
        var flights = WorldProgress.Network(state, FlightReferences.For(state));
        var places = WorldProgress.Visits(state).ToList();
        var funds = StrategicResources.Capture(state, now);
        var gear = DevelopmentReview.Targets(state);
        var skills = ObservedSkills.Read(state);
        var account = CraftPlanning.Rows(Data(state,"legacy")?["challenges"]).ToList();
        var goals = GoalPreferences.Effective(state).Goals.ToDictionary(g => g.Id);
        var phase = mode.Mode switch { "EndGame" => "End-game", "Levelling" => "Levelling", _ => "Level cap unknown" };
        text.AppendLine($"{phase}   ·   Level {Data(state,"character")?["level"]} / {mode.MaximumLevel?.ToString() ?? "?"}")
            .AppendLine($"Build {SqliteKnowledgeStore.ClientKey(state) ?? "unknown"}   ·   Imported {Date(state.ImportedAt)}")
            .AppendLine().AppendLine("Planning priorities");
        foreach (var progress in GameplayProgression.Balance(state))
            text.AppendLine($"  {goals[progress.Id].Title} · {progress.State}" +
                (goals[progress.Id].GoalType is { } type ? $" · {type}" : "") +
                (progress.RecordedOccurrences is int count ? $" · {count} recorded occurrences" : "") +
                (progress.PlanningWeight > 0 ? $" · {progress.PlanningWeight / 100m:0.##}%" : ""));
        text.Append(Trends(state, now));
        text.AppendLine().AppendLine("Character and world")
            .AppendLine($"  Gear · {gear.Count} tracked targets, {gear.Count(g => g.Status == "Below target")} below target")
            .AppendLine($"  Flight points · {flights.Learned.Count}/{flights.Eligible.Count} eligible learned · {flights.Unknown.Count} unknown · {flights.UnresolvedEligibility} unresolved")
            .AppendLine($"  Visits · {places.Count} recorded places across {places.Select(v=>v.MapId).Distinct().Count()} maps")
            .AppendLine($"  Historical quest flags · {(Data(state,"completedQuests")?["historicalCompletedIds"] as JsonArray)?.Count.ToString() ?? "unknown"}");
        if (!GameProduct.Retail(state)) text.AppendLine($"  Visible Legacy challenges · {account.Count(c => c["earnedByMe"]?.ToString()=="true")} personal · {account.Count(c => c["completed"]?.ToString()=="true")} with completion credit");
        text.AppendLine().AppendLine("Skills and resources");
        foreach (var skill in skills) text.AppendLine($"  {skill.Name} · {skill.Rank} / {skill.Cap} training limit");
        text.AppendLine($"  Recipes · {CraftPlanning.Recipes(state).Count()} recorded on this build")
            .AppendLine($"  Copper · {funds.GoldReserved} reserved · {funds.SpendableCopper?.ToString() ?? "unknown"} spendable");
        foreach (var conflict in funds.Conflicts) text.AppendLine("  " + conflict);
        if (ActivityReview.Window(state,now) is { } w) text.AppendLine($"  Session ends {Date(w.EndsAt)} · {w.Commitments}");
        foreach (var group in state.Objectives.Items.Where(o => o.Status != ObjectiveStatus.Abandoned)
            .GroupBy(o => o.Definition.Journey))
        {
            text.AppendLine().AppendLine(group.Key + " · objectives");
            foreach (var o in group.OrderBy(o => o.Status == ObjectiveStatus.Completed).ThenByDescending(o => o.Definition.Priority))
            {
                var progress = PlayerObjectives.Progress(state,o);
                var status = PlayerObjectives.InScope(o,state,now) ? GameplayProgression.ObjectiveState(state,o) : "Outside session";
                var due = o.Definition.RepeatHours > 0 ? o.CompletedAt + 3600L * o.Definition.RepeatHours : o.ResetAt;
                text.AppendLine($"  {o.Definition.Title} · {status}" +
                    (progress.Criteria > 0 ? $" · {progress.SatisfiedCriteria}/{progress.Criteria} observed" : "") +
                    (o.Status == ObjectiveStatus.Completed && due is { } at ? $" · due {Date(at)}" : "") +
                    (o.BlockingReason.Length > 0 ? $" · {o.BlockingReason}" : ""));
            }
        }
        text.AppendLine().AppendLine("Recorded entries reflect available evidence. Open Gameplay profile for detailed reviews.");
        return text.ToString();
    }

    public static string Compare(CharacterState selected, CharacterState other, int? itemId = null)
    {
        if (selected.CharacterId == other.CharacterId || new[] { selected, other }.Any(s =>
            string.IsNullOrWhiteSpace(s.CharacterId) || s.CharacterId == ObservationEngine.GeneralChat))
            throw new ProtocolException("Choose two distinct characters.");
        var text = new StringBuilder("Local comparison · snapshots may come from different accounts.\r\n");
        if (GameProduct.Retail(selected) != GameProduct.Retail(other))
        {
            text.AppendLine("Retail and Forever are separate worlds. Items, currency, achievements and progress stay in their own game.");
            if (itemId.HasValue) text.AppendLine("The same numeric ID may refer to different items in each game.");
        }
        else text.AppendLine("Older holdings may have changed. Verify ownership, eligibility and transfer rules before planning.");
        foreach (var state in new[] { selected, other })
        {
            var character = Data(state,"character");
            var client = SqliteKnowledgeStore.ClientKey(state);
            text.AppendLine().AppendLine($"{character?["fullName"] ?? character?["name"]} · {character?["classToken"]} · {character?["faction"]} · level {character?["level"]}")
                .AppendLine($"  {client ?? "Unknown build"} · imported {Date(state.ImportedAt)}");
            if (client is null) continue;
            string AsOf(string section) => Date(state.Sections.GetValueOrDefault(section)?.ObservedAt ?? 0);
            text.AppendLine($"  Carried copper {StrategicResources.CarriedMoney(state)?.ToString() ?? "unknown"} · {AsOf("character")}")
                .AppendLine("  Visible skill lines");
            foreach (var row in ObservedSkills.Read(state))
                text.AppendLine($"    {row.Name} [{row.Id}] · {row.Rank}/{row.Cap} · {Date(row.At)}");
            var recipes = CraftPlanning.Recipes(state).ToList();
            text.AppendLine($"  {recipes.Count} observed recipes");
            if (itemId is > 0)
            {
                var count = StrategicResources.CarriedItems(state).TryGetValue(itemId.Value, out var units) ? units.ToString() : "unconfirmed";
                text.AppendLine($"  Item {itemId} · carried {count} · {AsOf("inventory")}");
                foreach (var r in recipes.Where(r => CraftPlanning.Positive(r["outputItemId"]) == itemId))
                    text.AppendLine($"  Output of {r["name"]} [{r["recipeId"]}] · {Date(long.Parse(r["observedAt"]!.ToString()))}");
            }
            foreach (var row in CraftPlanning.Rows(Data(state,"legacy")?["challenges"]).Where(c => c["completed"]?.ToString()=="true"))
                text.AppendLine($"  Legacy {row["name"]} [{row["id"]}] · " +
                    (row["earnedByMe"]?.ToString()=="true" ? "personal" : "completion credit, personal unconfirmed") + " · " + AsOf("legacy"));
            foreach (var section in new[] { "mounts", "companions", "titles" })
            {
                var rows = CraftPlanning.Rows(Data(state,section)?[section=="mounts" ? "collected" : "known"]);
                text.AppendLine($"  Recorded {section} · {AsOf(section)}");
                foreach (var row in rows) text.AppendLine($"    {row["name"]} [{row["id"]}]");
            }
        }
        return text.ToString();
    }
}
