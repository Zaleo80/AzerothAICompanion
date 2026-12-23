using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class AdviceCoherenceTests
{
    private const long Now = 1001;
    private const string Source = "https://example.com/fixture-roads";

    private static CharacterState State()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        state.Sections["client"].Data!["build"] = "coherence-fixture";
        state.Sections["quests"] = new("available", 1000, new()
        {
            ["active"] = new JsonArray(new JsonObject { ["id"] = 101, ["title"] = "Ready Delivery", ["readyToTurnIn"] = true })
        });
        var start = new NavigationNode("start", "Starting road", 1455, .2, .3, Source);
        var turnIn = new NavigationNode("return", "Delivery contact", 1455, .7, .3, Source);
        var hub = new NavigationNode("hub", "Next hub", 1432, .2, .3, Source);
        var work = new NavigationNode("work", "Questing road", 1432, .7, .3, Source);
        NavigationEdge Road(string id, NavigationNode a, NavigationNode b) => new(id, a.Id, b.Id,
            "Walk", 100, 0, "Any", [], [a.Position, b.Position], Source, "Fixture road", true, GeometryKind: "Road");
        state = state with
        {
            Advice = new(NextSteps: "1. **Turn in [Ready Delivery]**.\n2. **Travel to Next hub** and gather materials alongside suitable questing."),
            Telemetry = new("available", 1000, new() { ["mapId"] = 1455, ["x"] = .2, ["y"] = .3 }),
            AdviceMapPins = [new("delivery", 1455, turnIn.Name, "Quest", turnIn.X, turnIn.Y, "Fixture", Source,
                QuestId: 101, QuestPhase: "TurnIn", NextStep: true)]
        };
        state = ObjectivePlanner.Refresh(ResearchFixture.Ground(state), Now);
        return state with
        {
            NavigationNetwork = new(SqliteKnowledgeStore.ClientKey(state)!, 1000, 2000, [start, turnIn, hub, work],
                [Road("delivery-road", start, turnIn), Road("hub-road", hub, work),
                    new("crossing", start.Id, hub.Id, "Transition", 20, 0, "Any", [], [], Source, "Fixture crossing", true)],
                [new(1, turnIn.Id, 101, "TurnIn"), new(2, hub.Id, Completion: "Arrival")], [new("Fixture roads", Source)],
                AdviceFingerprint: NavigationNetworks.Fingerprint(state.Advice.NextSteps), GoalFingerprint: NavigationNetworks.Goals(state))
        };
    }

    [Fact]
    public void SuggestedAbandonmentCannotBecomeARequiredOrOptionalQuestDestination()
    {
        var state=State() with {SuggestedAbandonQuestIds=[101]};
        Assert.Empty(NavigationPlanner.Build(state,null,null,Now).Paths);
        Assert.Single(state.Sections["quests"].Data!["active"]!.AsArray());
        state=state with {Advice=new(NextSteps:"1. Travel to Next hub."),NavigationNetwork=state.NavigationNetwork! with
        {
            Stops=[new(1,"hub")],MaximumDetourSeconds=210,
            Opportunities=[new("return","Quest",0,0,0,"Old quest opportunity",101,"TurnIn")],
            AdviceFingerprint=NavigationNetworks.Fingerprint("1. Travel to Next hub.")
        }};
        var route=NavigationPlanner.Build(state,null,null,Now);
        Assert.Equal(1,route.Route.CompletedStops);
        Assert.DoesNotContain(route.Route.Legs,leg=>leg.To.Id=="return");
        Assert.DoesNotContain("On the way",route.Text);
    }

    [Fact]
    public void LegacyFallbackNavigationCannotTurnAnItemCounterIntoAnAcquisitionDestination()
    {
        var state=State() with {Advice=new()};
        state.Sections["quests"].Data!["active"]!.AsArray().Add(new JsonObject
        {
            ["id"]=202,["title"]="Uninterpreted Item Objective",["level"]=14,["requiresGroup"]=false,
            ["objectives"]=new JsonArray(new JsonObject
                {["type"]="item",["numRequired"]=4,["numFulfilled"]=0,["text"]="4 Fixture Outputs"})
        });
        var item=new ObjectiveStep(202,"Uninterpreted Item Objective","Objective",1432,"item-pin","Collect 4 Fixture Outputs","",[]);
        state=state with {Plan=new([item,state.Plan.Steps[0]],Now),
            AdviceMapPins=[..state.AdviceMapPins,new("item-pin",1432,"Unsupported collection destination","Quest",.2,.3,
                "Fixture",Source,QuestId:202,NextStep:true)],
            NavigationNetwork=state.NavigationNetwork! with {Stops=[],AdviceFingerprint=""}};
        var route=NavigationPlanner.Build(state,null,null,Now);
        Assert.Equal(101,route.NextStop!.QuestId);
        Assert.Equal(1,route.NextStop.AdviceStep);
        Assert.Equal(1,route.Route.CompletedStops);
        Assert.DoesNotContain(route.Route.Legs,leg=>leg.To.Id=="hub");
        state=state with {Plan=new([item],Now)};
        Assert.Empty(NavigationPlanner.Build(state,null,null,Now).Paths);
    }

    [Fact]
    public void OpportunisticQuestCanBeAnOptionalDetourButNeverARequiredRouteStop()
    {
        var state=State() with {OpportunisticQuestIds=[101],Advice=new(NextSteps:"1. Travel to Next hub.")};
        var graph=state.NavigationNetwork! with {Stops=[new(1,"hub")],MaximumDetourSeconds=210,
            Opportunities=[new("return","Quest",0,0,0,"Optional delivery on this journey",101,"TurnIn")],
            AdviceFingerprint=NavigationNetworks.Fingerprint(state.Advice.NextSteps)};
        state=state with {NavigationNetwork=graph};
        var optional=NavigationPlanner.Build(state,null,null,Now);
        Assert.Contains("On the way",optional.Text);
        Assert.Contains(optional.Route.Legs,leg=>leg.To.Id=="hub");
        var required=graph with {Stops=[new(1,"return",101,"TurnIn"),new(2,"hub")]};
        Assert.Empty(NavigationPlanner.Build(state with {NavigationNetwork=required},null,null,Now).Paths);
        var mainOnly=NavigationPlanner.Build(state with {NavigationNetwork=graph with {MaximumDetourSeconds=0}},null,null,Now);
        Assert.Equal(1,mainOnly.Route.CompletedStops);
        Assert.DoesNotContain(mainOnly.Route.Legs,leg=>leg.To.Id=="return");
    }

    [Fact]
    public void CheaperOnwardHubCannotReplaceTheSelectedEarlierTurnIn()
    {
        var state = State();
        var result = NavigationPlanner.Build(state, null, null, Now);
        Assert.Equal(2, result.Route.CompletedStops);
        Assert.Equal(101, result.NextStop!.QuestId);
        var turnInIndex = result.Route.Legs.FindIndex(leg => leg.To.Id == "return");
        var hubIndex = result.Route.Legs.FindIndex(leg => leg.To.Id == "hub");
        Assert.True(turnInIndex >= 0 && hubIndex > turnInIndex);
        Assert.Contains("1. **Delivery contact**", result.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingFirstDestinationCannotBeHiddenByLaterStopsOrNonTravelCoverage(bool claimsNonTravel)
    {
        var state = State();
        state = state with { NavigationNetwork = state.NavigationNetwork! with
            { Stops = [new(2, "hub")], NonTravelAdviceSteps = claimsNonTravel ? [1] : [] } };
        var result = NavigationPlanner.Build(state, null, null, Now);
        Assert.Empty(result.Paths);
        Assert.Empty(result.Route.Legs);
        Assert.Contains("action 1", result.Route.Status);
        Assert.Empty(result.Text);
    }

    [Fact]
    public void WrongQuestIdentityCannotMasqueradeAsTheFirstTurnIn()
    {
        var state = State();
        state = state with { NavigationNetwork = state.NavigationNetwork! with { Stops = [new(1, "start"), new(2, "hub")] } };
        Assert.Empty(NavigationPlanner.Build(state, null, null, Now).Paths);
    }

    [Fact]
    public void MissingQuestObservationsCannotSilentlyRemoveTheFirstRequiredInteraction()
    {
        var state = State();
        state.Sections["quests"] = new("unavailable", 1001, null);
        var result = NavigationPlanner.Build(state, null, null, Now);
        Assert.Empty(result.Paths);
        Assert.Contains("action 1", result.Route.Status);
    }

    [Fact]
    public void MissingMiddleActionRetainsOnlyTheEarlierConnectedPrefix()
    {
        var state = State() with { Advice = new(NextSteps: "1. Turn in Ready Delivery.\n2. Visit a required service.\n3. Travel to Next hub.") };
        state = state with { NavigationNetwork = state.NavigationNetwork! with
        {
            Stops = [new(1, "return", 101, "TurnIn"), new(3, "hub")],
            AdviceFingerprint = NavigationNetworks.Fingerprint(state.Advice.NextSteps)
        } };
        var result = NavigationPlanner.Build(state, null, null, Now);
        Assert.Equal(1, result.Route.CompletedStops);
        Assert.DoesNotContain(result.Route.Legs, leg => leg.To.Id == "hub");
        Assert.Contains("action 2", result.Route.Status);
        Assert.DoesNotContain("coverage", result.Text);
    }

    [Fact]
    public void ExplicitActionWithoutTravelSurvivesPersistenceAndAllowsTheFollowingJourney()
    {
        var state = State() with { Advice = new(NextSteps: "1. Allocate the researched talent point.\n2. Travel to Next hub.") };
        state = state with { NavigationNetwork = state.NavigationNetwork! with
        {
            Stops = [new(2, "hub")], NonTravelAdviceSteps = [1],
            AdviceFingerprint = NavigationNetworks.Fingerprint(state.Advice.NextSteps)
        } };
        state = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state, Protocol.Json), Protocol.Json)!;
        var result = NavigationPlanner.Build(state, null, null, Now);
        Assert.Equal(1, result.Route.CompletedStops);
        Assert.Equal(2, result.NextStop!.AdviceStep);
        Assert.Contains("hub", result.Route.Legs.Select(leg => leg.To.Id));
    }

    [Fact]
    public void StaleBriefingRetainsItsCompleteRouteAsPreviousNavigationWithoutCompletingStops()
    {
        var state = State();
        state = state with { AssessedSections = state.Sections.ToDictionary(pair => pair.Key,
            pair => pair.Value with { Data = (JsonObject?)pair.Value.Data?.DeepClone() }) };
        var session = new NavigationSession();
        var original = session.Update(state, PlayerMapSnapshot.From(state), Now);
        Assert.True(original.Complete); Assert.NotEmpty(original.Paths);
        // A newly completed objective changes the displayed fallback before another assessment.
        state.Sections["quests"].Data!["active"]![0]!["objectiveCount"] = 2;
        Assert.True(BriefingPresentation.From(state.Advice, state).AwaitingAssessment);
        var pending = session.Update(state, PlayerMapSnapshot.From(state), Now + 1);
        Assert.Equal(original.Paths, pending.Paths); Assert.True(pending.Retained); Assert.False(pending.Complete);
        Assert.Equal(original.Text, pending.Text);
        Assert.Null(pending.NextStop); Assert.Null(pending.CompletionKey);
        Assert.Equal(2, state.NavigationNetwork!.Stops.Count);
        Assert.Equal(0, state.AssessedAt);
    }

    [Fact]
    public void RewordingInvalidatesOldNonTravelExemptionsAndLegacyStopsCannotSkipTheNewOpening()
    {
        var state = State();
        state = state with { Advice = new(NextSteps: "1. Visit an unresolved new destination.\n2. Travel to Next hub."),
            NavigationNetwork = state.NavigationNetwork! with { Stops = [new(2, "hub")], NonTravelAdviceSteps = [1] } };
        Assert.Empty(NavigationPlanner.Build(state, null, null, Now).Paths);
        state = state with { NavigationNetwork = state.NavigationNetwork! with { Stops = [], NonTravelAdviceSteps = [] } };
        Assert.Empty(NavigationPlanner.Build(state, null, null, Now).Paths);
    }

    [Fact]
    public void NonTravelCoverageStillRequiresObservedResearchAndMatchingCitations()
    {
        var state = State(); var graph = state.NavigationNetwork! with { NonTravelAdviceSteps = [1] };
        var answer = JsonSerializer.SerializeToNode(new { state.Advice.NextSteps, navigationNetwork = graph }, Protocol.Json);
        Assert.Null(NavigationNetworks.Read(answer, graph.Sources, false, state, Now));
        Assert.Null(NavigationNetworks.Read(answer, [], true, state, Now));
        var read = NavigationNetworks.Read(answer, graph.Sources, true, state, Now)!;
        Assert.Equal(new[] { 1 }, read.NonTravelAdviceSteps);
        Assert.False(NavigationNetworks.Valid(graph with { NonTravelAdviceSteps = [0] }));
        Assert.True(NavigationNetworks.Valid(graph with { NonTravelAdviceSteps = [5] }));
        Assert.False(NavigationNetworks.Valid(graph with { NonTravelAdviceSteps = [11] }));
        Assert.True(NavigationNetworks.Valid(graph with { RequestedStepCount = 1, NonTravelAdviceSteps = [11] }));
        Assert.False(NavigationNetworks.Valid(graph with { RequestedStepCount = 1, NonTravelAdviceSteps = [12] }));
        Assert.False(NavigationNetworks.Valid(graph with { NonTravelAdviceSteps = [1, 1] }));
    }
}
