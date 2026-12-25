using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

internal sealed class ResearchCheck
{
    private readonly HashSet<string> results = new(StringComparer.Ordinal);
    private bool completed;
    internal bool Contains(string url) => results.Contains(url);

    internal static JsonObject VerificationTool() => JsonNode.Parse("""
        {"type":"function","name":"check_search_sources","description":"Check proposed exact URLs against completed web results for this turn. Returns observed and, with a known client, usableEdition flags per URL. Exclude every false match. No network access. A match proves retrieval only, never applicability.","inputSchema":{"type":"object","properties":{"urls":{"type":"array","minItems":1,"maxItems":24,"items":{"type":"string","minLength":1,"maxLength":500}}},"required":["urls"],"additionalProperties":false}}
        """)!.AsObject();

    internal const string DevelopmentGuidance = """
        In progression advice and directly relevant Chat answers, use development as the current
        observation summary. For each confirmed unspent talent balance, compare purchasable choices
        against allocated ranks, role and goals. Look up talents/allocatedNodes and talents/purchasableEntries
        for costs and prerequisites and verify effects for the current client. When selected by
        the weighted review, give one eligible rank and its benefit once in the relevant action.
        Never infer a balance from choice counts or spend points with staged or conflicting evidence.
        An available point is an independent decision. Check actual choices before deciding
        relevance. For a useful upgrade name the talent, next rank and specific effect for this
        character. Verify missing public effects by spell identity rather than guessing from IDs.
        For every learned profession, compare skill, training cap and local requirements with the route.
        For worthwhile progress name a specific eligible practice, recipe or training action,
        its requirements and a sensible time or place. Check known inputs and the spending reserve.
        Evaluate feasible alternatives even when a trainer is unobserved. Avoid generic reminders.
        Suggest nearby practice only when reachable, suitable and capable of improving the observed skill.
        At cap require a separate concrete benefit such as a needed material or objective. Use recipes
        independently of trainer offers. Give actionable additions only, without skill recaps or caveats.
        In advice, empty panel strings retain old prose. Use [clear] for obsolete or redundant panels.
        """;

    internal const string ChatGuidance = """
        For an external game rule, requirement or recommendation not established by current
        supplied evidence, perform live web search in this turn before composing the answer.
        A local lookup or check_search_sources is not a web search. Before finalizing use
        check_search_sources when available for every live citation. Copy the complete URL from
        a matching result verbatim. Never edit paths to change editions or infer a calculator,
        parent or canonical URL. For a false match use a verified applicable result or omit the
        unsupported claim. Use Live only with a matching result.
        If no search completes, do not claim Inconclusive. Answer the parts established by
        character observations in the player's language, flag only decision-critical gaps,
        omit guesses, pins and external claims, and use Local with empty sources.
        Reserve Inconclusive for completed searches that did not establish the requested fact.
        """;

    // A rejected reply may identify a relevant observation, never supply its value or prose.
    internal static string ChatFailure(CharacterState context, string reply)
    {
        var ranks = ObservedSkills.Read(context)
            .Where(s => s.Name is { Length: > 0 and <= 100 } name && !name.Any(char.IsControl)
                && s.Cap is > 0 && s.Rank <= s.Cap)
            .Select(s => $"{s.Name} {s.Rank}/{s.Cap}")
            .Where(value => reply.Contains(value, StringComparison.OrdinalIgnoreCase))
            .Distinct().Take(3).ToArray();
        return ranks.Length == 0 ? "Try the question again to refresh the search." : string.Join(", ", ranks) + ".";
    }

    internal const string Guidance = """
        A search can return relevant pages without resolving every destination. Cite the exact
        pages consulted. Use Live for supported actions even if another destination remains open.
        Before deferring the whole itinerary, check independent hand-ins and local objectives
        separately using observed quest details and applicable sources within this turn.
        Before finalizing live research, use check_search_sources in batches to verify the exact
        result URLs you intend to cite. Keep URLs verbatim including query strings and fragments.
        A match confirms retrieval only. Verify relevance, edition, build, phase and eligibility separately.
        Check each activity independently. For a missing match find an applicable observed source or defer
        only the unsupported activity and its dependents. Rebuild numbering, goal links, quest decisions,
        shared stops, time and costs around the remaining supported work. Preserve all domain reviews.
        Omit unverified pins, claims and unused references. Never relabel external facts as local.
        In each selected or supporting opportunity use sourceNumbers for its 1-based positions in sources.
        Use [] only for work grounded entirely in supplied observations or explicit player intent.
        """;

    internal static bool RetainDestinations(CharacterState state, JsonObject? answer, long now)
    {
        if (answer?["itinerary"] is not JsonArray { Count: 0 }) return false;
        if (answer["researchCheck"]?.ToString() == "Inconclusive"
            && answer["independentReview"]?["blockedByMissingDestination"]?.GetValue<bool>() == true) return true;
        // A local-only review may overlook a usable quest stop even when it reports
        // no blockers. Keep the prior result only for unfinished, still observed work.
        if (answer["sessionReview"] is JsonObject domains && domains.Any(d =>
                d.Value is JsonObject candidate && candidate["decision"]?.ToString() is "Ready" or "Preparation")
            && NextStepChecklist.Current(state, now).Any(check => check.CompletedAt is null)) return true;
        if (answer["researchCheck"]?.ToString() is not ("Local" or "Inconclusive") || state.RequestedSteps.Count != 0
            || string.IsNullOrWhiteSpace(state.Advice.NextSteps)) return false;
        var observed = state.Plan.ObservedSteps(state).Select(step => new StepQuestRequirement(step.QuestId, step.Phase)).ToHashSet();
        return observed.Count > 0 && NextStepChecklist.Current(state, now).Any(check =>
            check.CompletedAt is null && check.Requirements.Count > 0 && check.Requirements.All(observed.Contains));
    }

    internal object CheckUrls(JsonObject arguments, string? clientKey = null)
    {
        if (arguments.Count != 1 || arguments["urls"] is not JsonArray { Count: >= 1 and <= 24 } urls)
            throw new ArgumentException();
        var values = urls.Select(node => node?.GetValue<string>() ?? throw new ArgumentException()).ToArray();
        if (values.Any(url => url.Length is < 1 or > 500 || url.Any(char.IsControl))) throw new ArgumentException();
        lock (results)
        {
            var observed = values.Select(results.Contains).ToArray();
            if (clientKey is null) return new { observed };
            bool Allowed(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https" && !GameProduct.ConflictingSource(uri, GameProduct.RetailKey(clientKey));
            var usableEdition = values.Select(url => results.Contains(url) && Allowed(url)).ToArray();
            return new
            {
                observed, usableEdition,
                eligibleUrls = values.Where((url, index) => usableEdition[index]).Distinct(StringComparer.Ordinal).ToArray(),
                alternativesToCheck = usableEdition.All(x => x) ? [] :
                    results.Where(Allowed).TakeLast(12).ToArray()
            };
        }
    }

    // Validate before expanding the wire format, while source positions and activity ownership are intact.
    // No claim, pin or opportunity is manufactured from an index.
    internal void CheckActivities(JsonObject answer, bool mapSearch, Action<string, object>? trace = null)
    {
        if (!mapSearch && answer["itinerary"] is JsonArray { Count: 0 }
            && answer["independentReview"] is JsonObject review
            && review["blockedByMissingDestination"] is JsonValue missing
            && missing.TryGetValue<bool>(out var blocked) && blocked && !completed)
            throw new ProtocolException("No search completed for the missing destination. Previous guidance is retained.");
        if (answer["sources"] is not JsonArray citations) return;
        if (!mapSearch && answer["sessionReview"] is JsonObject domains)
        {
            if (answer["abandonQuestIds"] is JsonArray { Count: > 0 } abandon)
            {
                var evidence = answer["independentReview"]?["cleanupSources"] as JsonArray;
                if (answer["questAdvice"]?.ToString().Trim() is null or "" or "[clear]" ||
                    evidence is null || abandon.Any(id => !evidence.OfType<JsonObject>().Any(link =>
                        JsonNode.DeepEquals(id, link["questId"]) && link["sourceNumber"] is JsonValue number &&
                        number.TryGetValue<int>(out var i) && i > 0 && i <= citations.Count &&
                        Contains(citations[i - 1]?["url"]?.ToString() ?? ""))))
                    throw new ProtocolException("Quest cleanup requires an explanation and verified research for each quest.");
            }
            foreach (var (domain, row) in domains)
            {
                if (row is not JsonObject assessment || !assessment.ContainsKey("decisionSource")) continue;
                if (assessment["decisionSource"] is not JsonValue source || !source.TryGetValue<int>(out var index) ||
                    index < -1 || index > citations.Count || (index == -1 && !completed))
                    throw new ProtocolException("Missing evidence for a domain decision.");
                // Validate() checks exact live or reusable URLs across the entire turn.
                trace?.Invoke("Domain source check", new { domain, index,
                    live = index > 0 && Contains(citations[index - 1]?["url"]?.ToString() ?? "") });
            }
        }
        if (mapSearch && answer["researchCheck"]?.ToString() == "Live" && answer["mapPins"] is JsonArray { Count: > 0 } pins)
        {
            // Map search has no shared plan, prose or spend. Only project individually evidenced rows.
            var live = citations.OfType<JsonObject>().Select(c => c["url"]?.ToString())
                .OfType<string>().Where(Contains).ToHashSet(StringComparer.Ordinal);
            var keep = pins.OfType<JsonObject>().Where(p => p["sourceUrl"] is JsonValue value &&
                value.TryGetValue<string>(out var url) && live.Contains(url)).ToArray();
            if (live.Count == 0) throw new ProtocolException("No map source has matching research evidence.");
            trace?.Invoke("Map source check", new { submitted = pins.Count, retained = keep.Length, observed = live.Count });
            answer["mapPins"] = new JsonArray(keep.Select(p => p.DeepClone()).ToArray());
            answer["sources"] = new JsonArray(citations.OfType<JsonObject>()
                .Where(c => c["url"] is JsonValue value && value.TryGetValue<string>(out var url) && live.Contains(url))
                .Select(c => c.DeepClone()).ToArray());
        }
        if (answer["itinerary"] is not JsonArray actions) return;
        var step = 0;
        foreach (var action in actions.OfType<JsonObject>())
        {
            step++;
            Check(action["selectedOpportunity"] as JsonObject);
            if (action["supportingOpportunities"] is JsonArray others)
                foreach (var member in others.OfType<JsonObject>()) Check(member);
        }
        void Check(JsonObject? member)
        {
            if (member is null || !member.Remove("sourceNumbers", out var binding)) return; // Legacy wire format.
            if (binding is not JsonArray numbers) throw new ProtocolException("Invalid activity source list.");
            var distinct = new HashSet<int>();
            foreach (var node in numbers)
                if (node is not JsonValue number || !number.TryGetValue<int>(out var index) ||
                    index < 1 || index > citations.Count || !distinct.Add(index) ||
                    citations[index - 1]?["url"] is not JsonValue value || !value.TryGetValue<string>(out var url) ||
                    !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
                    throw new ProtocolException($"Invalid source reference for activity at step {step}.");
            // Cached eligibility and the complete source list are still checked by Validate.
            trace?.Invoke("Activity source check", new { step, domain = member["domain"]?.ToString(),
                positions = distinct, live = distinct.Count(i => Contains(citations[i - 1]!["url"]!.ToString())) });
        }
    }


    internal static void AddSchema(JsonObject schema)
    {
        if (schema["properties"]?["independentReview"] is JsonObject independent)
        {
            independent["properties"]!["cleanupSources"] = JsonNode.Parse("""
                {"type":"array","maxItems":128,"description":"Empty unless advising abandonment. For each Abandon ID link the exact live citation verifying standalone status and consequences. Defer uncertain cases.",
                 "items":{"type":"object","additionalProperties":false,"properties":{"questId":{"type":"integer","minimum":1},"sourceNumber":{"type":"integer","minimum":1}},"required":["questId","sourceNumber"]}}
                """);
            independent["required"]!.AsArray().Add("cleanupSources");
        }
        if (schema["$defs"]?["domainReview"] is JsonObject review)
        {
            // Put citations before per-goal options that reference them by number. Keep the
            // original session-first contract for requests without a weighted goal review.
            var fields = schema["properties"]!.AsObject();
            if (fields["optionsByGoal"] is JsonObject && fields.Remove("sources", out var sources) && sources is JsonObject list)
            {
                list["description"] = "Fix this list before numbering claims. Copy live URLs verbatim from eligibleUrls in check_search_sources. Include only relevant, edition-matched sources and applicable cached evidence. No PTR or beta. Use the positions in this final list for all references.";
                fields.Insert(0,"sources",list);
                var required = schema["required"]!.AsArray();
                var index = required.Select(item => item?.ToString()).ToList().IndexOf("sources");
                if (index >= 0) required.RemoveAt(index);
                required.Insert(0,JsonValue.Create("sources"));
            }
            review["properties"]!["decisionSource"] = new JsonObject
            {
                ["type"] = "integer", ["minimum"] = -1,
                ["description"] = "One-based sources index for the decisive public fact (reuse applicable evidence). Use 0 only when no external fact is needed. If a missing public fact could change this decision, search now. Use -1 only after an observed search left that fact unresolved. Use 0 for a pending PublicGap only until the missing search is performed."
            };
            review["required"]!.AsArray().Add("decisionSource");
        }
        if (schema["$defs"]?["selected"] is JsonObject selected)
        {
            selected["properties"]!["sourceNumbers"] = new JsonObject
            {
                ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1 },
                ["description"] = "Distinct 1-based positions of supporting citations in sources for this activity. Empty for direct observation or intent only."
            };
            selected["required"]!.AsArray().Add("sourceNumbers");
        }
        schema["properties"]!["researchCheck"] = new JsonObject
        {
            ["type"] = "string",
            ["enum"] = new JsonArray("Local", "Cached", "Live", "Inconclusive")
        };
        schema["required"]!.AsArray().Add("researchCheck");
    }

    internal void Observe(JsonNode item, Action<string, JsonObject>? onResult = null)
    {
        completed = true;
        if (item["results"] is JsonArray rows)
            foreach (var row in rows.OfType<JsonObject>().Take(128))
                if (row["url"] is JsonValue value && value.TryGetValue<string>(out var url) && url.Length <= 500)
                {
                    lock (results) results.Add(url);
                    onResult?.Invoke(url, row);
                }
    }

    internal void Validate(string? mode, List<Citation> sources, Func<string, bool> cached, bool mandatory)
    {
        bool valid = mode switch
        {
            "Local" => !mandatory && sources.Count == 0,
            "Cached" => !mandatory && sources.Count > 0 && sources.All(c => cached(c.Url)),
            "Live" => completed && sources.Any(c => results.Contains(c.Url))
                && sources.All(c => results.Contains(c.Url) || cached(c.Url)),
            "Inconclusive" => completed && sources.All(c => results.Contains(c.Url) || cached(c.Url)),
            _ => false
        };
        if (!valid) throw new ProtocolException("The response lacks matching research evidence. Previous guidance is retained.");
    }
}
