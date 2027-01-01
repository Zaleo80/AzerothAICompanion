namespace AzerothAICompanion.Core;

public sealed record TrendAdjustment(string Character, string Client, long Version, long At, Dictionary<string, int> Baseline,
    Dictionary<string, int> Applied, Dictionary<string, int> Relevance);

internal static class TrendBalance
{
    // Use an unambiguous link from the existing strategic review. Never classify free text by keywords.
    private static string? Match(CharacterState state, LearnedGoal goal, long now)
    {
        // A narrow or mixed activity sample does not establish a taste for the whole domain.
        if (goal.Examples is { Length: > 0 })
        {
            if (goal.Examples.Length != 1 || goal.Title != goal.Examples[0]) return null;
            var named = state.Preferences.GoalPreferences.Goals.Where(g =>
                g.Title.Trim().Equals(goal.Title, StringComparison.OrdinalIgnoreCase)).ToList();
            return named.Count == 1 ? named[0].Id : null;
        }
        var exact = state.Preferences.GoalPreferences.Goals.Where(g =>
            g.Title.Trim().Equals(goal.Title, StringComparison.OrdinalIgnoreCase) ||
            g.Title.Trim().Equals(goal.Domain, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count > 0) return exact.Count == 1 ? exact[0].Id : null;
        var ids = state.Strategy.Opportunities.Where(o => o.Domain == goal.Domain && o.Dependencies.Count == 0
                && o.Source.ClientKey == SqliteKnowledgeStore.ClientKey(state) && StrategicSources.Current(o.Source, state, now))
            .SelectMany(o => o.Contributions).Where(c => c.Value > 0).Select(c => c.GoalId)
            .Distinct().Take(2).ToList();
        return ids.Count == 1 ? ids[0] : null;
    }

    internal static CharacterState Apply(CharacterState state, long now, long? playedAt = null)
    {
        var profile = state.Preferences.GoalPreferences;
        if (profile.Goals.Count < 2 || state.Preferences.IsBankAlt || state.UncertainBatchId != null
            || SqliteKnowledgeStore.ClientKey(state) is not { } client
            || GoalPreferences.Effective(state).Adaptation != PreferenceAdaptation.AutomaticUnlocked) return state;
        var last = state.TrendAdjustment is { } saved && saved.Character == state.CharacterId && saved.Client == client
            ? saved : null;
        // Use the observed UTC play day. Delayed imports and idle days grant no extra moves.
        var at = playedAt ?? now;
        if (at <= 0 || at > now || last != null && at / 86400 <= last.At / 86400) return state;
        var active = GameplayProgression.Balance(state).Where(g => g.State == "Active").Select(g => g.Id).ToHashSet();
        var movable = profile.Goals.Where(g => !g.Locked && !g.Rejected && g.Weight > 0 && active.Contains(g.Id))
            .OrderBy(g => g.Id, StringComparer.Ordinal).ToList();
        if (movable.Count < 2) return state;
        var scores = movable.ToDictionary(g => g.Id, _ => 0);
        foreach (var goal in PlayTrends.Read(state, now).Goals)
            if (Match(state, goal, now) is { } id && scores.TryGetValue(id, out var value))
                scores[id] = Math.Max(value, goal.Relevance);
        var current = movable.ToDictionary(g => g.Id, g => g.Weight);
        // A player edit, lock or eligibility change establishes a new reference balance.
        var baseline = last != null && last.Version == profile.Version && last.Applied.Count == movable.Count
            && movable.All(g => last.Applied.GetValueOrDefault(g.Id) == g.Weight && last.Baseline.ContainsKey(g.Id))
            ? last.Baseline : current;
        // Only differences matter. Keep the unrounded target integral to avoid oscillating on ties.
        var delta = movable.ToDictionary(g => g.Id, g => baseline[g.Id] + scores[g.Id] * 8 - g.Weight);
        var weights = new Dictionary<string, int>(current);
        // Transfer one point at a time, together, so rounding cannot leak points or move a lock.
        const int maximumTransfers = 3 * GoalPreferences.Total / 100;
        for (var step = 0; step < maximumTransfers; step++)
        {
            var up = movable.MaxBy(g => delta[g.Id])!;
            var down = movable.Where(g => weights[g.Id] > 1).MinBy(g => delta[g.Id]);
            if (down == null || delta[up.Id] - delta[down.Id] <= 1) break;
            weights[up.Id]++;
            weights[down.Id]--;
            delta[up.Id]--;
            delta[down.Id]++;
            if (!profile.RelativeBalance) continue;
            var values = profile.Goals.Where(g => !g.Rejected).Select(g => weights.GetValueOrDefault(g.Id, g.Weight)).ToArray();
            if (values.Max() <= 2 * values.Min()) continue;
            weights[up.Id]--;
            weights[down.Id]++;
            break;
        }
        if (movable.All(g => weights[g.Id] == g.Weight)) return state;
        var updated = GoalPreferences.Record(profile, profile with
        {
            Goals = profile.Goals.Select(g => weights.TryGetValue(g.Id, out var w) ? g with { Weight = w } : g).ToList()
        });
        return state with
        {
            Preferences = state.Preferences with { GoalPreferences = updated },
            TrendAdjustment = new(state.CharacterId, client, updated.Version, at, baseline, weights, scores)
        };
    }
}
