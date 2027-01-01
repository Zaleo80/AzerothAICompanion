using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// Project existing evidence into the current assessment. No names, player wording or journal prose
// leave this adapter. A signal never creates a goal, a restriction or a completion record.
internal static class GameplaySignals
{
    private static readonly Dictionary<string, GameplayElement> Elements =
        GameplayCatalog.Elements.ToDictionary(e => e.Id, StringComparer.Ordinal);

    internal static JsonObject? Observed(CharacterState state, string client, long now, string section)
    {
        if (state.Sections.GetValueOrDefault(section) is not { Status: "available" or "partial", Data: { } data } value
            || value.ObservedAt <= 0 || value.ObservedAt > now + 300
            || data["clientKey"] is { } key && key.ToString() != client
            || data["sourceClientKey"] is { } source && source.ToString() != client
            || data["observedClient"] is { } origin && (origin is not JsonObject row || CraftPlanning.Client(row) != client)) return null;
        return data;
    }

    internal static IEnumerable<GameplaySignal> Capture(CharacterState state, long now)
    {
        if (state.Preferences.IsBankAlt || state.SessionId.Length == 0 || SqliteKnowledgeStore.ClientKey(state) is not { } client
            || Observed(state, client, now, "client") is null) yield break;
        var profile = GoalPreferences.Effective(state);
        var intents = Intent(state, client, now).Where(Allowed).DistinctBy(s => (s.ElementId, s.Kind, s.Evidence)).ToList();
        foreach (var signal in intents) yield return signal;
        var service = intents.Any(s => s.ElementId == "CraftingServices" && s.Kind == "Intent");
        foreach (var signal in Reuse(state, client, now, service).Where(Allowed)
            .DistinctBy(s => (s.ElementId, s.Target)).GroupBy(s => s.ElementId).SelectMany(g => g.Take(4)))
            yield return signal;

        bool Allowed(GameplaySignal s) => Elements.TryGetValue(s.ElementId, out var element)
            && s.ObservedAt >= 0 && s.ObservedAt <= now + 300
            && !AdviceCoverage.Excluded(profile, element.ReviewKey)
            && !GameplayCoverage.Restricted(client, s.ElementId, now)
            && GameplayCoverage.Route(client, s.ElementId) != GameplayRoute.Standard;
    }

    // Only structural references can establish a local link. Free-form exceptions, goals and rules
    // continue through the existing assessment. An interest is neither an enrolment nor a prohibition.
    internal static IEnumerable<GameplaySignal> Intent(CharacterState state, string client, long now)
    {
        foreach (var item in GameplayInterests.Current(state, now).Where(i => i.Weight > 0 && i.ElementId.Length > 0))
            yield return new(item.ElementId, "Intent", item.Condition.Length == 0 ? "Profile interest" : "Conditional profile interest",
                state.Preferences.Playstyle?.SavedAt ?? 0, item.ActivityId.Length == 0 ? null : item.ActivityId);
        var stated = ActivityPreferences.Stated(state, now).Where(e => e.ActivityPreference == "Prefer");
        foreach (var entry in stated.Concat(PlayerMemory.Current(state, now).Where(e => e.Scope == "goal")))
        {
            var topic = entry.Topic.Trim();
            var exact = GameplayCatalog.Elements.FirstOrDefault(e => topic.Equals(e.Id, StringComparison.OrdinalIgnoreCase)
                || topic.Equals(e.Name, StringComparison.OrdinalIgnoreCase));
            if (exact is not null)
                yield return new(exact.Id, "Intent", entry.Scope switch
                {
                    "goal" => "Chat goal", "session" => "Session preference", _ => "Chat preference"
                }, entry.CreatedAt);
        }
        foreach (var item in state.Objectives.Items.Where(o => PlayerObjectives.InScope(o, state, now)
            && GameplayProgression.Applicable(state, o) && (o.CriteriaClientKey.Length == 0 || o.CriteriaClientKey == client)))
        {
            var element = Elements.ContainsKey(item.Definition.Category) ? item.Definition.Category : item.Definition.Activity?.Kind;
            if (element is null || !Elements.ContainsKey(element)) continue;
            if (item.Status == ObjectiveStatus.Completed && item.CompletionSource == "Manual" && item.CompletedAt > 0)
                yield return new GameplaySignal(element, "Completion", "Manual milestone only", item.CompletedAt) { Manual = true };
            if (item.Status is not (ObjectiveStatus.Active or ObjectiveStatus.Accepted)
                || item.Definition.Activity?.EndsAt <= now) continue;
            yield return new(element, "Intent", item.Definition.Scope == "session" ? "Session objective" : "Character objective",
                item.UpdatedAt);
        }
    }

    private static IEnumerable<GameplaySignal> Reuse(CharacterState state, string client, long now, bool service)
    {
        JsonObject? Data(string key) => Observed(state, client, now, key);
        long At(string key) => state.Sections[key].ObservedAt;
        IEnumerable<JsonObject> Rows(string key, string property) => CraftPlanning.Rows(Data(key)?[property]).Take(512);

        foreach (var (section, field, kind) in new[]
            { ("mounts", "collected", "mount"), ("titles", "known", "title"), ("companions", "known", "species") })
            foreach (var row in Rows(section, field).Where(r => Id(r["id"]) > 0).Take(1))
                yield return new("Collections", "Observation", section + " journal entry only", At(section), $"{kind}:{Id(row["id"])}");
        // CarriedItems can fall back to a legacy "bags" section. Only attribute inventory rows
        // to the inventory timestamp if that exact section actually supplied the contents.
        var hasInventory = Data("inventory") is { } bags && (bags["contents"] is JsonArray || bags["items"] is JsonArray);
        if (hasInventory)
        {
            var carried = StrategicResources.CarriedItems(state);
            foreach (var item in state.Objectives.Items.Where(o => o.CriteriaClientKey == client && o.Status == ObjectiveStatus.Active
                && PlayerObjectives.InScope(o, state, now) && GameplayProgression.Applicable(state, o)))
                foreach (var c in item.Definition.Criteria ?? [])
                    if (c.Kind == "CollectedItem" && ProgressionEvidence.Valid(c) && int.TryParse(c.Target, out var id)
                        && carried.GetValueOrDefault(id) > 0)
                        yield return new("Collections", "Observation", "Inventory only", At("inventory"), $"item:{id}");
        }

        // The monster objective motivates an investigation. Require the exact NPC relation and reject
        // a known instance. Public evidence never proves a kill, an outdoor phase or access to a hunt.
        var facts = (state.WorldFacts ?? []).Where(f => f.Finding is { Relation: "requires" or "dungeonObjective" }
            && f.Current(client, now) && f.Finding.HasPublicScope && f.Finding.Subject.StartsWith("quest:", StringComparison.Ordinal)
            && (f.Finding.Requirements?.Matches(state) ?? true)).Select(f => f.Finding).ToLookup(f => f.Subject);
        var active = new HashSet<int>();
        foreach (var quest in Rows("quests", "active"))
        {
            var id = Id(quest["id"]);
            active.Add(id);
            if (id == 0 || Flag(quest["failed"]) == true || Flag(quest["complete"]) == true
                || Flag(quest["readyToTurnIn"]) == true || facts[$"quest:{id}"].Any(f => f.Relation == "dungeonObjective")) continue;
            var objectives = CraftPlanning.Rows(quest["objectives"]).Take(32).ToArray();
            var targets = facts[$"quest:{id}"].Where(f => f.Relation == "requires"
                && f.Target.StartsWith("npc:", StringComparison.Ordinal)).Select(f => f.Target).Distinct().Take(2).ToArray();
            foreach (var objective in objectives)
            {
                var target = Id(objective["npcId"] ?? objective["objectID"]);
                if (objective["type"]?.ToString() != "monster" || Flag(objective["finished"]) == true
                    || !int.TryParse(objective["numFulfilled"]?.ToString(), out var done) || done < 0
                    || done >= Id(objective["numRequired"])) continue;
                // Neither pinned QuestObjectiveInfo includes the NPC ID. Only a single monster
                // objective plus one sourced target yields an unambiguous lead for further review.
                if (target == 0 && !objective.ContainsKey("npcId") && !objective.ContainsKey("objectID")
                    && targets.Length == 1 && objectives.Count(o => o["type"]?.ToString() == "monster") == 1
                    && int.TryParse(targets[0].AsSpan(4), out var candidate)) target = candidate;
                if (target <= 0 || !targets.Contains($"npc:{target}")) continue;
                yield return new("Outdoor", "Observation", "Quest objective and knowledge lead. Verify target and phase",
                    At("quests"), $"quest:{id}/npc:{target}");
            }
        }

        if (GameProduct.Retail(state))
        {
            foreach (var offer in Rows("worldQuests", "offers"))
            {
                var id = Id(offer["questID"]);
                if (id == 0 || active.Contains(id) || Flag(offer["inProgress"]) != true ||
                    !long.TryParse(offer["expiresAt"]?.ToString(), out var expiry) || expiry <= now ||
                    facts[$"quest:{id}"].Any(f => f.Relation == "dungeonObjective")) continue;
                foreach (var f in facts[$"quest:{id}"].Where(f => f.Relation == "requires"
                    && f.Target.StartsWith("npc:", StringComparison.Ordinal)).Take(4))
                    yield return new("Outdoor", "Observation", "World quest NPC requirement. Verify combat objective and access",
                        At("worldQuests"), $"worldQuest:{id}/{f.Target}");
            }
            foreach (var match in state.History.Where(h => h.SessionId == state.SessionId && h.Event.Kind == "match_finished"
                && h.Event.Key == "pvp" && h.Event.Sequence > 0 && h.Event.ObservedAt > 0 && h.Event.ObservedAt <= now
                && h.Event.Current is JsonObject row && row["sourceEvent"]?.ToString() == "PVP_MATCH_COMPLETE"
                && row["client"] is JsonObject origin && CraftPlanning.Client(origin) == client).TakeLast(4))
                yield return new("PvP", "Observation", "Match participation only", match.Event.ObservedAt, $"event:{match.Event.Sequence}");

            var season = Id(Data("mythicPlus")?["season"]);
            foreach (var row in Rows("mythicPlus", "completedThisWeek"))
                if (season > 0 && Id(row["season"]) == season && Flag(row["thisWeek"]) == true && Flag(row["completed"]) == true
                    && Id(row["mapChallengeModeID"]) is > 0 and var map && Id(row["level"]) is > 0 and var level
                    && Id(row["durationSec"]) is > 0 and var duration)
                    yield return new("Speedruns", "Observation", "Mythic+ run time only", At("mythicPlus"),
                        $"season:{season}/map:{map}/level:{level}/seconds:{duration}");
            yield break;
        }

        if (Data("talents") is { } talent && Flag(talent["hasStagedChanges"]) == false && Id(talent["configId"]) is > 0 and var config)
        {
            var group = Id(talent["activeSpecGroup"]);
            yield return new("Specializations", "Observation", "Active talent configuration only", At("talents"),
                group > 0 ? $"config:{config}/group:{group}" : $"config:{config}");
        }
        foreach (var row in Rows("legacy", "challenges"))
        {
            var challenge = Id(row["id"]);
            if (challenge == 0 || Id(row["rewardPoints"]) <= 0 || Flag(row["completed"]) != true) continue;
            var personal = Flag(row["earnedByMe"]) == true;
            yield return new("Achievements", personal ? "Completion" : "Observation",
                personal ? "Legacy personal credit" : "Legacy account credit only", At("legacy"), $"challenge:{challenge}");
        }

        var inventory = hasInventory ? StrategicResources.Capture(state, now) : null;
        var recipes = Data("recipes") is null ? [] : CraftPlanning.RecipeRows(state).Take(512).ToArray();
        if (service && inventory is not null)
            foreach (var (_, _, row, at) in recipes)
                if (CraftPlanning.CarriedInputs(row, inventory.AvailableItems) is not null)
                    yield return new("CraftingServices", "Observation", "Recipe and carried inputs only. Verify costs and terms",
                        Math.Min(At("inventory"), at), $"recipe:{Id(row["recipeId"])}");

        // A profession rank, name match or currency gain cannot supply the identity of a branch or crate.
        // Reuse only the specific requirements from an existing, cited, exact-build assessment.
        foreach (var work in state.Strategy.Opportunities.Where(o => o.Source.Origin == "Research"
            && StrategicSources.Current(o.Source, state, now)))
        {
            if (work.ElementId == "SupplyCrates" && work.ActivityId == "SupplyCrate" && inventory is not null
                && Data("character")?["faction"]?.ToString() is "Alliance" or "Horde"
                && work.RequiredItems.Count > 0 && work.RequiredItems.Values.All(n => n > 0)
                && StrategicResources.CheckCost(inventory, work.CostCopper, work.RequiredItems) is null)
                foreach (var id in work.RequiredItems.Keys.Take(4))
                    yield return new("SupplyCrates", "Observation", "Researched delivery input. Verify crate, faction and hand-in",
                        At("inventory"), $"item:{id}");
            if (work.ElementId != "ProfessionSpecializations" || work.ActivityId != "DevelopTrade") continue;
            foreach (var objective in state.Objectives.Items.Where(o => work.ObjectiveIds.Contains(o.Id) && o.CriteriaClientKey == client
                && PlayerObjectives.InScope(o, state, now) && o.Status == ObjectiveStatus.Active && GameplayProgression.Applicable(state, o)))
                foreach (var c in objective.Definition.Criteria ?? [])
                {
                    if (!ProgressionEvidence.Valid(c) || !int.TryParse(c.Target, out var id)) continue;
                    var observed = c.Kind switch
                    {
                        "Spell" when Rows("spells", "known").Any(r => Id(r["spellId"]) == id) => At("spells"),
                        "QuestHistory" when Data("completedQuests")?["historicalCompletedIds"] is JsonArray history &&
                            history.Any(n => Id(n) == id) => At("completedQuests"),
                        "Recipe" => recipes.Where(r => Id(r.Recipe["recipeId"]) == id).Select(r => r.At).DefaultIfEmpty().Max(),
                        _ => 0
                    };
                    if (observed > 0)
                        yield return new("ProfessionSpecializations", "Observation", "Researched prerequisite. Verify branch exclusivity",
                            observed, $"{c.Kind}:{id}");
                }
        }
    }

    private static bool? Flag(JsonNode? n) => n is JsonValue scalar && scalar.TryGetValue<bool>(out var value) ? value : null;
    private static int Id(JsonNode? n) => CraftPlanning.Positive(n);
}
