using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>A soft, character-specific preference. Its weight never spends the goal budget.</summary>
public sealed record GameplayInterest(string DomainId, int Weight, string SourceQuote)
{
    public string ElementId { get; init; } = "";
    public string ActivityId { get; init; } = "";
    public string Condition { get; init; } = "";
    public string Origin { get; init; } = "ExplicitStatement";
    public bool Removed { get; init; }
}

public static class GameplayInterests
{
    internal const string Source = "Gameplay interests";
    public const int Limit = 64;
    public const int ConditionLimit = 200;
    private static readonly int[] Weights = [-1, 1, 2, 3];
    public static string Label(int weight) => weight switch
    {
        -1 => "Prefer to avoid", 1 => "Some interest", 2 => "Enjoy", 3 => "Favourite",
        _ => throw new ProtocolException("Unknown interest level.")
    };

    // The setup schema and validator share one list of valid paths. A child cannot be
    // assigned to an unrelated parent. Loading older profiles retains retired paths.
    private static readonly Lazy<Dictionary<string, string>> Targets = new(() =>
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var domain in GameplayCatalog.Domains)
        {
            labels.Add(domain.Id, domain.Name);
            foreach (var element in GameplayCatalog.Elements.Where(e => e.DomainId == domain.Id))
            {
                var prefix = domain.Id + "/" + element.Id;
                labels.Add(prefix, element.Name);
                foreach (var activity in GameplayCatalog.Activities.Where(a => a.ElementId == element.Id))
                    labels.Add(prefix + "/" + activity.Id, activity.Name);
            }
        }
        return labels;
    });

    private static string Path(GameplayInterest item) => item.DomainId
        + (item.ElementId.Length == 0 ? "" : "/" + item.ElementId)
        + (item.ActivityId.Length == 0 ? "" : "/" + item.ActivityId);
    public static string Name(GameplayInterest item) => Targets.Value.GetValueOrDefault(Path(item), Path(item));
    public static string Summary(GameplayInterest item) => Name(item) + " · " + Label(item.Weight)
        + (item.Condition.Length == 0 ? "" : " · " + item.Condition);

    internal static JsonObject Schema() => new()
    {
        ["type"] = "array", ["maxItems"] = 16,
        ["description"] = """
            Extract only interests and dislikes explicitly expressed in this player's description.
            Map a broad preference to the domain alone. For a specific element or activity choose
            only its exact path. Preserve conditions and exceptions. Never infer enjoyment from a
            desired reward, a goal, a suggestion or silence. Never require a goal for an interest.
            Leave ambiguous interests out. Use [] if none. Do not duplicate these as Avoidance goals.
            """ + " Domains: " + string.Join(", ", GameplayCatalog.Domains.Select(d => d.Id + " " + d.Name)),
        ["items"] = new JsonObject
        {
            ["type"] = "object", ["additionalProperties"] = false,
            ["properties"] = new JsonObject
            {
                ["target"] = new JsonObject { ["type"] = "string", ["enum"] = JsonSerializer.SerializeToNode(Targets.Value.Keys) },
                ["weight"] = new JsonObject { ["type"] = "integer", ["enum"] = JsonSerializer.SerializeToNode(Weights),
                    ["description"] = string.Join(", ", Weights.Select(w => w + " " + Label(w))) + ". Use Constraint for a hard limit instead." },
                ["sourceQuote"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 1000,
                    ["description"] = "Exact excerpt including the player's preference and conditions." },
                ["condition"] = new JsonObject { ["type"] = "string", ["maxLength"] = ConditionLimit,
                    ["description"] = "Exact qualifying words from sourceQuote, or empty when unconditional." }
            },
            ["required"] = new JsonArray("target", "weight", "sourceQuote", "condition")
        }
    };

    internal static List<GameplayInterest> Parse(JsonArray rows, string description)
    {
        if (rows.Count > 16) throw new ArgumentException("Too many interests in a single batch.");
        var items = new List<GameplayInterest>();
        foreach (var row in rows)
        {
            if (row is not JsonObject { Count: 4 } obj || obj["target"]?.GetValue<string>() is not { } target
                || !Targets.Value.ContainsKey(target) || obj["weight"] is not JsonValue number || !number.TryGetValue<int>(out var weight)
                || obj["sourceQuote"]?.GetValue<string>() is not { } quote || obj["condition"]?.GetValue<string>() is not { } condition)
                throw new ArgumentException("Invalid gameplay interest proposal.");
            var ids = target.Split('/');
            items.Add(new(ids[0], weight, quote) { ElementId = ids.ElementAtOrDefault(1) ?? "",
                ActivityId = ids.ElementAtOrDefault(2) ?? "", Condition = condition });
        }
        ValidateProposals(items, description);
        return items;
    }

    private static void ValidateProposals(IReadOnlyList<GameplayInterest> items, string description)
    {
        Validate(items);
        if (items.Any(i => i.Removed || i.Origin != "ExplicitStatement" || !Targets.Value.ContainsKey(Path(i))
            || !description.Contains(i.SourceQuote, StringComparison.Ordinal)
            || !i.SourceQuote.Contains(i.Condition, StringComparison.Ordinal)))
            throw new ProtocolException("Use an exact quote from this description for each interest and condition.");
    }

    internal static void Validate(IReadOnlyList<GameplayInterest> items)
    {
        static bool Invalid(string? id) => id is null || id.Length > 100 || id.Any(c => c == '/' || char.IsControl(c));
        if (items is null || items.Count > Limit || items.Any(i => i is null || Invalid(i.DomainId) || string.IsNullOrWhiteSpace(i.DomainId)
            || Invalid(i.ElementId) || Invalid(i.ActivityId) || i.ActivityId.Length > 0 && i.ElementId.Length == 0
            || !Weights.Contains(i.Weight) || i.Origin is not ("Player" or "ExplicitStatement")
            || string.IsNullOrWhiteSpace(i.SourceQuote) || i.SourceQuote.Length > 1000
            || i.Condition is null || i.Condition.Length > ConditionLimit || i.Condition.Any(char.IsControl)
            || i.Condition != i.Condition.Trim()))
            throw new ProtocolException("Invalid gameplay interests.");
        if (items.Where(i => !i.Removed).GroupBy(i => (Path(i), i.Condition.ToUpperInvariant())).Any(g => g.Count() > 1))
            throw new ProtocolException("Keep one preference for each activity and condition.");
    }

    internal static GoalPreferenceProfile Merge(GoalPreferenceProfile profile,
        IReadOnlyList<GameplayInterest> proposals, string description)
    {
        ValidateProposals(proposals, description);
        var merged = profile.Interests.ToList();
        foreach (var next in proposals)
        {
            // Keep manual refinements and removals when the same evidence is analysed again.
            if (profile.Interests.Any(old => old.Origin == "Player" && Path(old) == Path(next)
                && old.SourceQuote == next.SourceQuote)) continue;
            var index = merged.FindIndex(old => Path(old) == Path(next)
                && old.Condition.Equals(next.Condition, StringComparison.OrdinalIgnoreCase));
            if (index < 0) merged.Add(next);
            else merged[index] = next;
        }
        Validate(merged);
        return profile with { Interests = merged };
    }

    private static IEnumerable<string> Topics(GameplayInterest item)
    {
        if (item.Condition.Length != 0) yield break;
        yield return Name(item);
        yield return item.ActivityId.Length > 0 ? item.ActivityId : item.ElementId.Length > 0 ? item.ElementId : item.DomainId;
    }

    internal static IEnumerable<string> EditedTopics(GoalPreferenceProfile before, GoalPreferenceProfile after) =>
        before.Interests.Except(after.Interests).Concat(after.Interests.Except(before.Interests)).SelectMany(Topics);

    internal static IEnumerable<GameplayInterest> Current(CharacterState state, long now)
    {
        if (state.Preferences.IsBankAlt || state.Preferences.GoalPreferences.Interests.Count == 0) yield break;
        var corrections = ActivityPreferences.Stated(state, now).Select(e => e.Topic.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in state.Preferences.GoalPreferences.Interests)
            if (!item.Removed && Targets.Value.ContainsKey(Path(item)) && !Topics(item).Any(corrections.Contains))
                yield return item;
    }

    public static int? LegacyFit(CharacterState state, long now, string legacyKey) =>
        GameplayCatalog.DomainFor(legacyKey) is { } domain
            ? Fit(state, now, domain, GameplayCatalog.ElementFor(legacyKey)) : null;

    // Resolve only exact, unconditional matches locally. Context-specific exceptions
    // are assessed in the existing turn and never generalized to a whole category.
    public static int? Fit(CharacterState state, long now, string domainId, string? elementId = null, string? activityId = null)
    {
        if (state.Preferences.IsBankAlt || state.Preferences.GoalPreferences.Interests.Count == 0 && state.PlayerMemory.Count == 0) return null;
        var path = new GameplayInterest(domainId, 1, "") { ElementId = elementId ?? "", ActivityId = activityId ?? "" };
        if (!Targets.Value.ContainsKey(Path(path))) return null;
        var stated = ActivityPreferences.Stated(state, now).ToList();
        while (true)
        {
            var topics = Topics(path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var correction = stated.LastOrDefault(e => topics.Contains(e.Topic.Trim()));
            if (correction != null) return correction.ActivityPreference switch { "Avoid" => -1, "Prefer" => 2, _ => null };
            var matches = state.Preferences.GoalPreferences.Interests.Where(i => !i.Removed && Path(i) == Path(path)).ToList();
            if (matches.Count > 0) return matches.Count == 1 && matches[0].Condition.Length == 0 ? matches[0].Weight : null;
            if (path.ActivityId.Length > 0) path = path with { ActivityId = "" };
            else if (path.ElementId.Length > 0)
                path = path with { ElementId = GameplayCatalog.Elements.Single(e => e.Id == path.ElementId).ParentId ?? "" };
            else return null;
        }
    }

    internal static object? Context(CharacterState state, long now, int offset = 0, int limit = Limit)
    {
        if (state.Preferences.IsBankAlt || state.Preferences.GoalPreferences.Interests.Count == 0) return null;
        var current = Current(state, now).ToList();
        return current.Count == 0 ? null : new
        {
            Total = current.Count,
            Items = current.Skip(offset).Take(limit).Select(i => new { Target = Path(i), Name = Name(i), i.Weight, i.Condition }),
            Policy = "1 some interest, 2 enjoy, 3 favourite, -1 prefer to avoid. Compare similar options using the most specific applicable interest once. Respect conditions and explicit corrections. Absence is unknown. Interests never establish goals, progress or access. Keep avoided work out of the default plan unless chosen. Only offer a useful optional tip under the existing avoidance policy."
        };
    }
}
