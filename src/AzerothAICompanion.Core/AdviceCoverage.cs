using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

internal static class AdviceCoverage
{
    // Match only the existing whole-domain preference format. The model interprets
    // free text, exceptions and combined constraints in the captured player context.
    internal static bool Excluded(GoalPreferenceProfile profile, string domain) =>
        profile.HardConstraints.Any(rule => rule.Trim().TrimEnd('.').Equals("Avoid " + domain, StringComparison.OrdinalIgnoreCase));

    internal static void Bind(JsonObject fields, JsonObject definitions, JsonObject domains,
        string[] goals, GoalPreferenceProfile profile)
    {
        static JsonObject Skip() => new() { ["type"] = "string", ["enum"] = new JsonArray("Excluded") };
        foreach (var domain in StrategicOpportunities.Domains)
            domains[domain] = Excluded(profile, domain) ? Skip() : new JsonObject
            {
                ["anyOf"] = new JsonArray(Skip(), new JsonObject { ["$ref"] = "#/$defs/domainReview" })
            };

        var domainReview = definitions["domainReview"]!;
        domainReview["properties"]!["decision"] = new JsonObject
        {
            ["type"] = "string",
            ["enum"] = new JsonArray("Ready", "Preparation", "Tradeoff", "Irrelevant", "MissingObservation",
                "PublicGap", "Inconclusive"),
            ["description"] = "Ready or Preparation means actionable this session. Tradeoff requires a concrete competing constraint. Irrelevant requires no goal benefit. MissingObservation means private character state only. For missing public facts search before deferring. Inconclusive requires a completed search and decisionSource -1."
        };
        domainReview["required"]!.AsArray().Add("decision");

        var independent = fields["independentReview"]!;
        void Add(string name, JsonObject spec)
        {
            independent["properties"]![name] = spec;
            independent["required"]!.AsArray().Add(name);
        }
        Add("continuation", new JsonObject
        {
            ["type"] = "string",
            ["enum"] = new JsonArray("Complete", "Limit", "Constraint", "PublicGap", "Inconclusive"),
            ["description"] = "Complete if all useful actions included. Limit only at the configured maximum. For Constraint identify the best omitted follow-up and specific blocker in reason. For PublicGap resolve missing public facts now. Inconclusive only after completed search."
        });
        if (goals.Length == 0) return;
        var properties = new JsonObject();
        foreach (var id in goals)
            properties[id] = new JsonObject
            {
                ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 220,
                ["description"] = "Name relevant active quest IDs or other observations and a concrete action or preparation, or the specific blocker. A missing party alone never rules out preparation."
            };
        Add("goalCoverage", new JsonObject
        {
            ["type"] = "object", ["properties"] = properties, ["additionalProperties"] = false,
            ["required"] = new JsonArray(goals.Select(g => (JsonNode?)JsonValue.Create(g)).ToArray())
        });
    }

    internal static string[] Inspect(JsonObject answer, CharacterState state, bool searched)
    {
        if (answer["sessionReview"] is not JsonObject review || answer["independentReview"] is not JsonObject checks ||
            answer["itinerary"] is not JsonArray actions || !checks.ContainsKey("continuation")) return [];
        var profile = GameplayProgression.Planning(state);
        var selected = actions.OfType<JsonObject>().SelectMany(a =>
            (a["supportingOpportunities"] as JsonArray ?? []).OfType<JsonObject>()
                .Select(o => o["domain"]?.ToString()).Append(a["selectedOpportunity"]?["domain"]?.ToString()))
            .OfType<string>().ToHashSet(StringComparer.Ordinal);
        var gaps = new List<string>();
        var room = actions.Count < MainAdvice.Limit(state);
        foreach (var domain in StrategicOpportunities.Domains)
        {
            if (Excluded(profile, domain) || review[domain] is JsonValue skip && skip.ToString() == "Excluded")
            {
                if (selected.Contains(domain)) throw new ProtocolException("A selected activity is excluded.");
                continue;
            }
            if (review[domain] is not JsonObject row) continue; // Structural validation belongs to Expand.
            var decision = row["decision"]?.ToString();
            if (decision == "PublicGap" || decision == "Inconclusive" && (!searched || row["decisionSource"]?.ToString() != "-1"))
                gaps.Add($"Resolve missing public facts for {domain} with applicable evidence or live search.");
            else if (room && (decision is "Ready" or "Preparation") && !selected.Contains(domain))
                gaps.Add($"Include the useful {domain} action or identify its concrete tradeoff.");
        }
        foreach (var goal in profile.Goals.Where(g => !g.Rejected && g.Weight > 0).Select(g => g.Id))
            if (string.IsNullOrWhiteSpace(checks["goalCoverage"]?[goal]?.ToString()))
                gaps.Add($"Review active goal {goal} against the quest log and preparation.");
        if (answer["journeyReview"]?["quests"] is JsonObject quests)
            gaps.AddRange(QuestGaps(quests, profile, room, searched));
        var continuation = checks["continuation"]?.ToString();
        if (continuation == "PublicGap" || continuation == "Inconclusive" && !searched)
            gaps.Add("Resolve the best follow-up's missing public facts with targeted research.");
        else if (room && (continuation == "Limit" || continuation == "Complete" && actions.Count <= 1 &&
                 actions.OfType<JsonObject>().Any(a => a["requirements"] is JsonArray { Count: > 0 }) &&
                 state.Plan.ObservedSteps(state with { Telemetry = null }).Select(s => s.QuestId).Distinct().Take(2).Count() > 1))
            gaps.Add("Compare separate observed stops in sequence. Include compatible follow-ups or explain the limiting constraint.");
        return gaps.ToArray();
    }

    internal static IEnumerable<string> QuestGaps(JsonObject quests, GoalPreferenceProfile profile,
        bool room, bool searched)
    {
        var active = profile.Goals.Where(g => !g.Rejected && g.Weight > 0).ToArray();
        var followUps = new List<(int Id, long Benefit)>();
        var missing = new List<int>();
        var incomplete = new List<int>();
        foreach (var (key, value) in quests)
        {
            if (!int.TryParse(key, out var id) || value is not JsonObject row) continue;
            var timing = row["timing"]?.ToString();
            if (timing == "Excluded") continue;
            long score = 0;
            if (active.Length > 0)
            {
                if (row["benefits"] is not JsonObject scores || scores.Count != active.Length ||
                    active.Any(g => scores[g.Id] is not JsonValue v || !v.TryGetValue<int>(out var n)
                        || n < 0 || n > GoalPreferences.Total))
                {
                    incomplete.Add(id);
                    continue;
                }
                score = active.Sum(g => (long)g.Weight * scores[g.Id]!.GetValue<int>());
            }
            if (timing == "PublicGap" || timing == "Inconclusive" && !searched) missing.Add(id);
            else if (room && row["role"]?.ToString() == "Deferred" && timing is "Shared" or "Separate")
                followUps.Add((id, score));
        }
        if (incomplete.Count > 0) yield return "Complete active goal scores for quests " + string.Join(", ", incomplete);
        if (missing.Count > 0) yield return "Resolve public questions for quests " + string.Join(", ", missing);
        if (followUps.Count > 0)
            yield return "Sequence or combine viable deferred quests, highest weighted benefit first, subject to costs and constraints: "
                + string.Join(", ", followUps.OrderByDescending(x => x.Benefit).Select(x => x.Id));
    }

    internal static bool MissingDestination(CharacterState state, ItineraryAction action) =>
        action.RequiresDestination && action.DestinationKeys.Count == 0 &&
        !LocalNavigationPlanner.ObservedDestinations(state, action).Any(d => !d.PartialAction);

    internal static Recommendation Prefer(Recommendation first, Recommendation second)
    {
        if (second.ReviewGaps.Length >= first.ReviewGaps.Length || second.DestinationUnresolved ||
            second.UnresolvedBindings || string.IsNullOrWhiteSpace(second.Text)) return first;
        var before = first.Advice?.Itinerary?.Actions ?? [];
        var after = second.Advice?.Itinerary?.Actions ?? [];
        var requirements = after.SelectMany(a => a.Requirements).ToHashSet();
        if (after.Count < before.Count || before.SelectMany(a => a.Requirements).Any(r => !requirements.Contains(r)))
            return first;
        var retained = second.StrategyResponse?.Opportunities.Where(o => o.AdviceStep > 0)
            .Select(o => o.Domain).ToHashSet() ?? [];
        if (first.StrategyResponse?.Opportunities.Any(o => o.AdviceStep > 0 && !retained.Contains(o.Domain)) == true)
            return first;
        return second;
    }
}
