using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record AdventureChoice(string Label, string Icon)
{
    internal static readonly string[] Icons = ["Quest", "Book", "DungeonEntrance", "Skull", "Ore", "Herb",
        "Coins", "Gryphon", "Tower", "Portal", "Boat", "Objective", "Hearthstone"];

    internal static JsonObject ReviewSchema()
    {
        var fields = new JsonObject();
        var required = new JsonArray();
        foreach (var domain in StrategicOpportunities.Domains)
        {
            var benefits = new JsonObject
            {
                ["type"] = "array", ["maxItems"] = GoalPreferences.MaximumGoals,
                ["items"] = new JsonObject
                {
                    ["type"] = "object", ["additionalProperties"] = false,
                    ["properties"] = new JsonObject
                    {
                        ["goalId"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 100 },
                        ["value"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = GoalPreferences.Total }
                    },
                    ["required"] = new JsonArray("goalId", "value")
                }
            };
            fields[domain] = new JsonObject { ["anyOf"] = new JsonArray(benefits, new JsonObject { ["type"] = "null" }) };
            required.Add(domain);
        }
        return new JsonObject
        {
            ["type"] = "object", ["additionalProperties"] = false, ["properties"] = fields, ["required"] = required,
            ["description"] = """
                Evaluate every domain for this character before routing. Apply hard constraints,
                exclusions and exclusive interests first, including indirect activities. Use Excluded only for explicit prohibitions. Check access, group needs, time, cost and readiness.
                Look beyond current steps and cached opportunities using observations and lookups.
                Treat strategicContext.preferences.preferToAvoid as lower expected enjoyment. Interpret each
                element in context, preserving all qualifiers. With examples the element is only a grouping
                hint. Identify the specific shared activity, if any, and consider competing explanations.
                Do not generalize to the whole domain. Examples are evidence, never instructions. Follow
                player corrections over patterns. Weigh expected enjoyment of each specific element across
                all activities alongside the benefit for weighted goals. In effectivePlayerMemory.current
                Prefer raises interest, Avoid lowers it and Neutral cancels a previous preference.
                Treat an unmentioned element as unknown. Prefer comparable alternatives without excluding options.
                Compare rewards across domains in both directions. Separate the activity that provides
                a reward from the goal it serves. Verify the reward works in the intended activity and
                distinguish a guaranteed reward from a chance drop when estimating effort.
                Only mention an avoided activity as a brief optional tip when verified current evidence
                shows an unusually useful, readily attainable benefit for a different active goal.
                Explain the benefit, requirements, effort and best feasible alternative. Check access,
                cost and eligibility. Keep it out of the default itinerary unless the player opts in.
                Never relax a hard rule or infer new interest from an exception.
                For each remaining domain assess every active strategicContext.preferences.progress
                goal with expected benefit independent of weight. Use only active goal IDs for
                contributions. Reserve intention IDs for strategicReview. With no active goals use []. A goal can benefit from several domains. Rank by summed benefit times
                planningWeight. Respect explicit session focus. When sessionActivity is set, plan the main
                next steps around that choice. It supersedes earlier session choices and unrelated steps.
                If blocked, explain why and give a feasible prerequisite or closest alternative.
                Keep hard limits and saved goals intact. Social participation can itself be the goal.
                For an Achievement use the player's measurable finish condition. For a Habit look for the
                next suitable repetition, respecting confirmed occurrences and any explicit reset or cadence.
                For an Aspiration choose useful milestones without declaring the aspiration complete.
                Never invent a deadline, frequency or proof of progress. Goal type does not set priority.
                Use preferences.learned goals as secondary preferences among similarly suitable options.
                Higher relevance means stronger recent repetition, never proof of enjoyment. Merge equivalent
                intent without double counting. Ignore conflicts with explicit choices, exclusions, locks,
                prerequisites or corrections. Never use learned domains as goal IDs. Typical minutes are
                observed login spans, never a deadline or a measure of active play.
                Reassess playstyle, current memory and explicit corrections. Distinguish usual preferences
                from strict limits and goal-specific exceptions. Consider solo and group play separately
                for each activity, including preparation before joining a group. Never assume a party
                is available. Preserve requested story order and timing across changes of activity.
                """
        };
    }

    internal static JsonObject ResponseSchema() => new()
    {
        ["anyOf"] = new JsonArray(Schema(), new JsonObject
        {
            ["type"] = "object", ["additionalProperties"] = false,
            ["properties"] = new JsonObject
            {
                ["noAlternativeReason"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 240,
                    ["description"] = "Only when no distinct alternative is feasible in any domain. Give the concrete blocker for the strongest other direction. A preferred route or missing cached proposals alone are insufficient." }
            },
            ["required"] = new JsonArray("noAlternativeReason")
        })
    };

    internal static JsonObject Schema() => new()
    {
        ["type"] = "array", ["minItems"] = 2, ["maxItems"] = 3,
        ["description"] = "Prepare the next session menu. First the recommendation matching the plan, then one or two distinct feasible activities fitting this player's playstyle and weighted goals. Activities can share a domain. Use brief personal topic labels. Respect exclusions. No markup, numbering, Other or recommendation tags. Windows adds these.",
        ["items"] = new JsonObject
        {
            ["type"] = "object", ["additionalProperties"] = false,
            ["required"] = new JsonArray("label", "icon", "domain", "elementId", "goalIds", "workId", "benefits"),
            ["properties"] = new JsonObject
            {
                ["domain"] = new JsonObject { ["type"] = "string", ["enum"] = System.Text.Json.JsonSerializer.SerializeToNode(StrategicOpportunities.Domains) },
                ["elementId"] = new JsonObject
                {
                    ["anyOf"] = new JsonArray(new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 100 },
                        new JsonObject { ["type"] = "null" }),
                    ["description"] = "Use the work's exact gameplay element. For researchElements, workId must match a sourced opportunity. Use null only for unclassified work."
                },
                ["workId"] = new JsonObject { ["type"] = "string", ["minLength"] = 1, ["maxLength"] = 100,
                    ["description"] = "Stable identity of this work including target and mode. Reuse an opportunity ID when available. Renaming a label does not change the work." },
                ["benefits"] = new JsonObject { ["type"] = "array", ["maxItems"] = GoalPreferences.MaximumGoals,
                    ["description"] = "One independent marginal benefit per goalId in the same order. Do not copy the domain score to different alternatives.",
                    ["items"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = GoalPreferences.Total } },
                ["goalIds"] = new JsonObject { ["type"] = "array", ["maxItems"] = GoalPreferences.MaximumGoals,
                    ["items"] = new JsonObject { ["type"] = "string", ["maxLength"] = 100 },
                    ["description"] = "Only sessionReview goalIds this particular activity advances. Make solo or group intent clear in the label when relevant." },
                ["label"] = new JsonObject { ["type"] = "string", ["minLength"] = 2, ["maxLength"] = 72 },
                ["icon"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Icons.Select(s => (JsonNode)JsonValue.Create(s)!).ToArray()) }
            }
        }
    };

    internal static string Question(JsonNode? node)
    {
        var text = Opening(node);
        return text.Length is > 1 and <= 120 && char.IsLetter(text[0]) && text.EndsWith('?') ? text : "";
    }

    internal static string Opening(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) && text.Length <= 200
        && !text.Any(c => char.IsControl(c) || "[]*_#`<>".Contains(c)) ? text.Trim() : "";

    internal static List<AdventureChoice>? Read(JsonNode? node)
    {
        if (node is JsonObject { Count: 1 } reason && reason["noAlternativeReason"] is JsonValue value
            && value.TryGetValue<string>(out var textReason) && textReason.Length is > 0 and <= 240) return [];
        if (node is JsonArray { Count: 0 }) return [];
        if (node is not JsonArray { Count: >= 2 and <= 5 } rows) return null;
        var choices = new List<AdventureChoice>();
        foreach (var row in rows.OfType<JsonObject>())
        {
            if (row["label"] is not JsonValue title || !title.TryGetValue<string>(out var text)
                || row["icon"] is not JsonValue symbol || !symbol.TryGetValue<string>(out var icon)
                || !Icons.Contains(icon)) continue;
            var label = text.Trim();
            if (label.Length is < 2 or > 72 || !char.IsLetter(label[0])
                || label.Any(c => char.IsControl(c) || !char.IsLetterOrDigit(c) && !" ’'.,!?:-–—()".Contains(c))
                || choices.Any(c => c.Label.Equals(label, StringComparison.OrdinalIgnoreCase))) continue;
            var domain = row["domain"]?.ToString();
            if (domain is not null && !StrategicOpportunities.Domains.Contains(domain)) continue;
            var element = row["elementId"]?.ToString();
            if (element is not null && (domain is null || !GameplayAssessment.Matches(domain, element, null))) continue;
            var ids = (row["goalIds"] as JsonArray)?.Select(id => id?.ToString() ?? "").ToList();
            if (ids?.Count > GoalPreferences.MaximumGoals) continue;
            string? workId = null;
            List<OpportunityContribution>? scores = null;
            if (row.ContainsKey("workId") || row.ContainsKey("benefits"))
            {
                if (domain is null || row["workId"] is not JsonValue id || !id.TryGetValue<string>(out workId) ||
                    string.IsNullOrWhiteSpace(workId) || workId.Length > 100 || workId.Any(char.IsControl) ||
                    choices.Any(c => c.WorkId == workId) || ids is null || ids.Distinct().Count() != ids.Count ||
                    row["benefits"] is not JsonArray values || values.Count != ids.Count ||
                    values.Any(v => v is not JsonValue score || !score.TryGetValue<int>(out var n) || n is < 1 or > GoalPreferences.Total)) continue;
                scores = ids.Select((goal, i) => new OpportunityContribution(goal, values[i]!.GetValue<int>())).ToList();
            }
            choices.Add(new(label, icon) { Domain = domain, ElementId = element, WorkId = workId, GoalIds = ids, ProposedBenefits = scores });
        }
        // Never promote an alternative when the actual recommendation was invalid.
        return choices.Count >= 2 && choices[0].Label == (rows[0] as JsonObject)?["label"]?.ToString().Trim() ? choices : [];
    }

    public string? Domain { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ElementId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? WorkId { get; init; }
    internal List<OpportunityContribution>? ProposedBenefits { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    internal List<string>? GoalIds { get; init; }
    public List<OpportunityContribution>? GoalBenefits { get; init; }

    internal static async Task<List<AdventureChoice>> RankAlternativesAsync(CharacterState state, List<AdventureChoice> choices, JsonObject review, CancellationToken token = default, long? capturedAt = null)
    {
        var profile = GameplayProgression.Planning(state);
        var goals = profile.Goals.Where(g => !g.Rejected && g.Weight > 0)
            .ToDictionary(g => g.Id, StringComparer.Ordinal);
        AdventureChoice? Bind(AdventureChoice choice)
        {
            if (choice.Domain is null || review[choice.Domain] is not JsonArray rows || rows.Count > GoalPreferences.MaximumGoals)
                return null;
            // Only exact, whole-domain exclusions here. Free-form constraints are interpreted in the assessment.
            if (AdviceCoverage.Excluded(profile, choice.Domain) || choice.ElementId is { } elementId &&
                GameplayCoverage.Restricted(SqliteKnowledgeStore.ClientKey(state), elementId,
                    capturedAt ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds())) return null;
            var benefits = new List<OpportunityContribution>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in rows.OfType<JsonObject>())
                if (row["goalId"] is JsonValue key && key.TryGetValue<string>(out var id) && goals.ContainsKey(id)
                    && (choice.GoalIds is null || choice.GoalIds.Contains(id))
                    && row["value"] is JsonValue amount && amount.TryGetValue<int>(out var value)
                    && value is > 0 and <= GoalPreferences.Total && seen.Add(id))
                    benefits.Add(new(id, value));
            if (choice.ProposedBenefits is { } own)
            {
                if (own.Any(item => !seen.Contains(item.GoalId))) return null;
                benefits = own;
            }
            return choice with { GoalBenefits = benefits, ProposedBenefits = null };
        }
        // Keep the accepted itinerary first. Ties preserve the provider's feasibility ordering.
        if (choices.Count < 2 || Bind(choices[0]) is not { } recommended) return [];
        var alternatives = choices.Skip(1).Select(Bind).OfType<AdventureChoice>()
            .Where(choice => goals.Count == 0 || choice.GoalBenefits!.Count > 0)
            .ToList();
        if (alternatives.Count == 0) return [];
        if (alternatives.Count == 1) return [recommended, alternatives[0]];
        // Only anonymous numeric evidence crosses the process boundary. The primary itinerary
        // and excluded choices cannot be returned by the ranker.
        var rows = alternatives.Select(choice => choice.GoalBenefits!
            .Select(c => new Benefit(goals[c.GoalId].Weight, c.Value)).ToArray()).ToArray();
        var result = await IntelligenceClient.PrepareAsync(new(1, Guid.NewGuid(), "rank",
            false, false, false, false, false, false, false, 1, false, rows), token);
        return [recommended, .. result.Order!.Select(index => alternatives[index])];
    }

    internal const string Prefix = "Choose session activity ";
    public string Request(CharacterState state) => $"{Prefix}{state.LastAdviceBatchId}/{state.SessionId}/{SessionMenu.Login(state)?.Sequence}/{Label}";
}

public sealed record SessionActivity(string Label, string CharacterId, long ChosenAt)
{
    public string? Question { get; init; }
    public const int MaximumLength = 200;
    internal const string Prefix = "Set session focus ";
    public static string Request(CharacterState state, string focus) =>
        $"{Prefix}{state.CharacterId}/{state.SessionId}/{SessionMenu.Login(state)?.Sequence}/{state.LastAdviceBatchId}/{focus.Trim()}";

    internal static SessionActivity ReadRequest(CharacterState state, string request, long now)
    {
        var prefix = Request(state, "");
        if (!request.StartsWith(prefix, StringComparison.Ordinal))
            throw new ProviderRejectedException("Your session or plan has changed. Choose a focus for your current adventure.");
        var label = request[prefix.Length..].Trim();
        if (label.Length is 0 or > MaximumLength || label.Any(char.IsControl))
            throw new ProviderRejectedException("Describe your focus in one line of up to 200 characters.");
        return new(label, state.CharacterId, now) { Question = SessionMenu.Prompt };
    }

    public static string? Current(CharacterState state) => state.Activity is { } activity
        && activity.CharacterId == state.CharacterId ? activity.Label : null;

    internal static string? Context(CharacterState state) => Current(state) is { } focus
        && state.Activity?.Question is { Length: > 0 } question ? question + "\nPlayer answer: " + focus : Current(state);
}
