using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record PlaySignal(string Domain, string Source, long At, int Minutes = 0, string Example = "");
public sealed record PlayHistory(string Character, string Client, List<PlaySignal> Signals, long Login = 0, string Session = "");
internal sealed record LearnedGoal(string Domain, string Title, int Days, int Relevance, string[] Sources, string[]? Examples = null)
{
    public string GoalType => "Habit";
}
internal sealed record PlayPattern(List<LearnedGoal> Goals, int? TypicalMinutes);

internal static class PlayTrends
{
    internal const long Day = 86400;
    internal const int Window = 42;
    internal const string PassedOver = "Chose a different activity";
    internal static double Weight(long at, long now) => Math.Pow(.5, (now - at) / (14.0 * Day));
    internal static int Relevance(double strength) => Math.Min(100, (int)Math.Round(strength * 8));
    internal static double Strength(List<long> days, long now)
    {
        if (days.Count < 3 || days[^1] - days[0] < 2 * Day) return 0;
        var strength = days.Sum(at => Weight(at, now));
        return strength >= 1.5 ? strength : 0;
    }

    // Daily presence, never event volume. A collector session can span several logins.
    internal static CharacterState Observe(CharacterState before, CharacterState state,
        IReadOnlyList<HistoricalEvent> fresh, long now, string? selected = null, string? offered = null,
        string label = "", string selectedLabel = "")
    {
        if (SqliteKnowledgeStore.ClientKey(state) is not { } client || state.Preferences.IsBankAlt) return state;
        var history = state.PlayHistory is { } stored && stored.Client == client && stored.Character == state.CharacterId
            ? stored : new PlayHistory(state.CharacterId, client, []);
        var samples = history.Signals.Where(s => s.At > now - Window * Day && s.At <= now)
            .DistinctBy(s => (s.Domain, s.Source, s.At / Day))
            .ToDictionary(s => (s.Domain, s.Source, s.At / Day));
        void Add(string domain, string source, long at, int minutes = 0, string example = "")
        {
            if (at > now - Window * Day && at <= now)
                samples.TryAdd((domain, source, at / Day), new(domain, source, at, minutes, example));
        }
        if (selected != null && StrategicOpportunities.Domains.Contains(selected))
        {
            Add(selected, "Alternative chosen", now, example: selectedLabel);
            if (offered != null && offered != selected && StrategicOpportunities.Domains.Contains(offered))
                Add(offered, PassedOver, now, example: label);
        }
        var login = history.Session == state.SessionId ? history.Login : 0;
        var same = before.CharacterId == state.CharacterId && SqliteKnowledgeStore.ClientKey(before) == client;
        // A first export may replay weeks of unscoped events from other builds.
        var since = same && before.ExportedAt > 0 ? before.ExportedAt : state.ExportedAt;
        var requiredQuests = state.Strategy.Plan is { } plan && plan.ClientKey == client
            ? plan.Steps.Where(step => plan.Steps.Any(other => other.DependsOn.Contains(step.Id)))
                .SelectMany(step => step.SuccessCriteria).Select(row => row.QuestId.ToString()).ToHashSet()
            : [];
        foreach (var entry in fresh.OrderBy(h => h.Event.Sequence))
        {
            var e = entry.Event;
            if (entry.SessionId != state.SessionId || e.ObservedAt < since || e.ObservedAt > now) continue;
            var at = e.ObservedAt;
            switch (e.Kind)
            {
                case "session_loaded": login = at; break;
                case "session_started": login = 0; break;
                case "session_ended":
                    if (login > 0 && at - login is >= 300 and <= 43200)
                        Add("", "Login to logout or reload", at, (int)((at - login) / 60));
                    login = 0;
                    break;
                case "quest_turned_in" when PositiveId(e) && !requiredQuests.Contains(e.Key!):
                    Add("Quests", "Quest turned in", at); break;
                case "recipe_learned" when PositiveId(e): Add("Professions", "Recipe learned", at); break;
                case "mount_acquired" when PositiveId(e): Add("Collections", "Mount acquired", at); break;
                case "legacy_challenge_completed" when !GameProduct.Retail(state) && PositiveId(e):
                    Add("Legacy", "Challenge completed", at); break;
                case "dungeon_completed" or "match_finished":
                    var dungeon = e.Kind == "dungeon_completed";
                    var criterion = new ObjectiveCriterion("activity", "", dungeon ? "DungeonReward" : "PvPMatch")
                        { Target = e.Key ?? "" };
                    if ((!dungeon || ActivityReview.ValidTarget(criterion.Target))
                        && ActivityReview.EventProof(state, criterion, [entry], "activity", since, now) != null)
                        Add(dungeon ? "Dungeons" : "PvP", dungeon ? "Dungeon reward" : "Match finished", at);
                    break;
            }
        }
        if (same && selected == null)
        {
            if (state.Visits.Count > before.Visits.Count && state.Visits[^1] is { } visit
                && visit.ClientKey == client && visit.ObservedAt >= since)
                Add("Exploration", "New place observed", visit.ObservedAt);
            if (before.Sections.GetValueOrDefault("professions") != state.Sections.GetValueOrDefault("professions")
                || before.Sections.GetValueOrDefault("professionSpecializations") != state.Sections.GetValueOrDefault("professionSpecializations"))
            {
                var old = ObservedSkills.Read(before).ToLookup(s => (s.Section, s.Id));
                foreach (var skill in ObservedSkills.Read(state))
                    if (old[(skill.Section, skill.Id)].Any(s => skill.At > s.At && skill.Rank > s.Rank))
                        Add("Professions", "Skill increased", skill.At, example: skill.Name is { Length: > 0 and <= 120 } name ? name : "");
            }
        }
        return state with { PlayHistory = history with { Signals = [.. samples.Values], Login = login, Session = state.SessionId } };
    }

    private static bool PositiveId(GameplayEvent e) => int.TryParse(e.Key, out var id) && id > 0
        && e.Current?.ToString() == e.Key;

    internal static PlayPattern Read(CharacterState state, long now)
    {
        var profile = GoalPreferences.Effective(state);
        if (profile.Adaptation == PreferenceAdaptation.Manual || state.Preferences.IsBankAlt
            || state.PlayHistory is not { } history || history.Character != state.CharacterId
            || history.Client != SqliteKnowledgeStore.ClientKey(state)) return new([], null);
        var avoided = ActivityPreferences.Resolve(state, now, preview: true).Where(p => p.Examples is not { Length: > 0 })
            .Select(p => p.Element).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var groups = history.Signals.Where(s => s.Source != PassedOver && s.At > now - Window * Day && s.At <= now
                && !avoided.Contains(s.Example))
            .GroupBy(s => s.Domain);
        List<LearnedGoal> goals = [];
        int? minutes = null;
        foreach (var group in groups)
        {
            var days = group.OrderBy(s => s.At).DistinctBy(s => s.At / Day).ToList();
            var strength = Strength(days.Select(s => s.At).ToList(), now);
            if (strength == 0) continue;
            if (group.Key == "")
            {
                minutes = days.Select(s => s.Minutes).Order().ElementAt(days.Count / 2);
                continue;
            }
            if (!StrategicOpportunities.Domains.Contains(group.Key) || AdviceCoverage.Excluded(profile, group.Key)
                || avoided.Contains(group.Key)) continue;
            var title = group.Key == "Quests" && group.Any(s => s.Source == "Quest turned in")
                ? "Quest completion" : group.Key;
            var examples = group.Where(s => !string.IsNullOrWhiteSpace(s.Example)).OrderByDescending(s => s.At)
                .Select(s => s.Example).Distinct().Take(3).ToArray();
            if (examples.Length == 1 && group.All(s => s.Example == examples[0])) title = examples[0];
            if (avoided.Contains(title)) continue;
            if (profile.Goals.Any(g => (g.Rejected || g.Locked || g.Weight == 0) &&
                (g.Title.Trim().Equals(title, StringComparison.OrdinalIgnoreCase)
                 || g.Title.Trim().Equals(group.Key, StringComparison.OrdinalIgnoreCase)))) continue;
            goals.Add(new(group.Key, title, days.Count, Relevance(strength),
                group.Select(s => s.Source).Distinct().Order().ToArray(), examples.Length > 0 ? examples : null));
        }
        return new(goals.OrderByDescending(g => g.Relevance).ThenBy(g => g.Domain, StringComparer.Ordinal).ToList(), minutes);
    }

    internal static PlayPattern? Active(CharacterState state, long now)
    {
        if (GoalPreferences.Effective(state).Adaptation != PreferenceAdaptation.AutomaticUnlocked) return null;
        var pattern = Read(state, now);
        return pattern.Goals.Count > 0 || pattern.TypicalMinutes != null ? pattern : null;
    }
}
