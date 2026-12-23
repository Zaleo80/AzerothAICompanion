namespace AzerothAICompanion.Core;

/// <summary>Relative scores use the whole slider; exact saved shares remain positive and within a 2:1 band.</summary>
public static class RelativeGoalBalance
{
    public static List<WeightedGoal> Allocate(IReadOnlyList<WeightedGoal> goals, IReadOnlyDictionary<string, double> scores)
    {
        var active = goals.Where(g => !g.Rejected).ToList();
        if (active.Count == 0) return goals.ToList();
        var unlocked = active.Where(g => !g.Locked).ToList();
        var locked = active.Where(g => g.Locked).ToList();
        if (locked.Any(g => g.Weight <= 0)) throw new ProtocolException("Unlock goals with no importance before balancing them.");
        if (unlocked.Count == 0)
        {
            if (active.Sum(g => g.Weight) != GoalPreferences.Total || active.Max(g => g.Weight) > 2 * active.Min(g => g.Weight))
                throw new ProtocolException("Unlock a goal to bring the balance within the maximum difference.");
            return goals.ToList();
        }
        double Score(WeightedGoal g) => Math.Clamp(scores.GetValueOrDefault(g.Id, 1), 1, 2);
        if (active.Any(g => !double.IsFinite(Score(g)))) throw new ProtocolException("Invalid relative importance.");
        var budget = GoalPreferences.Total - locked.Sum(g => g.Weight);
        var lower = Math.Max(1, (int)Math.Ceiling(budget / (2d * unlocked.Count)));
        var upper = budget / unlocked.Count;
        if (locked.Count > 0) { lower = Math.Max(lower, (locked.Max(g => g.Weight) + 1) / 2); upper = Math.Min(upper, locked.Min(g => g.Weight)); }
        if (lower > upper) throw new ProtocolException("Unlock a goal to bring the balance within the maximum difference.");
        var baseline = Math.Clamp((int)Math.Ceiling(GoalPreferences.Total / active.Sum(Score)), lower, upper);
        double lo = 0, hi = GoalPreferences.Total;
        for (var i = 0; i < 60; i++)
        {
            var scale = (lo + hi) / 2;
            if (unlocked.Sum(g => Math.Clamp(scale * Score(g), baseline, 2 * baseline)) < budget) lo = scale; else hi = scale;
        }
        var exact = unlocked.Select(g => (g.Id, Value: Math.Clamp(hi * Score(g), baseline, 2 * baseline))).ToList();
        var values = exact.ToDictionary(g => g.Id, g => (int)Math.Floor(g.Value));
        foreach (var g in exact.OrderByDescending(g => g.Value - Math.Floor(g.Value)).ThenBy(g => g.Id, StringComparer.Ordinal).Take(budget - values.Values.Sum())) values[g.Id]++;
        return goals.Select(g => values.TryGetValue(g.Id, out var value) ? g with { Weight = value } : g).ToList();
    }
}
