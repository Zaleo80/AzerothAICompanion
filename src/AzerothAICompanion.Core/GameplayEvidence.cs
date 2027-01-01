using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

internal static class GameplayEvidence
{
    internal static bool ValidWindow(GameplayCheck check) =>
        check is { RegionId: null, StartsAt: null, EndsAt: null } ||
        check is { RegionId: > 0 and <= 6, StartsAt: > 0, EndsAt: > 0 } && check.EndsAt > check.StartsAt;

    // Restrict anchors to scalar game facts in the original section. No names, coordinates,
    // free-form text, raw extension objects or wildcard queries can serve as private evidence.
    private static bool MatchesField(JsonObject data, GameplayCheck check)
    {
        if (string.IsNullOrWhiteSpace(check.Field) || check.Field.Length > 100) return false;
        JsonNode? node = data;
        foreach (var key in check.Field.Split('/'))
        {
            if (key.Length == 0 || key is "x" or "y" or "gameplay" or "client" or "observedClient" or "observedAt"
                || !key.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) return false;
            node = node switch
            {
                JsonObject row => row[key],
                JsonArray rows when int.TryParse(key, out var i) && i >= 0 && i < rows.Count => rows[i],
                _ => null
            };
        }
        return node is JsonValue scalar && (scalar.TryGetValue<long>(out _) || scalar.TryGetValue<int>(out _)
            || scalar.TryGetValue<bool>(out _)) && scalar.ToJsonString() == check.Value;
    }

    // Evaluate again on reuse. A current publication alone cannot authorize a private prerequisite.
    internal static string? Objection(CharacterState state, StrategicOpportunity work, long now)
    {
        if (!GameplayAssessment.Matches(work.Domain, work.ElementId, work.ActivityId))
            return "Incompatible gameplay element or activity.";
        var id = work.ElementId ?? GameplayCatalog.ElementFor(work.Domain);
        var client = SqliteKnowledgeStore.ClientKey(state);
        if (id is not null && GameplayCoverage.Restricted(client, id, now))
            return "This element is not available on the current client.";
        if (client is not null && work.ElementId is { } intent && GameplayCoverage.Route(client, intent) == GameplayRoute.PlayerIntent)
        {
            // A broad free-form goal can be associated with an activity by the assessment.
            // A roster, API result or past accomplishment can never supply that intention.
            var linked = state.Objectives.Items.Where(o => work.ObjectiveIds.Contains(o.Id) && o.Status == ObjectiveStatus.Active
                && PlayerObjectives.InScope(o, state, now) && GameplayProgression.Applicable(state, o)
                && (o.CriteriaClientKey.Length == 0 || o.CriteriaClientKey == client)).ToArray();
            if (intent == "CommunityEvents" && !linked.Any(o => o.Definition.Activity is { StartsAt: { } start, EndsAt: { } end }
                && start <= now && end > now && (work.DurationSeconds ?? 0) <= end - now))
                return "A community event needs a current player-supplied time window.";
            if (linked.Length == 0 && !work.Contributions.Any(c => GameplayProgression.Planning(state).Goals
                .Any(g => g.Id == c.GoalId && !g.Rejected && g.Weight > 0)) &&
                !GameplaySignals.Intent(state, client, now).Any(s => s.ElementId == intent && s.Kind == "Intent")
                && SessionActivity.Current(state) is null)
                return "This activity needs current player intent.";
        }
        if (work.GameplayCheck is null && (id is null || GameplayCoverage.Route(client, id) != GameplayRoute.PublicResearch))
            return null;
        if (client is null || work.Source.Origin != "Research" || !StrategicSources.Current(work.Source, state, now))
            return "Verify this content against current edition-specific research.";
        if (work.GameplayCheck is not { } check || string.IsNullOrWhiteSpace(check.ContentId)
            || string.IsNullOrWhiteSpace(check.Phase) || string.IsNullOrWhiteSpace(check.Requirement)
            || string.IsNullOrWhiteSpace(check.Section) || check.Section is "client" or "location" or "map"
            || GameplaySignals.Observed(state, client, now, check.Section) is not { Count: > 0 } observed
            || state.Sections[check.Section].ObservedAt != check.ObservedAt || !MatchesField(observed, check))
            return "Verify the content, phase and prerequisite against a matching character observation.";
        if (!ValidWindow(check) || (work.Domain == "Events" || id == "SeasonalProgress") && check.StartsAt is null
            || check.StartsAt is { } start && (now < start || now >= check.EndsAt
                || work.DurationSeconds > check.EndsAt - now || GameplayProbes.Region(state, now) != check.RegionId))
            return "Verify the current regional occurrence and remaining time.";
        return null;
    }

    internal static void Project(CharacterState state, long now, JsonObject payload, HashSet<string> relevant)
    {
        if (state.Preferences.IsBankAlt || SqliteKnowledgeStore.ClientKey(state) is not { } client
            || GameplayCoverage.IsRetail(client) is null) return;
        // A fresh reassessment does not reintroduce retained proposal evidence.
        var captured = payload["strategicContext"]?["gameplayCandidates"] is null
            ? state with { Strategy = state.Strategy with { Opportunities = [] } } : state;
        var interests = GameplayInterests.Current(state, now);
        var domains = interests.Where(i => i.ElementId.Length == 0).Select(i => i.DomainId).ToHashSet();
        var rows = GameplayCoverage.Register(client, now).Where(c => c.Route != GameplayRoute.Standard).ToArray();
        var signals = GameplaySignals.Capture(captured, now).Concat(GameplayProbes.Capture(state, now))
            .OrderByDescending(s => relevant.Contains(s.ElementId)).ThenByDescending(s => s.Kind == "Intent")
            .ThenByDescending(s => s.ObservedAt).ToArray();
        var top = signals.DistinctBy(s => (s.ElementId, s.Kind)).Take(12).ToArray();
        foreach (var signal in top.Where(s => s.Kind == "Intent")) relevant.Add(signal.ElementId);
        var lookup = relevant.Concat(rows.Where(c => domains.Contains(c.DomainId)).Select(c => c.ElementId))
            .Concat(top.Select(s => s.ElementId)).Where(id => !GameplayCoverage.Restricted(client, id, now));
        payload["gameplayEvidence"] = JsonSerializer.SerializeToNode(new
        {
            client, regionId = GameplayProbes.Region(state, now),
            unavailable = rows.Where(c => c.Availability == "Unavailable").Select(c => c.ElementId),
            onHold = rows.Where(c => c.Availability == "OnHold").Select(c => c.ElementId),
            researchElements = rows.Where(c => c.Route == GameplayRoute.PublicResearch).Select(c => c.ElementId),
            signals = top, omitted = signals.Length - top.Length, publicLeads = GameplayResearch.Context(client, lookup)
        }, Protocol.Json);
    }

    // Local diagnostic dimensions. Never promote an observation to access, intent or a reward.
    internal static object[] Outcomes(CharacterState state, long now)
    {
        if (SqliteKnowledgeStore.ClientKey(state) is not { } client) return [];
        var signals = GameplaySignals.Capture(state, now).Concat(GameplayProbes.Capture(state, now)).ToLookup(s => s.ElementId);
        var explicitIds = GameplayInterests.Current(state, now).Select(i => i.ElementId).ToHashSet();
        var work = state.Strategy.Opportunities.Where(o => o.ElementId is not null && StrategicSources.Current(o.Source, state, now))
            .ToLookup(o => o.ElementId);
        return GameplayCoverage.Register(client, now).Where(c => c.Route != GameplayRoute.Standard).Select(c =>
        {
            var facts = signals[c.ElementId];
            var options = work[c.ElementId];
            return (object)new
            {
                c.ElementId, route = c.Route.ToString(),
                intent = explicitIds.Contains(c.ElementId) || facts.Any(s => s.Kind == "Intent"),
                mechanic = GameplayCoverage.Restricted(client, c.ElementId, now) ? c.Availability :
                    options.Any(o => o.Source.Origin == "Research") ? "Cited" : "Unknown",
                eligibility = options.Any(o => o.GameplayCheck is not null && Objection(state, o, now) is null)
                    ? "Prerequisite anchored" : "Unknown",
                observed = facts.Any(s => s.Kind == "Observation"),
                manualCredit = facts.Any(s => s.Kind == "Completion" && s.Manual),
                observedCredit = facts.Any(s => s.Kind == "Completion" && !s.Manual)
            };
        }).ToArray();
    }
}
