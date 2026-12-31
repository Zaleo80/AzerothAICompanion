using System.Text.Json;

namespace AzerothAICompanion.Core;

/// <summary>Current researched quest destinations supersede older alternatives, not other quest phases.</summary>
public static class ResearchMapPins
{
    private const long Lifetime = 7 * 86400;
    private static string Identity(MapPoi pin) => JsonSerializer.Serialize(pin, Protocol.Json);
    private static (int? Quest,int Map,string Phase) Scope(MapPoi pin)=>(pin.QuestId,pin.MapId,pin.QuestPhase);
    public static List<ResearchKnowledge> Latest(IEnumerable<ResearchKnowledge> entries) => entries
        .GroupBy(e=>e.Location.QuestId is >0 ? $"quest:{e.Location.QuestId}:{e.Location.MapId}:{e.Location.QuestPhase}" : "pin:"+e.Location.Id)
        .SelectMany(group=>
        {
            var latest=group.Max(e=>e.ResearchedAt);
            return group.Where(e=>e.ResearchedAt==latest);
        }).DistinctBy(e=>e.Location.Id).ToList();
    public static List<MapPoi> Resolve(CharacterState state, long? now = null) =>
        ChatMapAnnotations.Read(state, now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Select(entry => entry.Location)
            .Concat(ForPlan(state, now)).DistinctBy(pin => pin.Id).ToList();

    // Keep research/scheduling identity independent of local map observations.
    public static List<MapPoi> ForLocalPlan(CharacterState state, long? now = null) =>
        ForPlan(AtAssessment(state, now), now).Select(pin => QuestMapLocations.Resolve(state, pin)).ToList();

    // Older assessments sampled the clock again when recording pins. At that boundary
    // use only evidence already present in the applied, cited receipt for this snapshot.
    private static CharacterState AtAssessment(CharacterState state, long? now)
    {
        if (now != state.AssessedAt || state.AssessedAt <= 0 || state.LastAdviceBatchId is not {} batch
            || !state.Receipts.TryGetValue(batch, out var cached)
            || cached.Receipt is not { Applied:true, WebResearchPerformed:true, Purpose:RequestPurpose.Assessment,
                MapPins:{} pins } receipt || receipt.BatchId != batch || receipt.CharacterId != state.CharacterId
            || receipt.SnapshotVersion != state.AssessedVersion || receipt.GeneratedAt != now
            || SqliteKnowledgeStore.ClientKey(state with { Sections = state.AssessedSections }) != SqliteKnowledgeStore.ClientKey(state))
            return state;
        var late = state.Research.Where(r => r.ResearchedAt == state.AssessedAt + 1
            && r.ExpiresAt == r.ResearchedAt + Lifetime).ToList();
        if (late.Count == 0) return state;
        var cited = pins.Where(p => receipt.Sources.Any(s => s.Url == p.SourceUrl)).Select(Identity).ToHashSet();
        cited.IntersectWith(state.AdviceMapPins.Select(Identity));
        return state with { Research = state.Research.Select(r => late.Contains(r) && cited.Contains(Identity(r.Location))
            ? r with { ResearchedAt = receipt.GeneratedAt, ExpiresAt = receipt.GeneratedAt + Lifetime } : r).ToList() };
    }

    public static List<MapPoi> ForPlan(CharacterState state, long? now = null) =>
        RequestedSteps.WithDestinations(state, Selected(Evidence(state,now),ActiveItinerary(state)), now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    private static ProgressionItinerary? ActiveItinerary(CharacterState state) =>
        state.Advice.Itinerary is {Structured:true} plan && plan.Text==state.Advice.NextSteps.Trim() ? plan : null;

    internal static List<MapPoi> AppliedPins(CharacterState captured, Recommendation answer) => answer.AppendPins
        ? (answer.MapPins ?? []).Concat(captured.AdviceMapPins).DistinctBy(p => p.Id).Take(128).ToList()
        : answer.MapPins ?? captured.AdviceMapPins;

    internal static List<ResearchKnowledge> AppliedResearch(CharacterState current, CharacterState captured,
        Recommendation answer, long now)
    {
        var prior = CharacterResearch.Read(current);
        if (answer.CapturedResearch is { } cache && answer.Advice?.Itinerary is { } plan)
        {
            // A repair may refer to a verified cache record not yet in the character
            // snapshot. Carry only selected, owned records with their original lifetime.
            var keys = plan.Actions.SelectMany(a => a.DestinationKeys).ToHashSet(StringComparer.Ordinal);
            prior.AddRange(cache.Where(r => r.OwnerCharacterId == captured.CharacterId &&
                r.ClientKey == SqliteKnowledgeStore.ClientKey(captured) && r.ResearchedAt <= now && r.ExpiresAt > now &&
                (keys.Contains(r.Location.Id) || r.Location.ItineraryKey is { } key && keys.Contains(key))));
        }
        return Latest(prior.Concat(SelectedStops(captured, answer, now)).Concat(FromAnswer(captured, answer, now)));
    }

    internal static List<MapPoi> Candidates(CharacterState state,Recommendation answer,long now)
    {
        var incoming = FromAnswer(state,answer,now).Select(entry=>entry.Location).Where(pin => pin.MapId < 1_000_000_000).ToList();
        var replaced = incoming.Where(p=>p.QuestId is >0).Select(Scope).ToHashSet();
        // Match the phase supersession used by Latest after persistence. A repeated
        // itinerary key for the same phase must not compete with its previous version.
        return [..PriorDestinations(Evidence(state,now), incoming).Where(p=>!replaced.Contains(Scope(p))),..incoming];
    }

    // Corrections can cite a new position under the same plan-local key. Keep the
    // older record searchable by ID, but never let it bind a second stop to the key.
    private static IEnumerable<MapPoi> PriorDestinations(IEnumerable<MapPoi> prior, List<MapPoi> current)
    {
        var keys = current.Where(p => p.QuestId is not > 0 && p.ItineraryKey is { Length: > 0 })
            .Select(p => p.ItineraryKey).ToHashSet(StringComparer.Ordinal);
        return prior.Select(p => p.QuestId is not > 0 && keys.Contains(p.ItineraryKey)
            ? p with { ItineraryKey = null } : p);
    }

    // Selection belongs to this itinerary. Never write a derived flag back into research.
    internal static List<MapPoi> Selected(List<MapPoi> evidence, ProgressionItinerary? itinerary)
    {
        if (itinerary is not { Structured:true }) return evidence;
        var selected = new HashSet<string>();
        foreach (var action in itinerary.Actions.Where(a=>a.RequiresDestination && a.DestinationKeys.Count>0))
        {
            var matches = action.DestinationKeys.Select(key=>evidence.Where(p=>p.Id==key || p.ItineraryKey==key).ToList()).ToList();
            if (matches.Any(group=>group.Count!=1)) continue;
            var pins = matches.Select(group=>group.Single()).ToList();
            if (pins.Any(p=>p.Geometry is not ("Point" or "Area") || !p.Valid
                || (!p.NextStep || p.QuestId is >0 && action.Requirements.Count>0)
                    && !MatchesPhase(action,p))) continue;
            foreach (var p in pins) selected.Add(p.Id);
        }
        return evidence.Select(p=>!p.NextStep && selected.Contains(p.Id) ? p with {NextStep=true} : p).ToList();
    }

    internal static bool MatchesPhase(ItineraryAction action, MapPoi pin) => pin.QuestId is >0
        && action.Requirements.Any(r=>r.QuestId==pin.QuestId && r.Phase==pin.QuestPhase);

    public static IEnumerable<MapPoi> Searchable(CharacterState state, long now) =>
        SearchEvidence(state,now).Select(entry=>entry.Location);

    internal static IEnumerable<ResearchKnowledge> SearchEvidence(CharacterState state,long now)
    {
        var research=VerifiedEntries(state,now);
        var byId=research.ToLookup(entry=>entry.Location.Id,StringComparer.Ordinal);
        var ordinary=VerifiedPins(state,research,now).Where(pin=>pin.MapId<1_000_000_000).ToList();
        var selected=Selected(ordinary,ActiveItinerary(state));
        var evidence=selected.Select(pin=>byId[pin.Id].Single() with {Location=pin});
        return ChatMapAnnotations.Read(state,now).Concat(RequestedSteps.Destinations(state,now)).Concat(evidence)
            .OrderByDescending(entry=>entry.ResearchedAt).DistinctBy(entry=>entry.Location.Id);
    }

    internal static List<MapPoi> Evidence(CharacterState state, long? now) =>
        Verified(state, now).Where(pin => pin.MapId < 1_000_000_000).ToList();

    public static IEnumerable<MapPoi> FloorObjectives(CharacterState state, int floor, long now) =>
        Verified(state, now).Where(pin => floor >= 1_000_000_000 && pin.MapId == floor
            && pin.Category == "Quest" && pin.QuestId > 0 && !pin.QuestStart && !pin.NextStep && !pin.RouteDestination
            && pin.QuestPhase is "Objective" or "TurnIn" && pin.Geometry is "Point" or "Area"
            && MapRelevance.Includes(pin, state));

    private static List<MapPoi> Verified(CharacterState state, long? now)
    {
        var at = now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return VerifiedPins(state,VerifiedEntries(state,at),at);
    }

    private static List<MapPoi> VerifiedPins(CharacterState state,List<ResearchKnowledge> research,long at)
    {
        var supported = research.Select(entry => Identity(entry.Location)).ToHashSet(StringComparer.Ordinal);
        return Combine(state, state.AdviceMapPins.Where(pin => supported.Contains(Identity(pin))), research, at);
    }

    internal static List<ResearchKnowledge> VerifiedEntries(CharacterState state,long at)
    {
        var key = SqliteKnowledgeStore.ClientKey(state);
        if (key is null) return [];
        return Latest(CharacterResearch.Read(state).Where(entry => entry.ClientKey == key
            && entry.ResearchedAt > 0 && entry.ResearchedAt <= at && entry.ExpiresAt > at
            && entry.ExpiresAt <= entry.ResearchedAt + Lifetime && ResearchCoordinates.Accepts(state, entry.Location)
            && !entry.Location.Personal && entry.Location.CharacterId is null && !string.IsNullOrWhiteSpace(entry.Evidence)
            && Uri.TryCreate(entry.Location.SourceUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            && !GameProduct.ConflictingSource(uri, GameProduct.Retail(state))));
    }

    // Historical identity can deduplicate an itinerary after evidence expires. It never grants
    // permission to display a marker, solve a route or request research.
    internal static List<MapPoi> PlanIdentity(CharacterState state) =>
        RequestedSteps.WithDestinations(state, Selected(Combine(state, state.AdviceMapPins, Latest(CharacterResearch.Read(state)), DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            .Where(pin => pin.MapId < 1_000_000_000).ToList(), ActiveItinerary(state)), null);

    private static List<MapPoi> Combine(CharacterState state, IEnumerable<MapPoi> pins, List<ResearchKnowledge> research, long now)
    {
        var current=pins.Where(p=>p.Valid && (p.CharacterId is null || p.CharacterId==state.CharacterId)).DistinctBy(p=>p.Id).ToList();
        var chatOnly = ChatMapAnnotations.Read(state, now)
            .Select(entry => entry.Location.Id).Except(current.Select(pin => pin.Id)).ToHashSet(StringComparer.Ordinal);
        var scopes=current.Where(p=>p.QuestId is >0).Select(Scope).ToHashSet();
        return current.Concat(PriorDestinations(research.Select(e=>e.Location), current)
            .Where(p=>!chatOnly.Contains(p.Id) && (p.QuestId is not >0 || !scopes.Contains(Scope(p))))).DistinctBy(p=>p.Id).ToList();
    }

    // Offer verified quest stops to the next assessment without treating an old route, a chat
    // journey, an access point or the player's position as evidence for a new objective.
    internal static IEnumerable<ResearchKnowledge> JourneyStops(CharacterState state, long now)
    {
        if (!state.NavigationOptions.Enabled || state.NavigationNetwork is not { NativeRoutes: false } graph
            || graph.ClientKey != SqliteKnowledgeStore.ClientKey(state) || !NavigationNetworks.Valid(graph)
            || graph.ResearchedAt > now || graph.ExpiresAt <= now || graph.ExpiresAt - graph.ResearchedAt > Lifetime
            || !ProgressionItineraries.MatchesNetwork(state, graph)) yield break;
        var at = Math.Max(graph.ResearchedAt, graph.UpdatedAt);
        var cited = state.Receipts.Values.Select(item => item.Receipt).Where(receipt =>
                receipt.CharacterId == state.CharacterId && receipt.Purpose == RequestPurpose.Assessment
                && receipt.Applied && receipt.WebResearchPerformed && receipt.GeneratedAt >= at
                && receipt.GeneratedAt <= now && receipt.GeneratedAt - at <= 300)
            .SelectMany(receipt => receipt.Sources).Select(source => source.Url).ToHashSet(StringComparer.Ordinal);
        if (cited.Count == 0) yield break;
        var itinerary = ProgressionItineraries.For(state);
        if (!itinerary.Structured) yield break;
        var known = Evidence(state,now);
        foreach (var stop in graph.Stops)
        {
            if (stop.QuestId <= 0 || stop.QuestPhase is not ("TurnIn" or "Objective")
                || known.Any(pin => pin.QuestId == stop.QuestId && pin.QuestPhase == stop.QuestPhase)
                || !itinerary.Actions.Any(action => action.Number == stop.AdviceStep && action.RequiresDestination
                    && action.Requirements.Contains(new(stop.QuestId,stop.QuestPhase)))) continue;
            var node = graph.Nodes.Single(n => n.Id == stop.NodeId);
            if (node.AccessToken.Length != 0 || !cited.Contains(node.SourceUrl)) continue;
            var id = "journey:" + NavigationNetworks.Fingerprint(JsonSerializer.Serialize(new
                { graph.ClientKey, stop.QuestId, stop.QuestPhase, node.MapId, node.Name, node.X, node.Y, node.SourceUrl }, Protocol.Json));
            var pin = new MapPoi(id, node.MapId, node.Name, "Quest", node.X, node.Y, "Sourced quest destination",
                node.SourceUrl, QuestId:stop.QuestId, QuestPhase:stop.QuestPhase);
            if (pin.Valid && MapRelevance.Includes(pin,state))
                yield return new(graph.ClientKey, graph.ResearchedAt, graph.ExpiresAt, pin,
                    "Cited quest phase from accepted navigation research", state.CharacterId);
        }
    }

    internal static IEnumerable<ResearchKnowledge> SelectedStops(CharacterState state, Recommendation answer, long now)
    {
        if (answer.Advice?.Itinerary is not { Structured:true } itinerary) return [];
        return JourneyStops(state,now).Where(stop => itinerary.Actions.Any(action => action.RequiresDestination
            && action.DestinationKeys.Contains(stop.Location.Id) && MatchesPhase(action,stop.Location)));
    }

    internal static List<ResearchKnowledge> FromAnswer(CharacterState state, Recommendation answer, long now)
    {
        var key = SqliteKnowledgeStore.ClientKey(state);
        if (key is null || !answer.WebResearchPerformed) return [];
        return (answer.MapPins ?? []).Take(128).Where(pin => ResearchCoordinates.Accepts(state, pin) && !pin.Personal && pin.CharacterId is null
            && answer.Sources.Any(source => source.Url == pin.SourceUrl)
            && Uri.TryCreate(pin.SourceUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            && !GameProduct.ConflictingSource(uri, GameProduct.Retail(state)))
            .Select(pin => new ResearchKnowledge(key, now, now + Lifetime, pin, OwnerCharacterId: state.CharacterId)).ToList();
    }
}
