using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class NavigationSessionTests
{
    [Fact]
    public void FirstPositionAfterResearchRetriesLocalPlotWithoutAnotherProviderRequest()
    {
        var state=At(State("Transition"),1455,.15,1001);
        var session=new NavigationSession();
        var absent=PlayerMapSnapshot.From(state) with { Position=null };
        Assert.Empty(session.Update(state,absent,1001).Paths);
        var available=session.Update(state,PlayerMapSnapshot.From(state),1002);
        Assert.True(available.Complete,available.Route.Status); Assert.NotEmpty(available.Paths);
        Assert.Same(available,session.Update(At(state,1455,.18,1003),PlayerMapSnapshot.From(At(state,1455,.18,1003)),1003));
        Assert.Empty(state.AutomaticAttempts); Assert.Empty(state.PendingEvents);
    }

    [Fact]
    public void PartialUnrelatedObjectiveProgressCannotWaitForAnUnscheduledAssessment()
    {
        var state=At(State("Transition"),1455,.15,1001);
        state.Sections["quests"]=new("available",1001,JsonNode.Parse("""{"active":[{"id":9876,"complete":false,"readyToTurnIn":false,"objectives":[{"numFulfilled":0,"numRequired":3,"finished":false,"text":"0/3 supplies"}]}]}""")!.AsObject());
        state=state with {AssessedSections=state.Sections.ToDictionary(pair=>pair.Key,
            pair=>pair.Value with {Data=(JsonObject?)pair.Value.Data?.DeepClone()})};
        var session=new NavigationSession(); var original=session.Update(state,PlayerMapSnapshot.From(state),1001);
        state.Sections["quests"].Data!["active"]![0]!["objectives"]![0]!["numFulfilled"]=1;
        state.Sections["quests"].Data!["active"]![0]!["objectives"]![0]!["text"]="1/3 supplies";
        Assert.False(NavigationPlanner.AwaitingAssessment(state));
        Assert.Same(original,session.Update(state,PlayerMapSnapshot.From(state),1002));
        Assert.NotEmpty(original.Paths); Assert.False(original.Retained); Assert.Null(AutomaticRefresh.Required(state,1002));
        state.Sections["quests"].Data!["active"]![0]!["readyToTurnIn"]=true;
        Assert.True(NavigationPlanner.AwaitingAssessment(state));
        Assert.True(session.Update(state,PlayerMapSnapshot.From(state),1003).Retained);
    }

    private const string Source="https://example.com/roads";
    private static NavigationEdge Road(NavigationNode a,NavigationNode b)=>new(a.Id+b.Id,a.Id,b.Id,"Walk",20,0,"Any",[],[a.Position,b.Position],Source,"Road",true,GeometryKind:"Road");
    private static CharacterState State(string mode)
    {
        var a=new NavigationNode("start","Start",1455,.15,.3,Source);var station=new NavigationNode("board","Board",1455,.2,.3,Source,"flight:1");
        var land=new NavigationNode("land","Land",1432,.2,.3,Source,"flight:2");var goal=new NavigationNode("goal","Goal",1432,.5,.3,Source);
        return ContextMerger.Apply(null,ContextTests.Update()) with{NavigationNetwork=new("Forever/1.60.1/71139",1000,2000,[a,station,land,goal],
            [Road(a,station),new("cross",station.Id,land.Id,mode,10,0,"Any",mode=="Flight"?["flight:1","flight:2"]:[],[],Source,"Transport"),Road(land,goal)],
            [new(1,goal.Id)],[new("Roads",Source)]),TravelKnowledge=new("Forever/1.60.1/71139",[new("flight:1","A",1455,false,1000,"TaxiWindow"),new("flight:2","B",1432,false,1000,"TaxiWindow")],[])};
    }
    private static CharacterState At(CharacterState state,int map,double x,long now,bool onTaxi=false,bool vehicle=false,bool moving=true)=>
        state with{Telemetry=new("available",now,new(){["mapId"]=map,["x"]=x,["y"]=.3,["onTaxi"]=onTaxi,["inVehicle"]=vehicle,["moving"]=moving})};

    [Fact]
    public void FinalLogoutPositionCanPlanOfflineWithoutCompletingStopsOrRequestingInference()
    {
        var state=At(State("Transition"),1455,.15,1001);
        state=state with{History=[new(state.SessionId,new(1,"session_ended","lifecycle",1001))]};
        var before=System.Text.Json.JsonSerializer.Serialize(state,Protocol.Json);
        var shown=new NavigationDisplay().Update(state,PlayerMapSnapshot.From(state),1800,locationIsCurrent:false).Progression;
        Assert.True(shown.Complete,shown.Route.Status);Assert.NotEmpty(shown.Paths);
        Assert.Contains(shown.Paths,path=>path.MapId==1455);Assert.Contains(shown.Paths,path=>path.MapId==1432);
        Assert.Equal(before,System.Text.Json.JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Null(AutomaticRefresh.Required(state,1800));Assert.Empty(state.AutomaticAttempts);
    }

    [Theory]
    [InlineData("Flight")][InlineData("Boat")][InlineData("Zeppelin")][InlineData("Tram")]
    public void TransportKeepsItsPlotAcrossIntermediateZonesAndUpdatesOnlyAtDestinationArrival(string mode)
    {
        var session=new NavigationSession();var state=At(State(mode),1455,.15,1001);
        var original=session.Update(state,PlayerMapSnapshot.From(state),1001);
        Assert.Equal(1,original.Route.CompletedStops);
        state=At(state,1455,.2,1002);Assert.Same(original,session.Update(state,PlayerMapSnapshot.From(state),1002));
        state=At(state,1426,.8,1003,onTaxi:mode=="Flight",vehicle:mode!="Flight");
        state=state with{History=[new("session",new(1,"equipment_changed","gear",1003))]};
        Assert.Same(original,session.Update(state,PlayerMapSnapshot.From(state),1003));
        state=At(state,1426,.9,1004);Assert.Same(original,session.Update(state,PlayerMapSnapshot.From(state),1004));
        state=At(state,1432,.2,1005,onTaxi:true);Assert.Same(original,session.Update(state,PlayerMapSnapshot.From(state),1005));
        state=At(state,1432,.2,1006,moving:false);
        var arrived=session.Update(state,PlayerMapSnapshot.From(state),1006);
        Assert.NotSame(original,arrived);Assert.All(arrived.Paths,p=>Assert.Equal(1432,p.MapId));
    }

    [Fact]
    public void OlderFallbackCannotUndoAWalkingZoneHandoffOrArriveAtAnOldStop()
    {
        var session=new NavigationSession();var state=At(State("Transition"),1455,.15,1001);
        session.Update(state,PlayerMapSnapshot.From(state),1001);
        var current=At(state,1432,.2,1002);
        var plot=session.Update(current,PlayerMapSnapshot.From(current),1002);
        Assert.All(plot.Paths,p=>Assert.Equal(1432,p.MapId));
        Assert.Same(plot,session.Update(current,PlayerMapSnapshot.From(state),1006,locationIsCurrent:false));
        Assert.Same(plot,session.Update(current,PlayerMapSnapshot.From(current),1007));
    }

    [Fact]
    public void NewlyAvailableFlightEvidenceReplotsOnceAndReducedFundsCannotLeaveAnUnaffordableFlightActive()
    {
        var state=At(State("Flight"),1455,.15,1001);var known=state.TravelKnowledge;
        var graph=state.NavigationNetwork!;
        graph=graph with{Edges=[..graph.Edges.Select(e=>e.Mode=="Flight"?e with{CostCopper=110}:e),
            new("free-alternative","board","land","Transition",500,0,"Any",[],[],Source,"Fixture free connection")]};
        state=state with{TravelKnowledge=null,NavigationNetwork=graph};state.Sections["character"].Data!["moneyCopper"]=200;
        state=state with{AssessedSections=state.Sections.ToDictionary(pair=>pair.Key,
            pair=>pair.Value with{Data=(JsonObject?)pair.Value.Data?.DeepClone()})};
        var session=new NavigationSession();var unknown=session.Update(state,PlayerMapSnapshot.From(state),1001);
        Assert.DoesNotContain(unknown.Route.Legs,l=>l.Edge.Mode=="Flight");
        state=state with{TravelKnowledge=known};var resolved=session.Update(state,PlayerMapSnapshot.From(state),1002);
        Assert.NotSame(unknown,resolved);Assert.Contains(resolved.Route.Legs,l=>l.Edge.Mode=="Flight");
        Assert.Same(resolved,session.Update(state,PlayerMapSnapshot.From(state),1003));
        state=At(state,1455,.2,1003,moving:false);
        Assert.Same(resolved,session.Update(state,PlayerMapSnapshot.From(state),1003));
        state.Sections["character"].Data!["moneyCopper"]=0;
        state.Sections["equipment"]=new("available",1004,new(){["durability"]=90});
        state=state with{PendingEvents=[new(state.SessionId,new(1,"bag_gear_changed","routine",1004),1004)]};
        Assert.True(BriefingPresentation.From(state.Advice,state).AwaitingAssessment);
        Assert.False(NavigationPlanner.AwaitingAssessment(state));
        var free=session.Update(state,PlayerMapSnapshot.From(state),1004);Assert.Equal(0,free.Route.CostCopper);
        Assert.DoesNotContain(free.Route.Legs,l=>l.Edge.Mode=="Flight");Assert.Same(free,session.Update(state,PlayerMapSnapshot.From(state),1005));
        Assert.Null(AutomaticRefresh.Required(state,1005)); Assert.Empty(state.AutomaticAttempts);
        state.Sections["character"].Data!["moneyCopper"]=200;
        var affordable=session.Update(state,PlayerMapSnapshot.From(state),1006);
        Assert.Contains(affordable.Route.Legs,leg=>leg.Edge.Mode=="Flight");Assert.Equal(110,affordable.Route.CostCopper);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void BoatWithoutAnAboardApiWaitsForDestinationWalkingButStandingAtItsDockDoesNotLockThePlan()
    {
        var session=new NavigationSession();var state=At(State("Boat"),1455,.15,1001);
        var original=session.Update(state,PlayerMapSnapshot.From(state),1001);
        state=At(state,1455,.2,1002,moving:false);Assert.Same(original,session.Update(state,PlayerMapSnapshot.From(state),1002));
        state=At(state,1426,.8,1003,moving:false);Assert.Same(original,session.Update(state,PlayerMapSnapshot.From(state),1003));
        state=At(state,1432,.2,1004,moving:false);Assert.Same(original,session.Update(state,PlayerMapSnapshot.From(state),1004));
        state=At(state,1432,.2,1005);Assert.NotSame(original,session.Update(state,PlayerMapSnapshot.From(state),1005));
    }

    [Fact]
    public void OrdinaryPositionSamplesDoNotReplotButMajorEventsAndWalkingZoneHandoffsDo()
    {
        var session=new NavigationSession();var state=At(State("Transition"),1455,.15,1001);
        var first=session.Update(state,PlayerMapSnapshot.From(state),1001);
        state=At(state,1455,.18,1002);Assert.Same(first,session.Update(state,PlayerMapSnapshot.From(state),1002));
        state=state with{History=[new("session",new(1,"quest_turned_in","quest",1002))]};
        var major=session.Update(state,PlayerMapSnapshot.From(state),1002);Assert.NotSame(first,major);
        state=At(state,1432,.2,1003);Assert.NotSame(major,session.Update(state,PlayerMapSnapshot.From(state),1003));
        state=state with{NavigationOptions=new(Enabled:false)};Assert.Empty(session.Update(state,PlayerMapSnapshot.From(state),1004).Paths);
    }

    [Fact]
    public void IncompleteReplacementKeepsTheCompleteJourneyUntilAllNewStopsAreCovered()
    {
        var session = new NavigationSession();
        var state = At(State("Transition"), 1455, .15, 1001);
        var original = session.Update(state, PlayerMapSnapshot.From(state), 1001);
        Assert.True(original.Complete);
        Assert.Equal(1000, original.UpdatedAt);
        var graph = state.NavigationNetwork!;
        var next = new NavigationNode("new-goal", "New destination", 1432, .7, .3, Source);
        state = state with { Advice = new(NextSteps: "1. Travel to New destination."),
            NavigationNetwork = graph with { Nodes = [.. graph.Nodes, next], Stops = [new(1, next.Id)], UpdatedAt = 1002 } };
        var incomplete = session.Update(state, PlayerMapSnapshot.From(state), 1002);
        Assert.True(incomplete.Retained); Assert.False(incomplete.Complete);
        Assert.Equal(original.UpdatedAt, incomplete.UpdatedAt);
        Assert.Equal(original.Paths, incomplete.Paths); Assert.Contains(original.Text, incomplete.Text);
        Assert.Null(incomplete.NextStop); Assert.Null(incomplete.CompletionKey); Assert.Null(incomplete.Hearthstone);
        Assert.True(incomplete.NeedsResearch);
        state = state with { NavigationNetwork = state.NavigationNetwork with {
            Edges = [.. graph.Edges, Road(graph.Nodes.Single(node => node.Id == "land"), next)], UpdatedAt = 1003 } };
        var replacement = session.Update(state, PlayerMapSnapshot.From(state), 1003);
        Assert.True(replacement.Complete); Assert.False(replacement.Retained);
        Assert.Equal(1003, replacement.UpdatedAt);
        Assert.Equal("new-goal", replacement.NextStop!.NodeId); Assert.NotEqual(original.Paths, replacement.Paths);
        Assert.Same(replacement, session.Update(state, PlayerMapSnapshot.From(state), 1004));
    }

    [Fact]
    public void ContextPendingAndResearchFailureKeepTheCompleteRouteWithoutAcknowledgingEvents()
    {
        var state = At(State("Transition"), 1455, .15, 1001);
        var session = new NavigationSession(); var original = session.Update(state, PlayerMapSnapshot.From(state), 1001);
        state = state with { CollectorRevision = 1,
            PriorityNotice = new(4, "event", state.CharacterId, state.SessionId, 20, "quest_accepted", 1002, 1002, 2) };
        var waiting = session.Update(state, PlayerMapSnapshot.From(state), 1002);
        Assert.True(waiting.Retained); Assert.Equal(original.Paths, waiting.Paths);
        Assert.False(ObservationEngine.AutomaticReady(state, 1100));
        state = state with { PriorityNotice = null, UncertainBatchId = "failed", UncertainWorkKind = AdviceWorkKind.Navigation,
            NavigationNetwork = state.NavigationNetwork! with { ExpiresAt = 1003 } };
        var failed = session.Update(state, PlayerMapSnapshot.From(state), 1004);
        Assert.True(failed.Retained); Assert.Equal(original.Paths, failed.Paths);
        Assert.NotNull(state.UncertainBatchId); Assert.Equal(1003, state.NavigationNetwork!.ExpiresAt);
    }

    [Fact]
    public void CompleteJourneysAreRetainedPerCharacterButNeverReusedForADifferentBuild()
    {
        var state = At(State("Transition"), 1455, .15, 1001);
        var session = new NavigationSession(); var original = session.Update(state, PlayerMapSnapshot.From(state), 1001);
        var other = state with { CharacterId = "other", NavigationNetwork = null };
        Assert.Empty(session.Update(other, PlayerMapSnapshot.From(other), 1002).Paths);
        var pending = state with { PendingEvents = [new(state.SessionId, new(1, "level_changed", "level", 1002))] };
        Assert.Equal(original.Paths, session.Update(pending, PlayerMapSnapshot.From(pending), 1002).Paths);
        var client = pending.Sections["client"];
        pending = pending with { Sections = new(pending.Sections) { ["client"] = client with { Data = (JsonObject)client.Data!.DeepClone() } } };
        pending.Sections["client"].Data!["build"] = "different-build";
        Assert.Empty(session.Update(pending, PlayerMapSnapshot.From(pending), 1003).Paths);
    }

    [Fact]
    public void SavedNavigationTextRemainsReadableWhenAnAssessmentIsPendingAfterRestart()
    {
        var state = At(State("Transition"), 1455, .15, 1001) with {
            Advice = new(NextSteps: "1. Visit Goal.", Navigation: "Follow the previously researched road to Goal."),
            PendingEvents = [new("session", new(1, "quest_accepted", "quest", 1002))] };
        var presentation = new NavigationSession().Update(state, PlayerMapSnapshot.From(state), 1003);
        Assert.Contains(state.Advice.Navigation, presentation.Text); Assert.True(presentation.Retained);
        Assert.Null(presentation.CompletionKey); Assert.Empty(presentation.Paths);
    }

    [Fact]
    public void FirstSourcedPrefixAlsoRemainsVisibleUntilACompleteReplacementExists()
    {
        var state = At(State("Transition"), 1455, .15, 1001) with {
            Advice = new(NextSteps: "1. Travel to Goal.\n2. Visit an unresolved destination.") };
        var session = new NavigationSession();
        var prefix = session.Update(state, PlayerMapSnapshot.From(state), 1001);
        Assert.False(prefix.Complete); Assert.True(prefix.NeedsResearch); Assert.NotEmpty(prefix.Paths);
        Assert.Same(prefix, session.Update(state, PlayerMapSnapshot.From(state), 1002));
        state = state with { PendingEvents = [new(state.SessionId, new(1, "quest_accepted", "quest", 1002))] };
        var pending = session.Update(state, PlayerMapSnapshot.From(state), 1002);
        Assert.True(pending.Retained); Assert.Equal(prefix.Paths, pending.Paths);
        Assert.Contains(prefix.Text, pending.Text); Assert.Null(pending.CompletionKey);
    }

    [Fact]
    public void RestartRestoresSourcedMapGeometryFromTheAssessedBaselineWithoutChangingPendingContext()
    {
        var state = At(State("Transition"), 1455, .15, 1001) with {
            Advice = new(NextSteps: "1. Travel to Goal.", Navigation: "Previous researched directions."), AssessedAt = 1001 };
        state = state with { AssessedSections = state.Sections.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Data = (JsonObject?)pair.Value.Data?.DeepClone() }) };
        state.Sections["character"].Data!["level"] = 15;
        state = state with { PendingEvents = [new(state.SessionId, new(1, "level_changed", "level", 1002), 1002)],
            PriorityNotice = new(4, "event", state.CharacterId, state.SessionId, 2, "quest_accepted", 1003, 1003, 2),
            CollectorRevision = 1, UncertainBatchId = "pending-request" };
        var before = System.Text.Json.JsonSerializer.Serialize(state, Protocol.Json);
        // A fresh visual location on another map cannot replace the timestamped saved start.
        var visual = new PlayerMapSnapshot(1432, "Transient visual", new(.9, .8), null, 1004, [], "Fixture");
        var restored = new NavigationSession().Update(state, visual, 1004);
        Assert.True(restored.Retained); Assert.NotEmpty(restored.Paths);
        Assert.Equal(state.Advice.Navigation, restored.Text); Assert.True(restored.Retained);
        Assert.Equal(1455, restored.Join!.MapId); Assert.NotEqual(visual.Position, restored.Join.Position);
        Assert.Null(restored.NextStop); Assert.Null(restored.CompletionKey); Assert.Null(restored.Hearthstone);
        Assert.True(BriefingPresentation.From(state.Advice, state).AwaitingAssessment);
        Assert.False(ObservationEngine.AutomaticReady(state, 1100));
        Assert.Equal(before, System.Text.Json.JsonSerializer.Serialize(state, Protocol.Json));
    }

    [Theory]
    [InlineData("expired")]
    [InlineData("different-client")]
    [InlineData("missing-baseline")]
    [InlineData("missing-position")]
    [InlineData("disabled")]
    public void RestartCannotInventOrRenewHistoricalMapCoverage(string condition)
    {
        var state = At(State("Transition"), 1455, .15, 1001) with { AssessedAt = 1001,
            Advice = new(NextSteps: "1. Travel to Goal.", Navigation: "Previous researched directions.") };
        state = state with { AssessedSections = new(state.Sections),
            PendingEvents = [new(state.SessionId, new(1, "level_changed", "level", 1002))] };
        if (condition == "expired") state = state with { NavigationNetwork = state.NavigationNetwork! with { ExpiresAt = 1003 } };
        if (condition == "different-client")
        {
            var old = state.AssessedSections["client"];
            state = state with { AssessedSections = new(state.AssessedSections) {
                ["client"] = old with { Data = (JsonObject)old.Data!.DeepClone() } } };
            state.AssessedSections["client"].Data!["build"] = "different-build";
        }
        if (condition == "missing-baseline") state = state with { AssessedSections = [] };
        if (condition == "missing-position") state = state with { Telemetry = null };
        if (condition == "disabled") state = state with { NavigationOptions = new(Enabled: false) };
        var restored = new NavigationSession().Update(state, PlayerMapSnapshot.From(state), 1004);
        Assert.Empty(restored.Paths); Assert.Null(restored.CompletionKey);
        Assert.Single(state.PendingEvents);
        if (condition == "expired") Assert.Equal(1003, state.NavigationNetwork!.ExpiresAt);
    }
}
