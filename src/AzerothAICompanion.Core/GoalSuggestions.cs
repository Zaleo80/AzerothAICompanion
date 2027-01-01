namespace AzerothAICompanion.Core;

/// <summary>Reviewable interpretation of a player's description, never an observation or automatic preference.</summary>
public static class GoalSuggestions
{
    public const int ReviewVersion = 2; // Includes independent solo and group role analysis.

    public static List<GoalSuggestion> Current(GoalPreferenceProfile profile)
    {
        var result = profile.Suggestions.Select(item => profile.Goals.FirstOrDefault(goal => goal.Id == item.Id) is { } current
            ? item with { Timing = current.Timing, GoalType = current.GoalType, Status = current.Rejected ? "Rejected" : item.Status } : item).ToList();
        foreach (var goal in profile.Goals.Where(goal => !result.Any(item => item.Id == goal.Id)))
            result.Add(new(goal.Id, goal.Title, goal.OriginalText, "Goal", "character", goal.Origin,
                goal.OriginalText, "", goal.Origin == "Suggested", goal.Rejected ? "Rejected" : "Selected", goal.ParentId) { Timing = goal.Timing, GoalType = goal.GoalType });
        return result;
    }

    internal static readonly string[] Kinds = ["Goal", "Objective", "MandatoryObjective", "Constraint", "Session", "Avoidance"];

    private static string Category(GoalSuggestion value) => value.Scope == "session" || value.Kind == "Session" ? "Session"
        : value.Kind is "Constraint" or "Avoidance" ? value.Kind : "Weighted";

    internal static string[] Avoided(GoalPreferenceProfile profile) => profile.Suggestions
        .Where(s => s.Kind == "Avoidance" && s.Status == "Selected")
        .Select(s => s.Title).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    /// <summary>Validate the model's explicit identity partition, never guess equivalence from words.</summary>
    public static void ValidateClaims(GoalPreferenceProfile profile, IReadOnlyList<GoalSuggestion> proposals, bool complete)
    {
        Validate(proposals);
        var known = Current(profile).ToDictionary(item => item.Id, StringComparer.Ordinal);
        var claimed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in proposals)
        {
            var ids = item.EquivalentIds.Concat(known.ContainsKey(item.Id) ? new[] { item.Id } : []).Distinct(StringComparer.Ordinal).ToList();
            foreach (var id in ids)
            {
                if (!known.TryGetValue(id, out var old) || !claimed.Add(id))
                    throw new ProtocolException("A goal identity was unknown or assigned to more than one intention.");
                if (Category(old) != Category(item) || old.Kind == "Avoidance" && !old.Title.Equals(item.Title, StringComparison.OrdinalIgnoreCase))
                    throw new ProtocolException("Goal reconciliation cannot turn an exclusion or temporary wish into a lasting weighted goal.");
            }
            var members = ids.Select(id => known[id]).ToList();
            if (members.Select(m => m.GoalType).Append(item.GoalType).OfType<string>().Distinct().Skip(1).Any())
                throw new ProtocolException("Keep different goal types separate. Change a goal's type in Your goals.");
            if (members.Any(value => value.Status == "Rejected") && members.Any(value => value.Status != "Rejected"))
                throw new ProtocolException("A removed goal cannot be merged into an included goal. Review the exclusion separately.");
            var weighted = profile.Goals.Where(goal => ids.Contains(goal.Id)).ToList();
            if (weighted.Any(goal => goal.Locked) && weighted.Any(goal => !goal.Locked))
                throw new ProtocolException("Equivalent goals have different weight locks. Unlock them in Balance before merging.");
            if (weighted.Select(goal => goal.ObjectiveId).Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).Skip(1).Any())
                throw new ProtocolException("These goals have separate linked objectives. Review those objectives before merging their importance.");
        }
        if (complete && claimed.Count != known.Count)
            throw new ProtocolException("The analysis did not review every existing goal. Try again or keep editing the current goals manually.");
    }

    /// <summary>One complete canonical result, with original shares and source wording retained privately until Done.</summary>
    public static GoalPreferenceProfile Reconcile(GoalPreferenceProfile profile, IReadOnlyList<GoalSuggestion> proposals)
    {
        ValidateClaims(profile, proposals, complete: true);
        var known = Current(profile).ToDictionary(item => item.Id, StringComparer.Ordinal);
        var canonical = new List<GoalSuggestion>();
        var goals = new List<WeightedGoal>();
        var remap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in proposals)
        {
            var ids = item.EquivalentIds.Concat(known.ContainsKey(item.Id) ? new[] { item.Id } : []).Distinct(StringComparer.Ordinal).ToList();
            var members = ids.Select(id => known[id]).ToList();
            var weights = profile.Goals.Where(goal => ids.Contains(goal.Id)).ToList();
            if (weights.Select(goal => goal.Timing).Distinct().Count() > 1)
                throw new ProtocolException("Keep goals with different gameplay phases separate.");
            var primary = weights.FirstOrDefault(goal => goal.ObjectiveId.Length > 0)
                ?? weights.FirstOrDefault(goal => goal.Id == item.Id) ?? weights.FirstOrDefault();
            var id = primary?.Id ?? (ids.Contains(item.Id) ? item.Id : ids.FirstOrDefault()) ?? item.Id;
            foreach (var old in ids) remap.Add(old, id);
            var sources = members.SelectMany(old => old.ReconciledFrom.Concat(new[] { new GoalSuggestionSource(old.Id,
                old.Title, old.Description, old.Kind, old.Scope, old.Origin, old.SourceQuote, old.Reason, old.Complementary, old.Status, old.ParentId) { GoalType = old.GoalType } }))
                .Concat(new[] { new GoalSuggestionSource(item.Id, item.Title, item.Description, item.Kind, item.Scope,
                    item.Origin, item.SourceQuote, item.Reason, item.Complementary, item.Status, item.ParentId) { GoalType = item.GoalType } })
                .DistinctBy(source => source.Id, StringComparer.Ordinal).ToList();
            var explicitSource = members.FirstOrDefault(old => old.Origin == "Player")
                ?? members.FirstOrDefault(old => old.Origin == "ExplicitStatement");
            var selected = item with { Id = id, Timing = primary is { Timing: not "Both" } ? primary.Timing : item.Timing, EquivalentIds = [], ReconciledFrom = sources,
                GoalType = members.Select(m => m.GoalType).OfType<string>().FirstOrDefault() ?? item.GoalType,
                Scope = Category(item) == "Session" ? "session" : "character",
                Status = members.Count > 0 && members.All(old => old.Status == "Rejected") ? "Rejected" : "Selected",
                Origin = explicitSource?.Origin ?? item.Origin, Complementary = explicitSource is null && item.Complementary,
                Kind = members.Any(old => old.Kind == "MandatoryObjective") ? "MandatoryObjective"
                    : members.Any(old => old.Kind == "Objective") ? "Objective" : item.Kind,
                SourceQuote = explicitSource is not null && item.Complementary ? explicitSource.SourceQuote : item.SourceQuote };
            canonical.Add(selected);
            if (Category(selected) != "Weighted") continue;
            goals.Add(new(id, selected.Title, weights.Where(goal => !goal.Rejected).Sum(goal => goal.Weight),
                Locked: weights.Count > 0 && weights.All(goal => goal.Locked), Rejected: selected.Status == "Rejected",
                ObjectiveId: primary?.ObjectiveId ?? "", ParentId: primary?.ParentId ?? selected.ParentId,
                OriginalText: primary?.OriginalText is { Length: > 0 } wording ? wording : selected.SourceQuote, Origin: selected.Origin)
                { Timing = selected.Timing, GoalType = selected.GoalType });
        }
        // Repoint hierarchy and temporary focus without reviving or duplicating a retired identity.
        goals = goals.Select(goal => goal with { ParentId = remap.GetValueOrDefault(goal.ParentId, goal.ParentId) }).ToList();
        canonical = canonical.Select(item => item with { ParentId = remap.GetValueOrDefault(item.ParentId, item.ParentId) }).ToList();
        var oldConstraintText = known.Values.Where(item => item.Kind == "Constraint")
            .Select(item => item.Description.Length > 0 ? item.Description : item.Title).ToHashSet(StringComparer.Ordinal);
        var constraints = profile.HardConstraints.Where(text => !oldConstraintText.Contains(text))
            .Concat(canonical.Where(item => item.Kind == "Constraint" && item.Status == "Selected" && item.Scope != "session")
                .Select(item => item.Description.Length > 0 ? item.Description : item.Title)).Distinct(StringComparer.Ordinal).ToList();
        var result = profile with { Goals = GoalPreferences.Normalize(goals), Suggestions = canonical, GoalReviewVersion = ReviewVersion,
            HardConstraints = constraints,
            Proposals = proposals.Count > 0 && remap.Any(pair => pair.Key != pair.Value) ? [] : profile.Proposals,
            Focus = profile.Focus is { } focus && goals.Any(goal => !goal.Rejected && goal.Id == remap.GetValueOrDefault(focus.GoalId, focus.GoalId))
                ? focus with { GoalId = remap.GetValueOrDefault(focus.GoalId, focus.GoalId) } : null };
        if (result.RelativeBalance && result.Goals.Any(goal => !goal.Rejected))
        {
            var minimum = Math.Max(1, result.Goals.Where(goal => !goal.Rejected).Min(goal => goal.Weight));
            result = result with { Goals = RelativeGoalBalance.Allocate(result.Goals, result.Goals.ToDictionary(goal => goal.Id, goal => Math.Clamp(goal.Weight / (double)minimum, 1, 2))) };
        }
        GoalPreferences.Validate(result); return result;
    }

    public static void Validate(IReadOnlyList<GoalSuggestion> suggestions)
    {
        if (suggestions is null || suggestions.Count > 128 || suggestions.Any(value => value is null
            || string.IsNullOrWhiteSpace(value.Id) || value.Id.Length > 100 || string.IsNullOrWhiteSpace(value.Title) || value.Title.Length > 200
            || !GameplayProgression.Timings.Contains(value.Timing) || value.Description is null || value.Description.Length > 4000 || value.SourceQuote is null || value.SourceQuote.Length > 4000
            || value.Reason is null || value.Reason.Length > 2000 || value.ParentId is null || value.ParentId.Length > 100
            || !Kinds.Contains(value.Kind)
            || value.GoalType != null && (Category(value) != "Weighted" || !GoalTypes.Values.Contains(value.GoalType))
            || value.Kind == "Avoidance" && (value.Complementary || value.Scope != "character"
                || value.Timing != "Both" || value.Title.Any(char.IsControl))
            || value.Scope is not ("player" or "character" or "session") || value.Origin is not ("Player" or "ExplicitStatement" or "Suggested")
            || value.Status is not ("Proposed" or "Selected" or "Rejected")
            || value.EquivalentIds is null || value.EquivalentIds.Count > 128 || value.EquivalentIds.Any(id => string.IsNullOrWhiteSpace(id) || id.Length > 100)
            || value.EquivalentIds.Distinct(StringComparer.Ordinal).Count() != value.EquivalentIds.Count
            || value.ReconciledFrom is null || value.ReconciledFrom.Count > 128)
            || suggestions.Select(value => value.Id).Distinct(StringComparer.Ordinal).Count() != suggestions.Count)
            throw new ProtocolException("Invalid structured goal suggestions.");
        if (suggestions.Sum(item => item.ReconciledFrom.Count) > 512)
            throw new ProtocolException("The retained goal-source history exceeds its limit.");
        foreach (var item in suggestions)
        {
            if (item.ReconciledFrom.Select(source => source?.Id).Distinct(StringComparer.Ordinal).Count() != item.ReconciledFrom.Count)
                throw new ProtocolException("Duplicate retained goal-source identity.");
            foreach (var source in item.ReconciledFrom)
            {
                if (source is null) throw new ProtocolException("Invalid retained goal source.");
                Validate([new(source.Id, source.Title, source.Description, source.Kind, source.Scope, source.Origin,
                    source.SourceQuote, source.Reason, source.Complementary, source.Status, source.ParentId) { GoalType = source.GoalType }]);
            }
        }
    }

    public static GoalPreferenceProfile Select(GoalPreferenceProfile profile, IReadOnlyList<GoalSuggestion> suggestions, string originalText)
    {
        Validate(suggestions);
        // Older local editors reconstruct rows; retain host-owned source history by stable identity.
        suggestions = suggestions.Select(item => profile.Suggestions.FirstOrDefault(old => old.Id == item.Id) is { } old
            ? item with { ReconciledFrom = old.ReconciledFrom.Concat(item.ReconciledFrom).DistinctBy(source => source.Id, StringComparer.Ordinal).ToList() }
            : item).ToList();
        Validate(suggestions);
        var selected = suggestions.Where(value => value.Status == "Selected" && value.Scope != "session" && value.Kind is "Goal" or "Objective" or "MandatoryObjective").ToList();
        var goals = selected.Select(value => profile.Goals.FirstOrDefault(goal => goal.Id == value.Id) is { } old
            ? old with { Timing = value.Timing, GoalType = value.GoalType ?? old.GoalType, Title = value.Title, Rejected = false, OriginalText = old.OriginalText.Length > 0 ? old.OriginalText : value.SourceQuote, Origin = value.Origin }
            : new WeightedGoal(value.Id, value.Title, 0, OriginalText: value.SourceQuote, Origin: value.Origin) { Timing = value.Timing, GoalType = value.GoalType }).ToList();
        // Keep explicit exclusions visible; zero weight remains a different choice.
        goals.AddRange(suggestions.Where(value => value.Status == "Rejected" && value.Kind is "Goal" or "Objective" or "MandatoryObjective")
            .Select(value => new WeightedGoal(value.Id, value.Title, 0, Rejected: true, OriginalText: value.SourceQuote, Origin: value.Origin)
                { Timing = value.Timing, GoalType = value.GoalType }));
        var result = profile with { Goals = GoalPreferences.Normalize(goals), Suggestions = suggestions.ToList(),
            HardConstraints = suggestions.Where(value => value.Status == "Selected" && value.Kind == "Constraint" && value.Scope != "session")
                .Select(value => value.Description.Length > 0 ? value.Description : value.Title).Concat(profile.HardConstraints.Where(text => !profile.Suggestions
                    .Any(old => old.Kind == "Constraint" && (old.Description.Length > 0 ? old.Description : old.Title) == text))).Distinct().ToList(),
            StructuredSelectionConfirmed = true, InitialGoalsTextHash = NavigationNetworks.Fingerprint(originalText) };
        if (result.RelativeBalance && result.Goals.Any(goal => !goal.Rejected))
        {
            var minimum = Math.Max(1, result.Goals.Where(goal => !goal.Rejected).Min(goal => goal.Weight));
            result = result with { Goals = RelativeGoalBalance.Allocate(result.Goals, result.Goals.ToDictionary(goal => goal.Id, goal => Math.Clamp(goal.Weight / (double)minimum, 1, 2))) };
        }
        GoalPreferences.Validate(result); return result;
    }
}
