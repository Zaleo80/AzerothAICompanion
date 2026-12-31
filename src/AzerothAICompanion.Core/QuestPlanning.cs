using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// Derived only from the same cited, build-bound facts as the knowledge lookup.
// A path is an evidence index, never a decision to accept or complete a quest.
internal sealed class QuestPlanning
{
    internal List<GameDataRecord> Rows { get; } = [];
    internal object Summary { get; }

    internal QuestPlanning(CharacterState state, IEnumerable<WorldFact> source, long now, HashSet<string> focus)
    {
        var client = SqliteKnowledgeStore.ClientKey(state);
        var character = state.Sections.GetValueOrDefault("character");
        var level = 0;
        if (character is { Status: "available" or "partial", Data: JsonObject data } && character.ObservedAt <= now)
            int.TryParse(data["level"]?.ToString(), out level);
        level = Math.Clamp(level, 0, 1000);
        var log = state.Sections.GetValueOrDefault("quests");
        var active = new HashSet<string>();
        if (log is { Status: "available" or "partial", Data: JsonObject quests } && log.ObservedAt <= now
            && quests["active"] is JsonArray entries)
            foreach (var row in entries.OfType<JsonObject>()) active.Add("quest:" + row["id"]);
        var turnedIn = state.History.Select(h => h.Event)
            .Where(e => e.Kind == "quest_turned_in" && e.ObservedAt > 0 && e.ObservedAt <= now)
            .GroupBy(e => "quest:" + e.Key).ToDictionary(g => g.Key, g => g.Max(e => e.ObservedAt));

        bool Candidate(WorldFact fact) => client != null && fact.Current(client, now)
            && (fact.Finding.Requirements is not { Restricted: true } r
                || character?.ObservedAt <= now && (r with { MinimumLevel = 0 }).Matches(state));
        static bool Quest(string key) => key.StartsWith("quest:", StringComparison.Ordinal);
        var scoped = source.Where(f => client != null && f.Current(client, now) && Quest(f.Finding.Subject)
            && f.Finding.HasPublicScope).DistinctBy(f => f.Id).ToArray();
        var facts = scoped.Where(Candidate).ToArray();
        // A universal link can point at a restricted pickup. Keep the link visible,
        // but do not shortlist a path whose only known pickup fails identity checks.
        var unavailable = scoped.Where(f => f.Finding.Relation is "startsAt" or "pickupZone" or "pickupInside")
            .GroupBy(f => f.Finding.Subject).Where(g => !g.Any(Candidate)).Select(g => g.Key).ToHashSet();
        var byQuest = facts.ToLookup(f => f.Finding.Subject);
        var incoming = facts.Where(f => Quest(f.Finding.Target)).ToLookup(f => f.Finding.Target);
        var ids = byQuest.Select(g => g.Key).Union(incoming.Select(g => g.Key)).ToArray();
        var exclusions = ids.ToDictionary(id => id, id => byQuest[id].Where(f => f.Finding.Relation == "exclusiveWith")
            .Select(f => f.Finding.Target).Concat(incoming[id].Where(f => f.Finding.Relation == "exclusiveWith")
                .Select(f => f.Finding.Subject)).Distinct().ToArray());
        var needs = ids.ToDictionary(id => id, id => byQuest[id]
            .Where(f => f.Finding.Relation == "requires" && Quest(f.Finding.Target))
            .Select(f => f.Finding.Target).Distinct().Order().ToArray());
        var next = ids.ToDictionary(id => id, id => incoming[id].Where(f => f.Finding.Relation is "requires" or "requiresOneOf")
            .Select(f => f.Finding.Subject).Concat(byQuest[id].Where(f => f.Finding.Relation == "unlocks")
                .Select(f => f.Finding.Target)).Distinct().Order().ToArray());
        var milestones = new List<(string Quest, int Level)>();
        var runs = new List<(string Dungeon, int? Visit, string Quest)>();
        var regional = new List<(string Region, string Quest, string Goal)>();
        foreach (var id in ids.Order())
        {
            var local = byQuest[id].Select(f => f.Finding).ToArray();
            string[] Targets(string relation) => local.Where(f => f.Relation == relation)
                .Select(f => f.Target).Distinct().Order().ToArray();
            var classes = local.Any(f => f.Requirements?.ClassToken.Length > 0);
            var levels = local.Select(f => f.Requirements?.MinimumLevel ?? 0).Where(n => n > 0).Distinct().Order().ToArray();
            var dungeons = Targets("dungeonObjective");
            if (!classes && dungeons.Length == 0 && !incoming[id].Any()
                && !local.Any(f => Quest(f.Target) || f.Relation is "pickupZone" or "pickupInside" or "turnInOutside" or "unlocks")) continue;

            var path = new List<string>();
            var visiting = new HashSet<string>();
            var seen = new HashSet<string>();
            var incomplete = false;
            void Visit(string key)
            {
                if (visiting.Contains(key)) { incomplete = true; return; }
                if (seen.Contains(key)) return;
                if (seen.Count >= 48) { incomplete = true; return; }
                seen.Add(key);
                visiting.Add(key);
                foreach (var parent in needs[key]) Visit(parent);
                visiting.Remove(key);
                path.Add(key);
            }
            Visit(id);
            var evidence = path.SelectMany(key => byQuest[key].Concat(incoming[key].Where(f => f.Finding.Relation == "exclusiveWith")))
                .Concat(incoming[id]).DistinctBy(f => f.Id).ToArray();
            var provenance = new GameDataProvenance("Derived partial graph. Retrieve cited knowledge rows by fact ID before relying on edges.",
                client, ObservedAt: evidence.Min(f => f.ResearchedAt), ExpiresAt: evidence.Min(f => f.ExpiresAt));
            object Status(string key) => new { quest = key, observedActiveAt = active.Contains(key) ? log?.ObservedAt : null,
                historicalTurnInAt = turnedIn.TryGetValue(key, out var at) ? (long?)at : null };
            var alternatives = Targets("requiresOneOf");
            var conflict = path.Any(key => exclusions[key].Any(q => seen.Contains(q) || active.Contains(q) || turnedIn.ContainsKey(q)));
            var verifyPickup = path.Where(unavailable.Contains).ToArray();
            var relevant = !conflict && verifyPickup.Length == 0 && !incomplete && levels.Length <= 1
                && (!turnedIn.ContainsKey(id) || active.Contains(id));
            if (relevant && (classes || dungeons.Length > 0 || focus.Contains(id)))
                foreach (var key in path.Where(q => !active.Contains(q) && !turnedIn.ContainsKey(q)))
                    foreach (var region in byQuest[key].Where(f => f.Finding.Relation == "pickupZone").Select(f => f.Finding.Target).Distinct())
                        regional.Add((region, key, id));
            var chain = new
            {
                progress = Status(id), minimumLevels = levels, requiresAll = needs[id], requiresOneOf = alternatives,
                optionalLeads = Targets("breadcrumbFor"), exclusiveWith = exclusions[id].Select(Status).ToArray(),
                optionalPickups = incoming[id].Where(f => f.Finding.Relation == "breadcrumbFor").Select(f => f.Finding.Subject).Distinct().ToArray(),
                unlockedBy = incoming[id].Where(f => f.Finding.Relation == "unlocks").Select(f => f.Finding.Subject).Distinct().ToArray(),
                verifyExclusion = conflict, verifyPickup, verifyMinimum = levels.Length > 1,
                unlocks = next[id], rewards = Targets("rewards"), pickupZones = Targets("pickupZone"),
                startsAt = Targets("startsAt"), endsAt = Targets("endsAt"), dungeons,
                mandatoryOrder = incomplete ? null : path.SkipLast(1).Select(Status).ToArray(),
                cycleOrLimit = incomplete, partial = true,
                factIds = evidence.Take(32).Select(f => f.Id).ToArray(), moreEvidence = evidence.Length > 32
            };
            Rows.Add(new("questPlanning", id, id, chain, provenance, Category: classes ? "Class" : "Chain"));
            if (classes && relevant)
                milestones.Add((id, levels.FirstOrDefault()));
            foreach (var dungeon in dungeons)
            {
                // Parallel branches can share a visit. Count only evidenced exits on the longest mandatory path.
                var exits = new Dictionary<string, int>();
                var before = 0;
                foreach (var key in path)
                {
                    before = needs[key].Select(p => exits.GetValueOrDefault(p)).DefaultIfEmpty().Max();
                    bool Has(string relation) => byQuest[key].Any(f => f.Finding.Relation == relation && f.Finding.Target == dungeon);
                    exits[key] = before + (Has("dungeonObjective") && Has("turnInOutside") ? 1 : 0);
                }
                int? visit = incomplete || conflict || verifyPickup.Length > 0 ? null : before + 1;
                Rows.Add(new("questPlanning", dungeon + "/" + id, id, new
                {
                    dungeon, earliestChainVisit = visit, chain,
                    pickupInside = Targets("pickupInside").Contains(dungeon),
                    turnInOutside = Targets("turnInOutside").Contains(dungeon)
                }, provenance, Instance: dungeon, Category: "Dungeon"));
                if (relevant) runs.Add((dungeon, visit, id));
            }
        }
        Summary = new
        {
            regionalPickupsToVerify = regional.GroupBy(r => r.Region)
                .OrderByDescending(g => g.Any(r => focus.Contains(r.Goal))).ThenByDescending(g => g.Count()).Take(4)
                .Select(g => new { region = g.Key, links = g.Take(6).Select(r => new { r.Quest, r.Goal }).ToArray() }).ToArray(),
            classMilestones = milestones.OrderByDescending(m => focus.Contains(m.Quest))
                .ThenBy(m => m.Level == 0 ? int.MaxValue : Math.Abs(m.Level - level)).Take(6)
                .Select(m => new { m.Quest, minimumLevel = m.Level > 0 ? (int?)m.Level : null }).ToArray(),
            dungeonGroups = runs.GroupBy(r => new { r.Dungeon, r.Visit })
                .OrderByDescending(g => g.Any(r => focus.Contains(r.Quest))).ThenBy(g => g.Key.Visit).Take(6)
                .Select(g => new { g.Key.Dungeon, earliestChainVisit = g.Key.Visit, quests = g.Take(8).Select(r => r.Quest).ToArray() }).ToArray(),
            policy = "Use game_data_query questPlanning by id quest:N, category Class or instance zone:N. Trace required pickups backwards and unlocks forwards. Check cited knowledge by fact ID, restrictions, alternatives, history and missing links. Unknown progress stays unknown. Visits are lower bounds from chain start, not remaining trips. Within authorized research verify missing class milestones and relevant dungeon chains for this build. Weigh rewards and goals, group regional pickups with planned travel and separate inside objectives from outside hand-ins and returns."
        };
    }
}
