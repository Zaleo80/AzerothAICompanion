using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public enum CandidateAccess { Reviewable, Conditional, Blocked }

public sealed record CandidateSnapshot(string CharacterId, string SessionId, string ClientKey, long Version, long CapturedAt);
public sealed record CandidateEvidence(string Origin, string Id, long ObservedAt, long? ExpiresAt);
public sealed record WorkComparison(int Step, string OpportunityId, IReadOnlyList<OpportunityContribution> MarginalBenefits,
    string Reason, int? Interest, double Confidence, string? AlternativeId);
public sealed record GameplayComparison(IReadOnlyList<WorkComparison> Steps, long WeightedBenefit, long KnownCopper,
    bool CostUnknown, double KnownSeconds, bool DurationUnknown, string? Conflict);
public sealed record GameplayCandidate(CandidateSnapshot Snapshot, string Id, string DomainId, string? ElementId,
    string? ActivityId, string? Target, CandidateAccess Access, string Reason, int? Interest,
    IReadOnlyList<CandidateEvidence> Evidence)
{
    public string? OpportunityId { get; init; }
    public IReadOnlyList<OpportunityContribution> Benefits { get; init; } = [];
    public long WeightedBenefit { get; init; }
    public bool Mandatory { get; init; }
    public bool Focused { get; init; }
    public double? Confidence { get; init; }
    public long? CostCopper { get; init; }
    public double? DurationSeconds { get; init; }
}

/// <summary>Read-only possibilities for an authorized assessment. Only a validated response can select work.</summary>
public static class GameplayCandidates
{
    private static readonly IReadOnlyDictionary<string, string> Homes =
        GameplayCatalog.Elements.ToDictionary(e => e.Id, e => e.DomainId, StringComparer.Ordinal);

    // This diagnostic is deliberately separate from commit validation. Compare an already proposed plan
    // using the same ledger and eligibility checks. A projected benefit is never a completion observation.
    public static GameplayComparison Compare(CharacterState state, long now, IReadOnlyList<StrategicOpportunity>? selected = null)
    {
        var proposed = (selected ?? state.Strategy.Opportunities.Where(o => o.AdviceStep > 0).ToArray())
            .OrderBy(o => o.AdviceStep).ToArray();
        if (proposed.Length == 0) return new([], 0, 0, false, 0, false, null);
        var unique = proposed.DistinctBy(o => o.Id).ToArray();
        if (unique.Length > 128 || unique.Any(o => !StrategicValidation.ValidCosts(o) ||
            o.DurationSeconds.HasValue && (!double.IsFinite(o.DurationSeconds.Value) || o.DurationSeconds.Value < 0)))
            return new([], 0, 0, false, 0, false, "Invalid work accounting.");
        var work = unique.Concat(StrategicOpportunities.Aggregate(state, now)).DistinctBy(o => o.Id).Take(128).ToArray();
        var candidates = Capture(state, now, work).Where(c => c.OpportunityId is not null).ToArray();
        var byId = candidates.ToDictionary(c => c.OpportunityId!);
        var index = work.ToDictionary(o => o.Id);
        var selectedIds = unique.Select(o => o.Id).ToHashSet();
        var alternatives = candidates.Where(c => c.Access == CandidateAccess.Reviewable && c.Interest != -1 &&
            !selectedIds.Contains(c.OpportunityId!)).ToArray();
        var active = GameplayProgression.Planning(state).Goals.ToDictionary(g => g.Id, g => g.Weight);
        var resources = StrategicResources.Capture(state, now);
        var remaining = ActivityReview.Window(state, now)?.EndsAt - now;
        var seen = new HashSet<string>();
        string? Alternative(StrategicOpportunity replaced)
        {
            if (alternatives.Length == 0 || unique.Any(o => o.Dependencies.Contains(replaced.Id))) return null;
            var otherWork = unique.Where(o => o.Id != replaced.Id).ToArray();
            var keys = otherWork.SelectMany(o => o.ConflictKeys).ToHashSet();
            var seconds = otherWork.Sum(o => o.DurationSeconds ?? 0);
            var subtotal = otherWork.Sum(o => o.CostCopper ?? 0);
            var required = otherWork.SelectMany(o => o.RequiredItems).GroupBy(p => p.Key)
                .ToDictionary(g => g.Key, g => g.Sum(v => v.Value));
            foreach (var candidate in alternatives)
            {
                if (!candidate.Benefits.Any(b => replaced.Contributions.Any(a => a.GoalId == b.GoalId))) continue;
                var option = index[candidate.OpportunityId!];
                if (option.ConflictKeys.Any(keys.Contains) || !option.Dependencies.All(seen.Contains)
                    || seconds + option.DurationSeconds > remaining) continue;
                var proposedItems = new Dictionary<int, long>(required);
                foreach (var (id, count) in option.RequiredItems)
                    proposedItems[id] = proposedItems.GetValueOrDefault(id) + count;
                if (StrategicResources.CheckCost(resources, subtotal + (option.CostCopper ?? 0), proposedItems) is null)
                    return option.Id;
            }
            return null;
        }
        var conflicts = new HashSet<string>();
        var used = new Dictionary<int, long>();
        var credits = new Dictionary<(string Goal, string Outcome), int>();
        var rows = new List<WorkComparison>();
        var duration = 0d;
        long cost = 0, benefit = 0;
        string? failure = proposed.GroupBy(o => o.Id).Any(group => group.Skip(1).Any(o =>
            JsonSerializer.Serialize(o, Protocol.Json) != JsonSerializer.Serialize(group.First(), Protocol.Json)))
            ? "Conflicting definitions for repeated work." : null;
        foreach (var item in unique)
        {
            if (!byId.TryGetValue(item.Id, out var candidate) || candidate.Access == CandidateAccess.Blocked)
                failure ??= candidate?.Reason ?? "Work is excluded or has no compatible evidence.";
            if (!item.Dependencies.All(seen.Contains)) failure ??= "Unmet or out-of-order prerequisite.";
            if (item.ConflictKeys.Any(conflicts.Contains)) failure ??= "Conflicting work.";
            var alternativeId = Alternative(item);
            seen.Add(item.Id);
            conflicts.UnionWith(item.ConflictKeys);
            foreach (var (id, quantity) in item.RequiredItems) used[id] = used.GetValueOrDefault(id) + quantity;
            cost += item.CostCopper ?? 0;
            duration += item.DurationSeconds ?? 0;
            failure ??= StrategicResources.CheckCost(resources, cost, used);
            if (duration > remaining) failure ??= "The plan exceeds the remaining session.";

            var outcomes = item.SuccessCriteria.Select(q => $"quest:{q.QuestId}:{q.Phase}")
                .Concat(item.OutcomeCriteria.Select(c => $"outcome:{c.Kind}:{c.Amount}:{c.Target}"))
                .Distinct().DefaultIfEmpty("work:" + item.Id).ToArray();
            var marginal = new List<OpportunityContribution>();
            foreach (var contribution in candidate?.Benefits ?? [])
            {
                // There is no per-criterion split in historical plans. Credit the bundle once. When
                // another step claims the same outcomes, count only the increase over earlier claims.
                var previous = outcomes.Min(outcome => credits.GetValueOrDefault((contribution.GoalId, outcome)));
                if (previous >= contribution.Value) continue;
                var gain = contribution.Value - previous;
                marginal.Add(new(contribution.GoalId, gain));
                benefit += (long)active[contribution.GoalId] * gain;
                foreach (var outcome in outcomes)
                {
                    var key = (contribution.GoalId, outcome);
                    credits[key] = Math.Max(credits.GetValueOrDefault(key), contribution.Value);
                }
            }
            var reason = candidate is null ? "Missing evidence" :
                candidate.Access != CandidateAccess.Reviewable ? candidate.Reason :
                candidate.Interest == -1 ? "Check explicit opt-in for avoided work" :
                candidate.Mandatory ? "Mandatory objective" : candidate.Focused ? "Session focus" :
                marginal.Count > 0 ? "Additional goal benefit" : "No additional weighted benefit";
            rows.Add(new(item.AdviceStep, item.Id, marginal, reason, candidate?.Interest, item.Confidence, alternativeId));
        }
        return new(rows, benefit, cost, unique.Any(o => o.CostCopper is null), duration,
            unique.Any(o => o.DurationSeconds is null), failure);
    }

    // Keep distinct elements visible before adding more possibilities from a single large observation section.
    public static object? Context(CharacterState state, long now, IReadOnlyList<StrategicOpportunity>? opportunities = null)
    {
        var candidates = Capture(state, now, opportunities);
        if (candidates.Count == 0) return null;
        var entries = new List<object>();
        var available = 4096;
        var ordered = candidates.GroupBy(c => c.ElementId ?? c.DomainId)
            .SelectMany(group => group.Select((row, i) => (row, i))).OrderBy(pair => pair.i);
        foreach (var (row, _) in ordered)
        {
            var entry = new
            {
                row.Id, row.DomainId, row.ElementId, row.ActivityId, row.Target, row.OpportunityId,
                access = row.Access.ToString(), row.Reason, row.Interest, source = row.Evidence[0]
            };
            var size = JsonSerializer.SerializeToUtf8Bytes(entry, Protocol.Json).Length;
            if (size > available) continue;
            available -= size;
            entries.Add(entry);
            if (entries.Count == 12) break;
        }
        return new
        {
            entries, omitted = candidates.Count - entries.Count,
            policy = "Possible work only. Use opportunityId for contributions and costs. Verify requirements, access, source and current phase. Conditional leads require further evidence. Blocked work can have separate preparation. Do not infer availability, completion, enjoyment or new goals from a lead. Compare other supported options too."
        };
    }

    public static IReadOnlyList<GameplayCandidate> Capture(CharacterState state, long now,
        IReadOnlyList<StrategicOpportunity>? opportunities = null)
    {
        if (state.Preferences.IsBankAlt || state.SessionId.Length == 0 || SqliteKnowledgeStore.ClientKey(state) is not { } client)
            return [];
        var snapshot = new CandidateSnapshot(state.CharacterId, state.SessionId, client, state.Version, now);
        var profile = GameplayProgression.Planning(state);
        var goals = profile.Goals.Where(g => !g.Rejected && g.Weight > 0).ToDictionary(g => g.Id);
        var focus = GoalPreferences.FocusActive(profile, state, now) ? profile.Focus?.GoalId : null;
        var avoided = ActivityPreferences.Resolve(state, now).Select(p => p.Domain).OfType<string>().ToHashSet();
        var interests = new Dictionary<(string, string?, string?), int?>();
        var result = new Dictionary<string, GameplayCandidate>(StringComparer.Ordinal);
        var readiness = ActivityReview.Assess(state, now).ToDictionary(check => check.ObjectiveId);
        var objectives = state.Objectives.Items.Where(o => PlayerObjectives.InScope(o, state, now)
            && GameplayProgression.Applicable(state, o)).ToDictionary(o => o.Id);

        JsonObject? Observed(string section) => GameplaySignals.Observed(state, client, now, section);
        if (Observed("client") is null) return [];

        int? Interest(string domain, string? element, string? activity)
        {
            if (interests.TryGetValue((domain, element, activity), out var value)) return value;
            value = GameplayInterests.Fit(state, now, domain, element, activity);
            if (value is null && GameplayCatalog.LegacyKey(domain, element) is { } key && avoided.Contains(key)) value = -1;
            return interests[(domain, element, activity)] = value;
        }

        bool Excluded(string domain, string? element) =>
            GameplayCatalog.LegacyKey(domain, element) is { } key && AdviceCoverage.Excluded(profile, key)
            || element is not null && GameplayCoverage.Restricted(client, element, now);

        // A roster is evidence of membership only. The model still checks role, size and willingness.
        var roster = Observed("party");
        var grouped = Flag(roster?["grouped"]) == true && Id(roster?["memberCount"]) is > 1;
        (CandidateAccess, string) Access(string? element, IEnumerable<string> ids)
        {
            string? missing = null;
            foreach (var id in ids)
            {
                if (!objectives.TryGetValue(id, out var item) || item.Status != ObjectiveStatus.Active)
                    return (CandidateAccess.Blocked, "Objective is inactive or blocked");
                if (item.CriteriaClientKey.Length > 0 && item.CriteriaClientKey != client)
                    return (CandidateAccess.Blocked, "Objective evidence belongs to a different build");
                if (!readiness.TryGetValue(id, out var check)) continue;
                if (check.Timing is not ("Unknown" or "Fits estimate")) return (CandidateAccess.Blocked, check.Timing);
                if (check.Finance == "Shortfall") return (CandidateAccess.Blocked, "Insufficient spendable funds");
                if (check.PossibleLockUntil is not null) missing = "Verify matching lockout and reward eligibility";
                else if (check.Preparation.Length > 0) missing ??= "Needs preparation for " + string.Join(", ", check.Preparation);
                else if (check.Unconfirmed.Length > 0) missing ??= "Verify " + string.Join(", ", check.Unconfirmed);
            }
            if (element is "Dungeons" or "Raids" or "MythicPlus" && !grouped)
                missing ??= "Verify group requirements and party availability";
            if (Observed("character") is null) missing ??= "Missing current character observation";
            return missing is null ? (CandidateAccess.Reviewable, "Compare after checking current access")
                : (CandidateAccess.Conditional, missing);
        }

        // Rank enforces current sources, scope, cost, duration and prerequisite checks for retained work.
        // A player statement can describe a goal on another build but cannot supply a compatible content record.
        var current = (opportunities ?? StrategicOpportunities.Aggregate(state, now))
            .Where(o => o.Source.ClientKey == client && StrategicSources.Current(o.Source, state, now))
            .Where(o => o.Source.Origin != "Observation" || Observed(o.Source.SourceId) is not null)
            .DistinctBy(o => o.Id).Take(128).ToArray();
        var decisions = StrategicOpportunities.Rank(state, current, now).ToDictionary(d => d.OpportunityId);
        foreach (var opportunity in current)
        {
            var element = opportunity.ElementId ?? GameplayCatalog.ElementFor(opportunity.Domain);
            var activity = opportunity.ActivityId;
            if (GameplayCatalog.DomainFor(opportunity.Domain) is not { } domain || Excluded(domain, element)
                || !GameplayAssessment.Matches(opportunity.Domain, element, activity)) continue;
            var (access, reason) = Access(element, opportunity.ObjectiveIds);
            var decision = decisions[opportunity.Id];
            if (!decision.Eligible) (access, reason) = (CandidateAccess.Blocked, decision.Reason);
            else if (access == CandidateAccess.Reviewable && opportunity.Dependencies.Count > 0)
                (access, reason) = (CandidateAccess.Conditional, "Check prerequisite outcomes before execution");
            var benefits = opportunity.Contributions.Where(c => goals.ContainsKey(c.GoalId) && c.Value is > 0 and <= GoalPreferences.Total)
                .GroupBy(c => c.GoalId).Select(g => g.MaxBy(c => c.Value)!).ToArray();
            var source = opportunity.Source;
            var key = "work/" + opportunity.Id;
            result[key] = new(snapshot, key, domain, element, activity, null, access, reason, Interest(domain, element, activity),
                [new(source.Origin, source.SourceId, source.ObservedAt, source.ExpiresAt > 0 ? source.ExpiresAt : null)])
            {
                OpportunityId = opportunity.Id, Benefits = benefits,
                WeightedBenefit = benefits.Sum(c => (long)goals[c.GoalId].Weight * c.Value),
                Mandatory = opportunity.ObjectiveIds.Any(id => objectives.GetValueOrDefault(id)?.Definition.Mandatory == true),
                Focused = benefits.Any(c => c.GoalId == focus), Confidence = opportunity.Confidence,
                CostCopper = opportunity.CostCopper, DurationSeconds = opportunity.DurationSeconds
            };
        }

        void Lead(string element, string? activity, string target, CandidateEvidence source,
            string reason, CandidateAccess access = CandidateAccess.Conditional)
        {
            if (!Homes.TryGetValue(element, out var domain) || Excluded(domain, element)
                || source.ExpiresAt <= now || source.ObservedAt > now + 300) return;
            var key = (activity ?? element) + "/" + target;
            if (result.TryGetValue(key, out var existing))
            {
                if (!existing.Evidence.Contains(source))
                    result[key] = existing with { Evidence = [.. existing.Evidence, source] };
                return;
            }
            result[key] = new(snapshot, key, domain, element, activity, target, access, reason,
                Interest(domain, element, activity), [source]);
        }

        var bound = current.SelectMany(o => o.ObjectiveIds).ToHashSet();
        foreach (var id in readiness.Keys)
        {
            var item = objectives[id];
            if (item.CriteriaClientKey != client || bound.Contains(id)) continue;
            var plan = item.Definition.Activity!;
            var element = plan.Kind switch { "Dungeon" => "Dungeons", "Raid" => "Raids", _ => plan.Kind };
            var (access, reason) = Access(element, [id]);
            Lead(element, null, $"objective:{id}/{plan.Difficulty}/{item.Cycles.Count}",
                new("Objective", id, item.UpdatedAt, plan.EndsAt), reason, access);
        }

        // Explicit typed targets provide possible work even without a previous assessment.
        // Never infer the acquisition method, an expected reward or a missing item from free text.
        foreach (var item in objectives.Values.Where(o => o.Status == ObjectiveStatus.Active &&
            o.CriteriaClientKey == client && !bound.Contains(o.Id) && o.Definition.Activity is null))
        {
            foreach (var criterion in item.Definition.Criteria ?? [])
            {
                if (item.Evidence.Any(e => e.CriterionId == criterion.Id) || !ProgressionEvidence.Valid(criterion)) continue;
                var activity = criterion.Kind switch
                {
                    "Level" => "GainLevel", "Skill" => "TrainSkill", "Talent" => "ChooseTalent",
                    "VisitMap" => "ExploreZone", "Honor" => "EarnHonor", "PvPMatch" => "CompleteMatch",
                    "Profession" or "ProfessionMastery" => "IncreaseSkill", "Recipe" => "LearnRecipe",
                    "EquipmentSet" => "AssembleSet", "ReputationStanding" or "ReputationPoints" => "EarnReputation",
                    "Mount" => "AcquireMount", "Title" => "EarnTitle", "Companion" => "AcquireCompanion",
                    "CollectedItem" => "CollectItem", "Gold" => "EarnGold", _ => null
                };
                if (activity is null) continue;
                var target = $"{criterion.Kind}:{criterion.Target}/{criterion.Minimum}/{item.Cycles.Count}";
                Lead(ActivityElements[activity], activity, target, new("Objective", item.Id, item.UpdatedAt, null),
                    "Verify objective target, current progress and prerequisites");
            }
        }

        IEnumerable<JsonObject> Rows(string section, string list) =>
            (Observed(section)?[list] as JsonArray ?? []).OfType<JsonObject>().Take(256);
        CandidateEvidence Proof(string section, long? expires = null) =>
            new("Observation", section, state.Sections[section].ObservedAt, expires);

        // Interests and completed outcomes are context only. A matching source plus concrete
        // unfinished work can motivate a review. Reuse an existing opportunity for the same work.
        foreach (var signal in GameplaySignals.Capture(state, now))
        {
            if (signal.Kind != "Observation" || signal.Target is null) continue;
            if (signal.ElementId == "Outdoor" && signal.Target.StartsWith("quest:", StringComparison.Ordinal)
                && !AdviceCoverage.Excluded(profile, "Quests"))
                Lead(signal.ElementId, "DefeatCreature", signal.Target, Proof("quests"), signal.Evidence);
            if (signal.ElementId == "CraftingServices" && !current.Any(o => o.ElementId == signal.ElementId))
                Lead(signal.ElementId, "OfferCraft", signal.Target,
                    new("Observation", "recipes", signal.ObservedAt, null), signal.Evidence);
        }

        // A visible skill line may be a non-profession skill. Only expansion profession records
        // unambiguously identify profession data here. Neither a rank nor a cap proves a player goal.
        foreach (var skill in ObservedSkills.Read(state).Take(128))
        {
            if (Observed(skill.Section) is null) continue;
            var profession = skill.Section == "professionSpecializations";
            Lead(profession ? "Professions" : "Skills", profession ? "IncreaseSkill" : "TrainSkill",
                $"skill:{skill.Id}", Proof(skill.Section), "Check skill type, training limit and player intent");
        }
        foreach (var row in Rows("reputation", "observedFactions"))
            if (Id(row["factionId"]) is { } faction)
                Lead("Reputation", "EarnReputation", $"faction:{faction}", Proof("reputation"),
                    "Verify scope, attainable standing and relevant rewards");

        foreach (var row in Rows("quests", "active"))
            if (Id(row["id"]) is { } quest)
            {
                var phase = Flag(row["failed"]) == true ? "Failed" : Flag(row["readyToTurnIn"]) == true ? "TurnIn"
                    : Flag(row["complete"]) == false ? "Objective" : "CheckPhase";
                Lead("Quests", phase == "TurnIn" ? "TurnInQuest" : "CompleteQuest", $"quest:{quest}/{phase}", Proof("quests"),
                    Flag(row["requiresGroup"]) == true && !grouped ? "Check quest phase and group" : "Check active quest phase and value",
                    phase == "Failed" ? CandidateAccess.Blocked : CandidateAccess.Conditional);
            }
        foreach (var row in state.QuestLeads.Where(r => QuestLeadSources.Accepts(client, r) && r.Category != "Active").Take(32))
            if (row.Id.StartsWith("quest:", StringComparison.Ordinal) && int.TryParse(row.Id.AsSpan(6), out var id) && id > 0)
                Lead("Quests", "CompleteQuest", $"quest:{id}/CheckChain",
                    new("Archive", row.Id, row.Provenance.RetrievedAt ?? 0, row.Provenance.ExpiresAt),
                    "Unverified diagram lead. Research identity, phase and requirements");

        if (Observed("travel") is not null)
            foreach (var flight in TravelEvidence.Merge(state).Flights.Where(f => f.Undiscovered == true && f.SourceClientKey == client)
                .OrderByDescending(f => f.ObservedAt).Take(32))
                if (flight.Id.StartsWith("flight:", StringComparison.Ordinal) && int.TryParse(flight.Id.AsSpan(7), out var node) && node > 0)
                    Lead("FlightPaths", "UnlockFlightPath", $"flight:{node}",
                        new("Observation", "flightAccess/" + flight.Id, flight.ObservedAt, null), "Verify access and route");

        if (GameProduct.Retail(state))
        {
            foreach (var row in Rows("currencies", "balances"))
                if (Id(row["currencyID"]) is { } currency)
                    Lead("Currencies", "EarnCurrency", $"currency:{currency}", Proof("currencies"),
                        "Check applicable costs, currency limits and account scope");
            foreach (var row in Rows("worldQuests", "offers"))
                if (Id(row["questID"]) is { } quest)
                    Lead("WorldQuests", "CompleteWorldQuest", $"quest:{quest}/Offer", Proof("worldQuests", Expiry(row["expiresAt"])),
                        "Verify zone offer, eligibility and expiry");
            foreach (var row in Rows("renown", "factions"))
                if (Id(row["factionID"]) is { } faction)
                    Lead("Renown", "EarnRenown", $"faction:{faction}", Proof("renown"), "Check scope, access and remaining rewards",
                        Flag(row["isUnlocked"]) == false ? CandidateAccess.Blocked : CandidateAccess.Conditional);
            if (Observed("mythicPlus")?["keystone"] is JsonObject stone && Id(stone["challengeMapID"]) is { } map
                && Id(stone["level"]) is { } level)
                Lead("MythicPlus", "CompleteKeystone", $"keystone:{map}/{level}", Proof("mythicPlus"), "Check group and current key");
            if (Observed("delves")?["activeTier"] is JsonObject tier && Id(tier["tier"]) is { } number)
                Lead("Delves", "CompleteDelve", $"tier:{number}", Proof("delves"), "Verify actual instance and access");
        }
        else
        {
            foreach (var row in Rows("legacy", "challenges"))
                if (Id(row["id"]) is { } challenge && Flag(row["earnedByMe"]) != true)
                    Lead("Legacy", "CompleteLegacyChallenge", $"challenge:{challenge}", Proof("legacy"),
                        "Check account and personal criteria separately");
        }

        // Order leads for compact presentation only. Final resource commitments remain with the host.
        return result.Values.OrderBy(c => c.Access).ThenBy(c => c.Interest == -1)
            .ThenByDescending(c => c.Mandatory).ThenByDescending(c => c.Focused)
            .ThenByDescending(c => c.WeightedBenefit).ThenByDescending(c => c.Interest)
            .ThenByDescending(c => c.Confidence).ThenBy(c => c.Id, StringComparer.Ordinal).ToArray();
    }

    private static readonly IReadOnlyDictionary<string, string> ActivityElements =
        GameplayCatalog.Activities.ToDictionary(a => a.Id, a => a.ElementId, StringComparer.Ordinal);

    private static bool? Flag(JsonNode? value) => value is JsonValue field && field.TryGetValue<bool>(out var result) ? result : null;
    private static int? Id(JsonNode? value) => int.TryParse(value?.ToString(), out var id) && id > 0 ? id : null;
    private static long? Expiry(JsonNode? value) => long.TryParse(value?.ToString(), out var expiry) ? expiry : null;
}
