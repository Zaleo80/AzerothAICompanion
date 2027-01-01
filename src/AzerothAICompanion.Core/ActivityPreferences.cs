namespace AzerothAICompanion.Core;

internal sealed record ActivityPreference(string Element, string Source, int Days = 0, string[]? Examples = null,
    int? Relevance = null, string? Wording = null)
{
    // Broad domain names are optional shortcuts. Leave specific wording to the contextual review.
    public string? Domain => Examples is { Length: > 0 } ? null : StrategicOpportunities.Domains
        .FirstOrDefault(d => d.Equals(Element, StringComparison.OrdinalIgnoreCase));
}

internal static class ActivityPreferences
{
    internal static readonly string[] Choices = ["", "Avoid", "Neutral", "Prefer"];

    internal static IEnumerable<PlayerMemoryEntry> Stated(CharacterState state, long now) =>
        PlayerMemory.Current(state, now).Where(e => e.ActivityPreference is "Avoid" or "Neutral" or "Prefer")
            .OrderBy(e => e.Scope == "session").ThenBy(e => e.CreatedAt)
            .GroupBy(e => e.Topic.Trim(), StringComparer.OrdinalIgnoreCase).Select(g => g.Last());

    // Explicit intent always wins. A temporary correction expires through the existing memory ledger.
    internal static List<ActivityPreference> Resolve(CharacterState state, long now, bool preview = false)
    {
        var profile = GoalPreferences.Effective(state);
        var result = new Dictionary<string, ActivityPreference>(StringComparer.OrdinalIgnoreCase);
        if (profile.Adaptation == PreferenceAdaptation.AutomaticUnlocked ||
            preview && profile.Adaptation == PreferenceAdaptation.Suggest)
            foreach (var item in Learned(state, now)) result[item.Element] = item;
        if (profile.Interests.Count > 0)
            foreach (var domain in StrategicOpportunities.Domains)
            {
                var weight = GameplayInterests.LegacyFit(state, now, domain);
                if (weight == -1) result[domain] = new(domain, GameplayInterests.Source);
                else if (weight > 0) result.Remove(domain);
            }
        foreach (var s in profile.Suggestions.Where(s => s.Kind == "Avoidance"))
        {
            if (s.Status == "Selected") result[s.Title] = new(s.Title, "Preferences",
                Wording: s.SourceQuote == s.Title ? null : s.SourceQuote);
            else if (s.Status == "Rejected") result.Remove(s.Title);
        }
        foreach (var entry in Stated(state, now))
        {
            var element = entry.Topic.Trim();
            if (entry.ActivityPreference == "Avoid") result[element] = new(element, entry.Scope == "session" ? "Chat this session" : "Chat");
            else result.Remove(element);
        }
        return result.Values.Where(p => p.Domain == null || !AdviceCoverage.Excluded(profile, p.Domain))
            .OrderBy(p => p.Element, StringComparer.Ordinal).ToList();
    }

    private static IEnumerable<ActivityPreference> Learned(CharacterState state, long now)
    {
        if (state.Preferences.IsBankAlt || SqliteKnowledgeStore.ClientKey(state) is not { } client) yield break;
        var choices = new List<(string Domain, long At, bool Negative, string Example)>();
        if (state.PlayHistory is { } history && history.Character == state.CharacterId && history.Client == client)
            foreach (var signal in history.Signals.Where(s => s.Domain.Length > 0))
                choices.Add((signal.Domain, signal.At, signal.Source == PlayTrends.PassedOver, signal.Example));
        var records = state.Strategy.Recommendations.Where(r => r.Baseline.ClientKey == client).ToLookup(r => r.Id);
        foreach (var feedback in state.Strategy.Evidence.Where(e => e.Kind == "ExplicitFeedback"
            && e.OpportunityAvailable && !e.PrerequisiteDriven && e.Subject is "Accept" or "Dismiss"))
        {
            var record = records[feedback.SourceId].FirstOrDefault();
            if (record != null) choices.Add((record.Category, feedback.ObservedAt, feedback.Subject == "Dismiss", record.Action));
        }
        foreach (var group in choices.Where(c => c.At <= now && c.At > now - PlayTrends.Window * PlayTrends.Day)
            .GroupBy(c => c.Domain))
        {
            if (!StrategicOpportunities.Domains.Contains(group.Key)) continue;
            // Count at most one vote per day. Mixed days provide no evidence of dislike.
            var daily = group.GroupBy(c => c.At / PlayTrends.Day).ToList();
            var days = daily.Where(day => day.All(c => c.Negative)).Select(day => day.Min(c => c.At)).Order().ToList();
            var contrary = daily.Where(day => day.Any(c => !c.Negative)).Sum(day => PlayTrends.Weight(day.Max(c => c.At), now));
            var strength = PlayTrends.Strength(days, now) - contrary;
            if (strength < 1.5) continue;
            var examples = group.Where(c => c.Negative && !string.IsNullOrWhiteSpace(c.Example))
                .OrderByDescending(c => c.At).DistinctBy(c => c.At / PlayTrends.Day)
                .Select(c => c.Example[..Math.Min(120, c.Example.Length)]).Distinct().Take(3).ToArray();
            yield return new(group.Key, "Recent choices", days.Count, examples, PlayTrends.Relevance(strength));
        }
    }
}
