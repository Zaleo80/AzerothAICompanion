using System.Text.Json.Nodes;
using System.Text.Json;

namespace AzerothAICompanion.Core;

public sealed record NavigationOptions(List<string>? CompletedStops = null, bool Enabled = true);
public sealed record NavigationJoin(int MapId,MapPoint Position);
public sealed record NavigationAbility(int MapId, MapPoint Position, string Label);
public sealed record NavigationPresentation(NavigationRoute Route, List<MapPoi> Paths, string Text,
    List<Citation> Sources, NavigationStop? NextStop = null, string? CompletionKey = null,NavigationJoin? Join=null,
    NavigationAbility? Hearthstone=null, bool NeedsResearch=false, bool Complete=false, bool Retained=false, bool LocalOnly=false,
    long UpdatedAt=0, bool DirectionsCurrent=false, bool LocalDirections=false, string RouteDestinationKey="")
{
    public NavigationTravelProgress? TravelProgress {get;init;}
    public string LocalRouteNotice {get;init;}="";
    public bool UnresolvedApproach {get;init;}
    public bool UnresolvedOriginApproach {get;init;}
    internal bool BlockedByOriginFloor {get;init;}
    internal NavigationNode? FloorChange {get;init;}
    internal int? FloorChangeAtStep {get;init;}
    internal int? FloorChangeBeforeStep {get;init;}
    internal string? TransferNotice {get;init;}
    internal CityReturn? ReturnHome {get;init;}
    internal bool FlightOption {get;init;}
    internal bool OnlyMissingBind {get;init;}
    internal TravelStepChecks? TravelStepChecks {get;init;}
    public bool WalkingGap {get;init;}
}

/// <summary>Projects the current observation onto a sourced road, then plans the ordered advice stops locally.</summary>
public static class NavigationPlanner
{
    internal static NavigationAbility? HearthstoneMarker(NavigationRoute route, int originMap, MapPoint origin)
    {
        var hearth = route.Legs.FirstOrDefault(l => l.Edge.Mode == "Hearthstone");
        var castAtOrigin = hearth is not null && hearth == route.Legs.FirstOrDefault() && hearth.Edge.FromAnywhere;
        return hearth is null ? null : new(castAtOrigin ? originMap : hearth.From.MapId,
                castAtOrigin ? origin : hearth.From.Position,
                (hearth.WaitSeconds > 0 ? $"Wait {DurationFormat.FromMinutes((long)Math.Ceiling(hearth.WaitSeconds / 60))}, then use Hearthstone" : "Use Hearthstone") + " → " + hearth.To.Name);
    }
    public static bool AwaitingAssessment(CharacterState state)
    {
        if (state.Strategy.PendingPresentation is not null) return true;
        if (PlayerObjectives.PlanChanged(state)) return true;
        // Routine budget, durability and travel observations are handled by the local solver.
        // They cannot pause a journey until an assessment that these observations never schedule.
        var local = ChecklistPlanning.LocalProgress(state);
        if (PriorityScheduling.ContextPending(state)) return true;
        if ((!local && SessionScheduling.HasWork(state)
            || state.UncertainBatchId is not null && state.UncertainWorkKind != AdviceWorkKind.Navigation)
            && !PriorityScheduling.DeferredLogout(state)) return true;
        if (state.AssessedSections.Count == 0) return false;
        if (!local && (!ObservationComparison.NavigationQuestsEquivalent(state.AssessedSections.GetValueOrDefault("quests"), state.Sections.GetValueOrDefault("quests"))
            || !ObservationComparison.Equivalent("completedQuests", state.AssessedSections.GetValueOrDefault("completedQuests"),
                state.Sections.GetValueOrDefault("completedQuests")))) return true;
        var before = state.AssessedSections.GetValueOrDefault("character");
        var after = state.Sections.GetValueOrDefault("character");
        return before?.Status != after?.Status || new[] { "level", "faction", "classToken" }.Any(field =>
            !JsonNode.DeepEquals(before?.Data?[field], after?.Data?[field]));
    }

    public static NavigationPresentation Build(CharacterState? state, PlayerMapSnapshot? snapshot, NavigationNetwork? reference, long now)
    {
        NavigationPresentation Empty(string text, bool research = false, bool complete = false)
        {
            var saved = state?.NavigationOptions.Enabled == true ? state.Advice.Navigation.Trim() : "";
            var retain = !complete && saved.Length > 0 && state?.CharacterId != ObservationEngine.GeneralChat;
            var updatedAt = retain ? state?.Receipts.Values.Select(entry => entry.Receipt)
                .Where(receipt => receipt.Applied && receipt.Purpose != RequestPurpose.Chat
                    && receipt.Advice?.Navigation?.Trim() == saved)
                .Select(receipt => receipt.GeneratedAt).DefaultIfEmpty(0).Max() ?? 0 : 0;
            // Keep diagnostics on the route model, outside the player's directions.
            var result = new NavigationPresentation(NavigationRoute.Empty(text), [], retain ? saved : "",
                [], NeedsResearch: research, Complete: complete, Retained: retain, UpdatedAt: updatedAt);
            return state is null ? result : NavigationDirections.Present(state, result, now);
        }
        if (state is null || state.CharacterId == ObservationEngine.GeneralChat) return Empty("");
        if (!state.NavigationOptions.Enabled) return Empty("Pathfinding disabled.");
        if (AwaitingAssessment(state))
            return Empty("An updated assessment is pending. Previous navigation remains visible until a complete replacement is ready; it may reflect earlier observations. ChatGPT → Update advice is also available.");
        var graph = NavigationReferences.PlanningContext(state, now, reference);
        if (graph is null) return Empty("No current sourced navigation network is saved. Navigation research is needed for the next advice steps.", true);
        var structured=ProgressionItineraries.For(state).Structured;
        var adviceChanged = (structured||graph.AdviceFingerprint.Length>0)&&!ProgressionItineraries.MatchesNetwork(state,graph);
        if (graph.GoalFingerprint.Length > 0 && graph.GoalFingerprint != NavigationNetworks.Goals(state))
            return Empty("Character goals or preferences changed. Navigation research is needed for the updated shared plan.", true);
        var nodes = graph.Nodes.ToDictionary(n => n.Id);
        var access = Access(state,now);
        bool PlannedFollowup(NavigationStop stop) => stop.QuestId > 0 && stop.QuestPhase == "TurnIn" && stop.Completion == "Manual"
            && graph.Stops.TakeWhile(previous => previous != stop).Any(previous => previous.AdviceStep == stop.AdviceStep
                && previous.QuestId == stop.QuestId && previous.QuestPhase == "Objective" && Eligible(previous, state));
        bool RouteEligible(NavigationStop stop) => Eligible(stop, state) || PlannedFollowup(stop);
        bool ObservedObjectiveDone(NavigationStop stop) => stop.QuestId > 0 && stop.QuestPhase == "Objective"
            && Eligible(stop with { QuestPhase = "TurnIn" }, state);
        var adviceLines = ProgressionItineraries.For(state).Actions.Take(MainAdvice.DisplayLimit(state)).Select(action=>(action.Number,action.Text)).ToList();
        // Validate coverage before filtering observed completions. A missing earlier destination must
        // never disappear merely because a later hub has a connected, inexpensive route.
        var blockedAction = 0;
        if (!structured&&!adviceChanged && graph.Stops.Count > 0)
        {
            for (var index = 0; index < adviceLines.Count; index++)
            {
                var action = adviceLines[index];
                var matchingStops = graph.Stops.Where(stop => stop.AdviceStep == action.Number).ToList();
                var readyQuests = state.Plan.Steps.Where(step => step.Phase == "TurnIn" && MentionsQuest(action.Text, step));
                if (action.Number != index + 1
                    || matchingStops.Count == 0 && graph.NonTravelAdviceSteps?.Contains(action.Number) != true
                    || matchingStops.Any(stop => !RouteEligible(stop) && !ObservedObjectiveDone(stop)
                        && state.NavigationOptions.CompletedStops?.Contains(CompletionKey(graph, stop)) != true)
                    || readyQuests.Any(quest => !matchingStops.Any(stop => stop.QuestId == quest.QuestId && stop.QuestPhase == quest.Phase)))
                { blockedAction = index + 1; break; }
            }
        }
        if(!adviceChanged && graph.Stops.Where(stop=>ObjectivePlanner.IsOpportunistic(state,stop.QuestId))
            .OrderBy(stop=>stop.AdviceStep).FirstOrDefault() is { } backgroundStop)
            blockedAction=blockedAction==0 ? backgroundStop.AdviceStep : Math.Min(blockedAction,backgroundStop.AdviceStep);
        var stops = (adviceChanged ? [] : graph.Stops).OrderBy(s => s.AdviceStep).Where(RouteEligible)
            .Where(s => !ObservedObjectiveDone(s))
            .Where(s => blockedAction == 0 || s.AdviceStep < blockedAction)
            .Where(s => s.Completion != "LearnFlight" || !access.Contains(nodes[s.NodeId].AccessToken))
            .Where(s => state.NavigationOptions.CompletedStops?.Contains(CompletionKey(graph, s)) != true).ToList();
        var missingLater = blockedAction > 0;
        if(structured)
        {
            stops=[];blockedAction=0;missingLater=false;
            var pins=ResearchMapPins.ForPlan(state,now);var checks=NextStepChecklist.Current(state,now);
            foreach(var action in ProgressionItineraries.For(state).Actions.Take(MainAdvice.DisplayLimit(state)))
            {
                if(!action.RequiresDestination||checks.Any(check=>check.Number==action.Number&&check.CompletedAt is not null))continue;
                var selected=MainAdvice.DestinationPins(state,action.Number,action.Text,pins);
                if(!ProgressionItineraries.CompleteBindings(action,selected))
                {
                    var researched=adviceChanged?[]:graph.Stops.Where(stop=>stop.AdviceStep==action.Number).ToList();
                    if(researched.Count>0){stops.AddRange(researched.Where(stop=>!ObservedObjectiveDone(stop)));continue;}
                    blockedAction=action.Number;missingLater=true;break;
                }
                var bound=new List<NavigationStop>();
                foreach(var pin in selected)
                {
                    var node=graph.Nodes.FirstOrDefault(node=>node.MapId==pin.MapId&&NavigationNetworks.Distance(node.Position,new(pin.X,pin.Y))<=.0001);
                    if(node is null){blockedAction=action.Number;missingLater=true;break;}
                    bound.Add(new(action.Number,node.Id,pin.QuestId??0,pin.QuestPhase??"Objective"));
                }
                if(missingLater)break;
                stops.AddRange(bound.Where(stop=>!ObservedObjectiveDone(stop)&&state.NavigationOptions.CompletedStops?.Contains(CompletionKey(graph,stop))!=true));
            }
        }
        else if (adviceChanged || graph.Stops.Count == 0 && adviceLines.Count > 0)
        {
            // Rebind only current grounded quest actions. Old service stops/order cannot survive a prose refresh by assumption.
            var pins = ResearchMapPins.ForPlan(state, now);
            for (var index = 0; index < adviceLines.Count; index++)
            {
                if (adviceLines[index].Number != index + 1) { blockedAction = index + 1; missingLater = true; break; }
                var step = state.Plan.Steps.FirstOrDefault(step => MentionsQuest(adviceLines[index].Text, step));
                if (!adviceChanged && graph.NonTravelAdviceSteps?.Contains(index + 1) == true && step?.Phase != "TurnIn") continue;
                var pin = step is null ? null : pins.FirstOrDefault(p => p.QuestId == step.QuestId && p.QuestPhase == step.Phase && p.Valid);
                if (step is null)
                {
                    var destinations = pins.Where(p => p.Valid && p.NextStep && p.Geometry == "Point" && p.QuestId is not > 0
                        && MapRelevance.Includes(p, state) && System.Text.RegularExpressions.Regex.IsMatch(adviceLines[index].Text,
                            @"(?<![\p{L}\p{N}])" + System.Text.RegularExpressions.Regex.Escape(p.Name) + @"(?![\p{L}\p{N}])",
                            System.Text.RegularExpressions.RegexOptions.IgnoreCase)).DistinctBy(p => (p.Name, p.MapId, p.X, p.Y)).ToList();
                    if (destinations.Count == 1) pin = destinations[0];
                }
                var node = pin is null ? null : graph.Nodes.FirstOrDefault(n => n.MapId == pin.MapId
                    && NavigationNetworks.Distance(n.Position, new(pin.X, pin.Y)) <= .0001);
                if (node is null) { blockedAction = index + 1; missingLater = true; break; }
                var stop = new NavigationStop(index + 1, node.Id, step?.QuestId ?? 0, step?.Phase ?? "Objective");
                if (state.NavigationOptions.CompletedStops?.Contains(CompletionKey(graph, stop)) == true) continue;
                if (!Eligible(stop, state)) { blockedAction = index + 1; missingLater = true; break; }
                stops.Add(stop);
            }
        }
        else if (graph.Stops.Count == 0)
        {
            // Match the displayed fallback actions. Item requirements do not establish acquisition destinations.
            foreach (var step in state.Plan.NumberedSteps(state).Where(step=>!ObjectivePlanner.IsSuggestedForAbandonment(state,step.QuestId)))
            {
                var pin = ResearchMapPins.ForPlan(state, now).FirstOrDefault(p => p.QuestId == step.QuestId && p.QuestPhase == step.Phase && p.Valid);
                var node = pin is null ? null : graph.Nodes.Where(n => n.MapId == pin.MapId && (n.Name.Equals(pin.Name, StringComparison.OrdinalIgnoreCase)
                        || NavigationNetworks.Distance(n.Position, new(pin.X,pin.Y)) <= .001))
                    .OrderBy(n => NavigationNetworks.Distance(n.Position, new(pin.X, pin.Y))).FirstOrDefault();
                if (node is null || NavigationNetworks.Distance(node.Position, new(pin!.X, pin.Y)) > .012)
                { missingLater = true; break; }
                var stop = new NavigationStop(stops.Count + 1, node.Id, step.QuestId, step.Phase);
                if (state.NavigationOptions.CompletedStops?.Contains(CompletionKey(graph, stop)) != true) stops.Add(stop);
            }
        }
        var coverageGap = blockedAction > 0
            ? $"Advice action {blockedAction} lacks matching main-route coverage. Navigation pauses before that action. Navigation research runs automatically when enabled and ready; ChatGPT → Research navigation is also available."
            : "";
        if (stops.Count == 0) return Empty(missingLater ? coverageGap.Length > 0 ? coverageGap : "The next advice destination needs a sourced road connection. Navigation research is needed."
            : "No matching unfinished navigation stops remain. Research the next advice actions when needed.", missingLater, complete: !missingLater);
        // A sourced destination can be beside a road rather than an endpoint of its centerline.
        // Attach a routing access point to existing geometry; never draw the unverified final approach.
        var roadAccess = new Dictionary<string, string>();
        var unresolvedApproaches = new HashSet<string>();
        var usableTransports = TravelEvidence.ApplyHearthstone(TravelEvidence.ApplyFares(graph, state, now), state, now).Edges
            .Where(edge => edge.Mode is not ("Walk" or "Mount") && (edge.CostCopper >= 0 || edge.Mode == "Flight")
                && edge.Requirements.All(access.Contains)).Select(edge => edge.Id).ToHashSet();
        foreach (var stop in stops.DistinctBy(stop => stop.NodeId))
        {
            if (graph.Edges.Any(edge => (edge.From == stop.NodeId || edge.To == stop.NodeId)
                && (edge.HasGroundGeometry || usableTransports.Contains(edge.Id)))) continue;
            var target = nodes[stop.NodeId];
            if (graph.Nodes.Count >= 511 || graph.Edges.Count >= 2046) continue;
            var accessPoint = ProjectStart(graph, target.MapId, target.Position,
                "local:access:" + roadAccess.Count, maximumGap: .012, allowAbilities: false);
            // Town interiors and search areas often have no mapped final corridor. Still plot
            // the supported roads toward a nearby manual destination, without drawing a gap,
            // calling that approach verified or allowing proximity to complete the stop.
            if (accessPoint is null && stop.Completion == "Manual")
            {
                accessPoint = ProjectStart(graph, target.MapId, target.Position,
                    "local:access:" + roadAccess.Count, maximumGap: .06, allowAbilities: false);
                if (accessPoint is not null) unresolvedApproaches.Add(stop.NodeId);
            }
            if (accessPoint is null) continue;
            graph = accessPoint.Value.Graph;
            roadAccess[stop.NodeId] = accessPoint.Value.Origin;
        }
        string RouteNode(string id) => roadAccess.GetValueOrDefault(id, id);
        var routingStops = stops.Select(stop => stop with { NodeId = RouteNode(stop.NodeId) }).ToList();
        var needsResearch = missingLater || unresolvedApproaches.Count > 0 || routingStops.Any(stop => !graph.Edges.Any(edge =>
            (edge.From == stop.NodeId || edge.To == stop.NodeId) && (edge.HasGroundGeometry || edge.Mode is not ("Walk" or "Mount"))))
            || !ConnectedStops(graph, routingStops);
        snapshot ??= PlayerMapSnapshot.From(state);
        if (snapshot.Position is null || snapshot.MapId is null)
            return Empty("A saved or opted-in visual map position is needed to start the local route.", needsResearch);
        var destination = stops.FirstOrDefault(s => s.Completion == "Manual") ?? stops[0];
        var priced=TravelEvidence.ApplyHearthstone(TravelEvidence.ApplyFares(graph,state,now),state,now);
        var projected = ProjectStart(priced, snapshot.MapId.Value, snapshot.Position);
        if (projected is null) return Empty("The position is outside the sourced road network. Research a local connection; no off-road shortcut is assumed.", needsResearch);
        var (connected, origin, gap) = projected.Value;
        var budgetContext = TravelNavigation.PlanningContext(state);
        var reserve = StrategicResources.TravelReserve(state, now, graph.ReservedCopper);
        var budget = budgetContext.MoneyCopper is { } ceiling ? Math.Max(0, ceiling - reserve) : (long?)null;
        var faction = state.Sections.GetValueOrDefault("character")?.Data?["faction"]?.ToString() ?? "Unknown";
        var route = NavigationSolver.Find(connected, origin, stops.Select(s => RouteNode(s.NodeId)).ToArray(), budget, faction, access,now:now) with { JoinDistance = gap };
        var baseSeconds = route.Seconds;
        var incidental = new List<string>();
        if (graph.MaximumDetourSeconds > 0 && route.CompletedStops > 0)
        {
            foreach (var opportunity in graph.Opportunities ?? [])
            {
                if (incidental.Count == 2 || stops.Any(s => s.NodeId == opportunity.NodeId)) continue;
                var node = nodes[opportunity.NodeId];
                var pin = new MapPoi("navigation-opportunity:" + node.Id, node.MapId, node.Name, opportunity.Category, node.X, node.Y,
                    "Sourced navigation opportunity", node.SourceUrl, opportunity.Reason,
                    RequiredSkillId: opportunity.RequiredSkillId, GatheringRequiredSkill: opportunity.GatheringRequiredSkill,
                    GatheringNoSkillUpAt: opportunity.GatheringNoSkillUpAt, QuestId: opportunity.QuestId > 0 ? opportunity.QuestId : null,
                    QuestPhase: opportunity.QuestPhase, QuestStart: opportunity.QuestPhase == "Pickup");
                if (opportunity.Category is not ("Mining" or "Herbalism"))
                    pin = state.AdviceMapPins.FirstOrDefault(p => p.NextStep && p.Category == opportunity.Category
                        && p.MapId == node.MapId && p.Name.Equals(node.Name, StringComparison.OrdinalIgnoreCase)
                        && (opportunity.Category != "Quest" || p.QuestId == opportunity.QuestId && p.QuestPhase == opportunity.QuestPhase)) ?? pin with { NextStep = false };
                if (!MapRelevance.Includes(pin, state) || opportunity.Category is not ("Mining" or "Herbalism") && !pin.NextStep) continue;
                if (opportunity.Category == "Quest" && !Eligible(new(1,node.Id,opportunity.QuestId,opportunity.QuestPhase),state)) continue;
                NavigationRoute? best = null; List<NavigationStop>? bestStops = null;
                var reachableStops = stops.Take(route.CompletedStops).ToList();
                for (var at = 0; at < reachableStops.Count; at++)
                {
                    var addedStop = new NavigationStop(reachableStops[at].AdviceStep, node.Id,opportunity.QuestId,opportunity.QuestPhase);
                    if (state.NavigationOptions.CompletedStops?.Contains(CompletionKey(graph,addedStop)) == true) continue;
                    var candidate = reachableStops.ToList(); candidate.Insert(at, addedStop);
                    var found = NavigationSolver.Find(connected, origin, candidate.Select(s => RouteNode(s.NodeId)).ToArray(), budget, faction, access,now:now);
                    if (found.CompletedStops != candidate.Count || found.KnownCostCopper > route.KnownCostCopper
                        || found.Legs.Where(leg => leg.Edge.CostCopper < 0).Any(leg => !route.Legs.Any(old => old.Edge.Id == leg.Edge.Id))
                        || found.Seconds > baseSeconds + graph.MaximumDetourSeconds) continue;
                    if (best is null || found.Seconds < best.Seconds) { best = found; bestStops = candidate; }
                }
                if (best is not null && bestStops is not null)
                { missingLater |= reachableStops.Count < stops.Count; route = best with { JoinDistance = gap };
                    stops = bestStops; incidental.Add(node.Name + ": " + opportunity.Reason); }
            }
        }
        // Keep the safe prefix when a later action lacks coverage. No straight connector is ever drawn.
        var lines = new List<string>();
        if (route.Legs.Count > 0)
        {
            var coveredActions = stops.Take(route.CompletedStops).Select(s => s.AdviceStep).Distinct().Count();
            lines.Add($"**Follow the red dashed route** {(unresolvedApproaches.Count > 0 ? "toward" : "for")} the next {coveredActions} advice action{(coveredActions == 1 ? "" : "s")}. "
                + $"~{DurationFormat.FromMinutes(Math.Max(1, (long)Math.Ceiling(route.Seconds / 60)))}"+(route.HasUnknownFare?".":$"; {Money(route.CostCopper)} travel."));
            if (route.EstimatedFareText(budget) is { } estimatedFare) lines.Add(estimatedFare);
            if (gap > .002 && route.Legs.FirstOrDefault()?.Edge.FromAnywhere!=true) lines.Add("Join the marked road at the red ring nearby.");
            foreach (var (step, index) in stops.Take(route.CompletedStops).Select((step, index) => (step, index)))
            {
                // Several interactions can share one road access point. The solver advances
                // those stops without adding a leg; their actions still belong in the directions.
                var legs = route.Legs.Where(leg => leg.AdviceStep == index + 1).ToList();
                var transfers = legs.Where(l => l.Edge.Mode is not ("Walk" or "Mount" or "Transition"))
                    .Select(l => $"{l.Edge.Mode}: {(l.Edge.FromAnywhere ? "current location" : l.From.Name)} → {l.To.Name}"+(l.Edge.CostCopper>=0?$" ({Money(l.Edge.CostCopper)})"
                        : l.EstimatedFare is { } estimate ? $" (estimated {estimate})" : "")
                        + (l.WaitSeconds>0 ? $"; cooldown wait about {DurationFormat.FromMinutes((long)Math.Ceiling(l.WaitSeconds/60))} included" : "")).ToList();
                lines.Add($"{step.AdviceStep}. **{nodes[step.NodeId].Name}** — "
                    + (PlannedFollowup(step) && !Eligible(step, state) ? "after completing the preceding objective, " : "")
                    + (legs.Count == 0 ? "use the same marked road access."
                        : transfers.Count == 0 ? "follow the marked roads and signed passes." : string.Join("; ", transfers) + "; follow the access walks."));
            }
        }
        var approaches = stops.Take(route.CompletedStops).Where(stop => roadAccess.ContainsKey(stop.NodeId) && !unresolvedApproaches.Contains(stop.NodeId))
            .Select(stop => nodes[stop.NodeId].Name).Distinct().ToList();
        if (approaches.Count > 0) lines.Add("Leave the marked road near " + string.Join(", ", approaches) + " and approach on foot.");
        var unfinishedApproaches = stops.Take(route.CompletedStops).Where(stop => unresolvedApproaches.Contains(stop.NodeId))
            .Select(stop => nodes[stop.NodeId].Name).Distinct().ToList();
        if (unfinishedApproaches.Count > 0) lines.Add("At " + string.Join(", ", unfinishedApproaches)
            + ", find an accessible approach from the marked road on foot; that final approach is not mapped.");
        if (coverageGap.Length > 0) route = route with { Status = coverageGap };
        if (incidental.Count > 0) lines.Add("**On the way:** " + string.Join("; ",incidental)
            + $". Adds about {DurationFormat.FromSeconds(Math.Max(0,(long)Math.Ceiling(route.Seconds-baseSeconds)))}; no extra travel fare.");
        var paths = Paths(route, stops, destination, graph, state, roadAccess);
        var nextStop = stops.FirstOrDefault() is { } first && Eligible(first, state) ? first : null;
        return new(route, paths, string.Join("\n\n", lines), graph.Sources, nextStop,
            nextStop is null ? null : CompletionKey(graph, nextStop),new(snapshot.MapId.Value,
                route.Legs.FirstOrDefault()?.Edge.FromAnywhere==true ? snapshot.Position : connected.Nodes.Single(n=>n.Id==origin).Position),
            HearthstoneMarker(route, snapshot.MapId.Value, snapshot.Position), needsResearch,
            Complete: !needsResearch && route.CompletedStops == route.RequestedStops,
            UpdatedAt: Math.Max(graph.ResearchedAt, graph.UpdatedAt), LocalDirections: route.Legs.Count > 0,
            RouteDestinationKey: MainAdvice.DestinationKey(state));
    }

    public static string CompletionKey(NavigationNetwork network, NavigationStop stop) => "v2:" + NavigationNetworks.Fingerprint(
        JsonSerializer.Serialize(new { network.ResearchedAt, network.AdviceFingerprint, network.GoalFingerprint, Stop = stop }, Protocol.Json));
    private static bool ConnectedStops(NavigationNetwork graph, List<NavigationStop> stops)
    {
        // Check evidence connectivity without a player origin, budget or access assumption.
        // Local inability to afford/use a known connection is not itself a research gap.
        var connections = graph.Nodes.ToDictionary(node => node.Id, _ => new List<string>());
        foreach (var edge in graph.Edges.Where(edge => edge.HasGroundGeometry || edge.Mode is not ("Walk" or "Mount")))
        {
            connections[edge.From].Add(edge.To);
            if (edge.Bidirectional) connections[edge.To].Add(edge.From);
        }
        for (var index = 1; index < stops.Count; index++)
        {
            var visited = new HashSet<string> { stops[index - 1].NodeId };
            var pending = new Queue<string>(visited);
            while (pending.TryDequeue(out var node))
                foreach (var next in connections[node])
                    if (visited.Add(next)) pending.Enqueue(next);
            if (!visited.Contains(stops[index].NodeId)) return false;
        }
        return true;
    }
    private static bool MentionsQuest(string text, ObjectiveStep step) =>
        !string.IsNullOrWhiteSpace(step.Title) && System.Text.RegularExpressions.Regex.IsMatch(text,
            @"(?<![\p{L}\p{N}])" + System.Text.RegularExpressions.Regex.Escape(step.Title) + @"(?![\p{L}\p{N}])",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase)
        || System.Text.RegularExpressions.Regex.IsMatch(text, @"quest(?:=|/)" + step.QuestId + @"(?!\d)");
    private static string Money(long copper) => copper < 0 ? "fare unknown" : copper == 0 ? "free" : copper >= 10000 ? $"{copper / 10000}g {copper / 100 % 100}s {copper % 100}c"
        : copper >= 100 ? $"{copper / 100}s {copper % 100}c" : copper + "c";

    private static bool Eligible(NavigationStop stop, CharacterState state)
    {
        if (stop.QuestId <= 0) return true;
        if (ObjectivePlanner.IsSuggestedForAbandonment(state,stop.QuestId)) return false;
        if (state.Sections.GetValueOrDefault("quests") is not { Status: "available" or "partial", Data: { } data }
            || data["active"] is not JsonArray active) return false;
        var quest = active.FirstOrDefault(q => q?["id"]?.ToString() == stop.QuestId.ToString());
        if (stop.QuestPhase == "Pickup") return quest is null && !MapRelevance.PickupAlreadyCompleted(state, stop.QuestId);
        if (quest is null) return false;
        if (QuestActions.Failed(quest)) return false;
        var complete = QuestActions.Ready(quest);
        return stop.QuestPhase == (complete ? "TurnIn" : "Objective");
    }

    public static HashSet<string> Access(CharacterState state,long? observedNow=null)
    {
        var now=observedNow ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        return AccessAt(state,now,TravelNavigation.PlanningContextAt(state,now),RidingAccess.Current(state,now));
    }

    internal static HashSet<string> AccessAt(CharacterState state,long currentTime,TravelPlanningContext context,RidingAccess? riding)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        result.UnionWith(LocalNavigationPlanner.FixedPortalAccess(state));
        if (riding != null)
        {
            if (riding.SwimSpeed>0) result.Add(riding.SwimToken);
            if (riding.AirSpeed>0) result.Add(riding.FlightToken);
            if (riding.GroundSpeed>0) result.Add(riding.GroundToken);
        }
        var stone=context.Hearthstone;
        if(stone?.Owned==true && stone.ItemId is { } hearthItem && stone.CooldownStatus is "observed" or "retained")
        {
            result.Add("item:"+hearthItem);
            if(stone is {RemainingSeconds:0}) result.Add("ready:item:"+hearthItem);
        }
        foreach (var flight in context.Flights.Where(f => f.Undiscovered == false)) result.Add(flight.Id);
        if (state.Sections.GetValueOrDefault("spells") is { Status: "available" or "partial", Data: { } spells } && spells["known"] is JsonArray known)
            foreach (var spell in known) if (spell?["spellId"] is { } id) result.Add("spell:" + id);
        if (state.Sections.GetValueOrDefault("inventory") is { Status: "available" or "partial", Data: { } inventory } && inventory["items"] is JsonArray items)
            foreach (var item in items) if (item?["itemId"] is { } id) result.Add("item:" + id);
        if (state.Sections.GetValueOrDefault("travel") is { Status: "available" or "partial", Data: { } travel } observation
            && (travel["clientKey"] is null || travel["clientKey"]?.ToString()==SqliteKnowledgeStore.ClientKey(state))
            && currentTime - observation.ObservedAt is >= 0 and <= 120 && travel["readyAccess"] is JsonArray ready)
            foreach (var token in ready.Take(128).OfType<JsonValue>()) if (token.TryGetValue<string>(out var text) && text.Length<=100 && text.StartsWith("ready:", StringComparison.Ordinal)) result.Add(text);
        return result;
    }

    internal static (NavigationNetwork Graph, string Origin, double Gap)? ProjectStart(NavigationNetwork graph, int mapId, MapPoint position,
        string projectedId="local:position", double maximumGap=.06, bool allowAbilities=true)
    {
        NavigationEdge? bestEdge = null; MapPoint? bestPoint = null; var bestSegment = 0; var bestT = 0d; var best = double.MaxValue;
        foreach (var edge in graph.Edges.Where(e => e.Mode == "Walk" && e.HasGroundGeometry && graph.Nodes.Any(n => n.Id == e.From && n.MapId == mapId)))
        {
            for (var i = 0; i + 1 < edge.ShapePoints.Count; i++)
            {
                var a = edge.ShapePoints[i]; var b = edge.ShapePoints[i + 1];
                var dx = b.X - a.X; var dy = (b.Y - a.Y) * 2 / 3;
                var denominator = dx * dx + dy * dy;
                var t = denominator == 0 ? 0 : Math.Clamp(((position.X - a.X) * dx + (position.Y - a.Y) * 2 / 3 * dy) / denominator, 0, 1);
                var projected = new MapPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
                var distance = NavigationNetworks.Distance(position, projected);
                if (distance < best) { best = distance; bestEdge = edge; bestPoint = projected; bestSegment = i; bestT = t; }
            }
        }
        if (bestEdge is null || bestPoint is null || best > maximumGap)
        {
            var ability=allowAbilities ? graph.Edges.FirstOrDefault(e=>e.FromAnywhere) : null;
            if(ability is null) return null;
            var cast=new NavigationNode("local:position","Current location",mapId,position.X,position.Y,ability.SourceUrl);
            return (graph with{Nodes=[..graph.Nodes,cast]},cast.Id,0);
        }
        var existing = graph.Nodes.FirstOrDefault(node => node.MapId == mapId
            && NavigationNetworks.Distance(node.Position, bestPoint) < .00000001
            && graph.Edges.Any(edge => edge.HasGroundGeometry && (edge.From == node.Id || edge.To == node.Id)));
        if (existing is not null) return (graph, existing.Id, best);
        var start = new NavigationNode(projectedId, "Sourced road access", mapId, bestPoint.X, bestPoint.Y, bestEdge.SourceUrl);
        var lengths = bestEdge.ShapePoints.Zip(bestEdge.ShapePoints.Skip(1), NavigationNetworks.Distance).ToArray();
        var total = lengths.Sum(); var before = lengths.Take(bestSegment).Sum() + lengths[bestSegment] * bestT;
        var fraction = total == 0 ? 0 : before / total;
        var forward = bestEdge with { Id = projectedId + ":forward", From = start.Id, Seconds = Math.Max(.01, bestEdge.Seconds * (1 - fraction)),
            ShapePoints = [bestPoint, .. bestEdge.ShapePoints.Skip(bestSegment + 1)] };
        var additions = new List<NavigationEdge> { forward,
            bestEdge with { Id = projectedId + ":before", To = start.Id, Seconds = Math.Max(.01, bestEdge.Seconds * fraction),
                ShapePoints = [.. bestEdge.ShapePoints.Take(bestSegment + 1), bestPoint] } };
        return (graph with { Nodes = [.. graph.Nodes, start], Edges = [.. graph.Edges, .. additions] }, start.Id, best);
    }

    private static List<MapPoi> Paths(NavigationRoute route, List<NavigationStop> stops, NavigationStop destination, NavigationNetwork graph, CharacterState state,
        IReadOnlyDictionary<string,string> roadAccess)
    {
        var paths = new List<MapPoi>();
        var walking = route.Legs.Where(l => l.Edge.Mode is "Walk" or "Mount").ToList();
        foreach (var leg in walking)
        {
            var stop = stops[Math.Min(leg.AdviceStep - 1, stops.Count - 1)];
            var final = stop == destination && leg.To.Id == destination.NodeId && !roadAccess.ContainsKey(destination.NodeId);
            paths.Add(new("navigation:" + leg.Edge.Id + ":" + leg.AdviceStep, leg.From.MapId, leg.From.Name + " → " + leg.To.Name,
                "Route", leg.From.X, leg.From.Y, "Local navigation · sourced network", leg.Edge.SourceUrl,
                leg.Edge.Notes + " Approximate reference centerline; not a measured terrain path.", CharacterId: state.CharacterId,
                Geometry: "Path", ShapePoints: leg.Edge.ShapePoints, NextStep: true, RouteDestination: final,
                NavigationStopKey: CompletionKey(graph,stop)));
        }
        if(!paths.Any(p=>p.RouteDestination) && stops.FindIndex(stop => stop == destination) is var destinationIndex
            && destinationIndex >= 0 && route.CompletedStops > destinationIndex)
        {
            var node=graph.Nodes.Single(n=>n.Id==destination.NodeId);
            paths.Add(new("navigation:destination",node.MapId,node.Name,"Route",node.X,node.Y,"Local navigation · sourced network",node.SourceUrl,
                "Journey destination",CharacterId:state.CharacterId,NextStep:true,RouteDestination:true,
                NavigationStopKey:CompletionKey(graph,destination)));
        }
        // An out-and-back journey draws a road once, preserving gaps between dashes and the real X.
        return paths.GroupBy(path =>
        {
            if(path.Geometry!="Path") return path.Id;
            var forward = JsonSerializer.Serialize(path.ShapePoints,Protocol.Json);
            var backward = JsonSerializer.Serialize(path.ShapePoints!.AsEnumerable().Reverse(),Protocol.Json);
            return path.MapId + ":" + (string.CompareOrdinal(forward,backward) <= 0 ? forward : backward);
        }).Select(group => (group.FirstOrDefault(path=>path.RouteDestination) ?? group.First()) with
        { NavigationStopKeys=group.Select(path=>path.NavigationStopKey).OfType<string>().Distinct().ToList() }).ToList();
    }
}
