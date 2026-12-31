using System.Text.Json;
using System.Text.Json.Nodes;
using System.Reflection;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class QuestMapLocationTests
{
    private static MapPoi Pin(int quest = 900001, string phase = "TurnIn") => new("research:" + quest, 1453,
        "Researched interaction", "Quest", .652, .212, "AI research · Fixture", "https://example.com/quest",
        Notes: "Useful researched interaction details", QuestId: quest, QuestPhase: phase, NextStep: true);

    private static CharacterState State(params MapPoi[] gamePins)
    {
        var state = ContextMerger.Apply(null, ContextTests.Update()) with
        {
            AssessedAt = 1000, Advice = new(NextSteps: "1. Visit Researched interaction."), AdviceMapPins = [Pin()],
            MapObservation = new("available", 1001, new() { ["mapId"] = 1453,
                ["points"] = JsonSerializer.SerializeToNode(gamePins, Protocol.Json) }),
            Telemetry = new("available", 1001, new() { ["mapId"] = 1453, ["x"] = .702, ["y"] = .408 })
        };
        state.Sections["zone"] = new("available", 1001, new() { ["mapId"] = 1453 });
        state.Sections["quests"] = new("available", 1001, JsonNode.Parse("""
            {"active":[{"id":900001,"title":"Fixture hand-in","complete":true},
                       {"id":900002,"title":"Second hand-in","complete":true}]}
            """)!.AsObject());
        return ResearchFixture.Ground(state);
    }

    private static MapPoi Game(int quest = 900001, string phase = "TurnIn") => Pin(quest, phase) with
        { Id = "quest:" + quest, Name = "Game quest title", X = .703261733, Y = .408489704,
            Source = "Game quest map API", SourceUrl = null, NextStep = false };

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void AdviceShowsAnObservedAreaWithoutRoutingOrGuessingAnEarlierDestination(bool retail, int mapId)
    {
        var state = RetailTests.State(retail);
        var marker = Game(900002, "Objective") with { MapId = mapId, X = .453, Y = .721 };
        state.Sections["quests"] = new("available", 1001, JsonNode.Parse("""
            {"active":[{"id":900001,"title":"First task","complete":false},
                       {"id":900002,"title":"Second task","complete":false}]}
            """)!.AsObject());
        var actions = new ProgressionItinerary([
            new("first", 1, "Find the first objective.", [new(900001,"Objective")], false, [], [], "", []),
            new("second", 2, "Complete the second objective.", [new(900002,"Objective")], false, [], [], "", [], false)
        ]);
        state = state with
        {
            AssessedAt = 1000, Advice = new(NextSteps: actions.Text, Itinerary: actions),
            MapObservation = new("available", 1001, new() { ["mapId"] = mapId,
                ["points"] = JsonSerializer.SerializeToNode(new[] { marker }, Protocol.Json) })
        };
        var locations = MainAdvice.StepLocations(state, 1002);
        Assert.False(locations.ContainsKey(1));
        var shown = Assert.Single(locations[2]);
        Assert.True(shown.Approximate);
        Assert.Equal(mapId, shown.Point.MapId);
        Assert.Equal("**Quest area**  Game quest title · Fixture map (approx. 45.3, 72.1)",
            Assert.Single(AdvicePanels.FormatStepLocations(locations[2], _ => "Fixture map")));
        Assert.Empty(LocalNavigationPlanner.Destinations(state, 1002));
        var done = NextStepChecklist.Set(state, NextStepChecklist.Current(state, 1002).Single(check => check.Number == 2).Key, true, 1003);
        Assert.Empty(MainAdvice.StepLocations(done, 1004));
        var target = MapStopHelp.Capture(state, 2, shown.Point, shown.Availability, shown.Approximate)!;
        Assert.Contains("Quest area", target.Question(state));
        Assert.Equal(900002, Assert.Single(target.Resolve(state, 1002)!.QuestRequirements).QuestId);
        Assert.Null(target.Resolve(done, 1004));
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void AdviceShowsApproximateConditionalTurnInCoordinates(bool retail, int mapId)
    {
        var state = RetailTests.State(retail);
        state.Sections["quests"] = new("available", 1001, JsonNode.Parse("""
            {"active":[
                {"id":900001,"title":"First task","readyToTurnIn":false},
                {"id":900002,"title":"Second task","readyToTurnIn":false}
            ]}
            """)!.AsObject());
        var area = Pin(900001) with { MapId = mapId, Name = "Approximate contact", Geometry = "Area", Radius = .01 };
        var point = Pin(900002) with { MapId = mapId, Name = "Exact contact" };
        var itinerary = new ProgressionItinerary([
            new("report", 1, "Report when each quest is ready.",
                [new(900001, "TurnIn"), new(900002, "TurnIn")], false, [area.Id, point.Id], [], "", [])
        ]);
        state = ResearchFixture.Ground(state with
        {
            AssessedAt = 1000, Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary), AdviceMapPins = [area, point]
        });

        var locations = MainAdvice.StepLocations(state, 1002)[1];
        Assert.Equal(new[]
        {
            "**Turn-in when ready**  Approximate contact · Fixture map (approx. 65.2, 21.2)",
            "**Turn-in when ready**  Exact contact · Fixture map (65.2, 21.2)"
        }, AdvicePanels.FormatStepLocations(locations, _ => "Fixture map"));
        foreach (var (pin, approximate, availability) in locations)
        {
            var stop = MapStopHelp.Capture(state, 1, pin, availability, approximate)!;
            var question = stop.Question(state);
            Assert.Contains(pin.Name, question);
            Assert.Contains("Turn-in when ready", question);
            Assert.DoesNotContain(locations.Single(entry => entry.Point.Id != pin.Id).Point.Name, question);
            Assert.Equal(1, stop.Resolve(state, 1002)!.Number);
            Assert.Null((stop with { Phase = "Pickup" }).Resolve(state, 1002));
        }
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void AdviceLabelsASourcedFutureTurnInWithItsCondition(bool retail, int mapId)
    {
        var state = RetailTests.State(retail);
        var handIn = Pin() with { MapId = mapId };
        state.Sections["quests"] = new("available", 1001, JsonNode.Parse("""
            {"active":[{"id":900001,"title":"Fixture hand-in","readyToTurnIn":false}]}
            """)!.AsObject());
        var itinerary = new ProgressionItinerary([
            new("report", 1, "Complete the objective and report when it is ready.",
                [new(900001, "Objective"), new(900001, "TurnIn")], false, [handIn.Id], [], "", [])
        ]);
        state = ResearchFixture.Ground(state with
        {
            AssessedAt = 1000, Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary), AdviceMapPins = [handIn]
        });

        var locations = MainAdvice.StepLocations(state, 1002)[1];
        var location = Assert.Single(locations);
        Assert.Equal(AdviceLocationAvailability.TurnInWhenReady, location.Availability);
        Assert.False(MapRelevance.Includes(handIn, state));
        Assert.Equal("**Turn-in when ready**  Researched interaction · Fixture map (65.2, 21.2)",
            Assert.Single(AdvicePanels.FormatStepLocations(locations, _ => "Fixture map")));
        Assert.Empty(MainAdvice.StepLocations(state with { Research = [] }, 1002));

        var update = ContextTests.Update() with { Question = ConversationHistory.UpdateAdviceQuestion };
        var firstDraft = new JsonObject();
        AdviceCoverage.Project(firstDraft, state, update, 1002);
        var reusable = Assert.Single(firstDraft["sessionBrief"]!["reusableDestinations"]!.AsArray())!;
        Assert.Equal(handIn.Id, reusable["key"]!.ToString());
        Assert.Equal(mapId, reusable["mapId"]!.GetValue<int>());
        Assert.Equal("TurnIn", reusable["questPhase"]!.ToString());
        Assert.Null(reusable["x"]);
        Assert.Null(reusable["y"]);
        var missingOrMismatched = new JsonObject();
        AdviceCoverage.Project(missingOrMismatched, state with { Research = [] }, update, 1002);
        Assert.Empty(missingOrMismatched["sessionBrief"]!["reusableDestinations"]!.AsArray());
        var wrongEdition = RetailTests.State(!retail);
        wrongEdition = wrongEdition with { Research = state.Research, Advice = state.Advice, AdviceMapPins = state.AdviceMapPins };
        AdviceCoverage.Project(missingOrMismatched, wrongEdition, update, 1002);
        Assert.Empty(missingOrMismatched["sessionBrief"]!["reusableDestinations"]!.AsArray());
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void AdviceCanReuseAnUnselectedHandInWithoutMakingItReady(bool retail, int mapId)
    {
        const int questId = 900001;
        var state = RetailTests.State(retail);
        state.Sections["quests"] = new("available", 1001, JsonNode.Parse("""
            {"active":[{"id":900001,"title":"Fixture quest","readyToTurnIn":false}]}
            """)!.AsObject());
        var objective = Pin(questId, "Objective") with { MapId = mapId, Id = "research:objective" };
        var handIn = Pin() with { MapId = mapId, Id = "research:hand-id", NextStep = false };
        var inactive = Pin(900002) with { MapId = mapId, NextStep = false };
        var itinerary = new ProgressionItinerary([
            new("collect", 1, "Collect the remaining supplies.", [new(questId, "Objective")],
                false, [objective.Id], [], "", [])
        ]);
        state = ResearchFixture.Ground(state with
        {
            AssessedAt = 1000, Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary),
            AdviceMapPins = [objective, handIn, inactive]
        }) with { AdviceMapPins = [objective] };

        JsonArray Project(CharacterState captured)
        {
            var payload = new JsonObject();
            AdviceCoverage.Project(payload, captured, ContextTests.Update(), 1002);
            return payload["sessionBrief"]!["reusableDestinations"]!.AsArray();
        }

        Assert.Collection(Project(state),
            selected => Assert.Equal(objective.Id, selected!["key"]!.ToString()),
            followUp =>
            {
                Assert.Equal(handIn.Id, followUp!["key"]!.ToString());
                Assert.Equal("TurnIn", followUp["questPhase"]!.ToString());
                Assert.Null(followUp["x"]);
                Assert.Null(followUp["y"]);
            });
        Assert.Equal(objective.Id, Assert.Single(MainAdvice.StepLocations(state, 1002)[1]).Point.Id);
        Assert.False(MapRelevance.Includes(handIn, state));

        var withoutHandIn = state with { Research = state.Research.Where(entry => entry.Location.Id != handIn.Id).ToList() };
        Assert.Equal(objective.Id, Assert.Single(Project(withoutHandIn))!["key"]!.ToString());
        var staleHandIn = state with { Research = state.Research.Select(entry => entry.Location.Id == handIn.Id
            ? entry with { ExpiresAt = 1002 } : entry).ToList() };
        Assert.Equal(objective.Id, Assert.Single(Project(staleHandIn))!["key"]!.ToString());
        var singleStep = state with { Preferences = state.Preferences with { MaximumNextSteps = 1 } };
        Assert.Equal(objective.Id, Assert.Single(Project(singleStep))!["key"]!.ToString());
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void AdviceShowsSourcedLaterQuestPhasesAfterAPlannedPickup(bool retail, int mapId)
    {
        const int questId = 900001;
        var state = RetailTests.State(retail);
        state.Sections["quests"] = new("available", 1001, new() { ["active"] = new JsonArray() });
        var pickup = Pin(questId, "Pickup") with { MapId = mapId, Id = "research:pickup" };
        var objective = Pin(questId, "Objective") with { MapId = mapId, Id = "research:objective", Name = "Objective site" };
        var handIn = Pin(questId) with { MapId = mapId, Id = "research:return", Name = "Quest contact" };
        var actions = new ProgressionItinerary([
            new("pickup", 1, "Accept the follow-up if it is offered.", [new(questId, "Pickup")],
                false, [pickup.Id], [], "If offered", []),
            new("objective", 2, "Visit the objective site.", [new(questId, "Objective")],
                false, [objective.Id], ["pickup"], "After accepting", []),
            new("return", 3, "Report to the quest contact.", [new(questId, "TurnIn")],
                false, [handIn.Id], ["objective"], "When ready", [])
        ]);
        state = ResearchFixture.Ground(state with
        {
            AssessedAt = 1000, Advice = new(NextSteps: actions.Text, Itinerary: actions),
            AdviceMapPins = [pickup, objective, handIn]
        });

        var locations = MainAdvice.StepLocations(state, 1002);
        Assert.Equal("**Quest pickup if offered**  Researched interaction · Fixture map (65.2, 21.2)",
            Assert.Single(AdvicePanels.FormatStepLocations(locations[1], _ => "Fixture map")));
        Assert.Equal("**After accepting the quest**  Objective site · Fixture map (65.2, 21.2)",
            Assert.Single(AdvicePanels.FormatStepLocations(locations[2], _ => "Fixture map")));
        Assert.Equal("**Turn-in after accepting and completing the quest**  Quest contact · Fixture map (65.2, 21.2)",
            Assert.Single(AdvicePanels.FormatStepLocations(locations[3], _ => "Fixture map")));
        Assert.False(MapRelevance.Includes(objective, state));
        Assert.False(MapRelevance.Includes(handIn, state));

        var withoutPickupProof = state with { Research = state.Research.Where(entry => entry.Location.Id != pickup.Id).ToList() };
        Assert.Empty(MainAdvice.StepLocations(withoutPickupProof, 1002));
        var unrelated = actions with { Actions = [actions.Actions[0], actions.Actions[1] with { DependsOn = [] }, actions.Actions[2]] };
        Assert.Equal(1, Assert.Single(MainAdvice.StepLocations(state with { Advice = state.Advice with { Itinerary = unrelated } }, 1002)).Key);

        state.Sections["completedQuests"] = new("available", 1001, new() { ["historicalCompletedIds"] = new JsonArray(questId) });
        Assert.Empty(MainAdvice.StepLocations(state, 1002));
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void AdvicePickupDistinguishesAPlannedPrerequisiteFromAnObservedOffer(bool retail, int mapId)
    {
        const int questId = 900001;
        var state = RetailTests.State(retail);
        state.Sections["quests"] = new("available", 1001, new() { ["active"] = new JsonArray() });
        var pickup = Pin(questId, "Pickup") with { MapId = mapId };
        var itinerary = new ProgressionItinerary([
            new("preparation", 1, "Finish preparing.", [], true, [], [], "", [], false),
            new("pickup", 2, "Accept the follow-up if it is offered.", [new(questId, "Pickup")],
                false, [pickup.Id], ["preparation"], "If offered", [])
        ]);
        state = ResearchFixture.Ground(state with
        {
            AssessedAt = 1000, Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary), AdviceMapPins = [pickup]
        });

        Assert.Equal("**Quest pickup after preceding steps, if offered**  Researched interaction · Fixture map (65.2, 21.2)",
            Assert.Single(AdvicePanels.FormatStepLocations(MainAdvice.StepLocations(state, 1002)[2], _ => "Fixture map")));

        var preparation = NextStepChecklist.Current(state, 1002).Single(check => check.Number == 1);
        state = NextStepChecklist.Set(state, preparation.Key, true, 1003);
        Assert.Equal(AdviceLocationAvailability.PickupIfOffered, Assert.Single(MainAdvice.StepLocations(state, 1004)[2]).Availability);

        var offer = Game(questId, "Pickup") with { MapId = mapId };
        state = state with
        {
            MapObservation = new("available", 1005, new() { ["mapId"] = mapId,
                ["points"] = JsonSerializer.SerializeToNode(new[] { offer }, Protocol.Json) })
        };
        var current = MainAdvice.StepLocations(state, 1006)[2];
        Assert.Equal(AdviceLocationAvailability.Current, Assert.Single(current).Availability);
        Assert.Equal("**Location**  Researched interaction · Fixture map (70.3, 40.8)",
            Assert.Single(AdvicePanels.FormatStepLocations(current, _ => "Fixture map")));

        state.Sections["quests"] = new("available", 1007, JsonNode.Parse("""
            {"active":[{"id":900001,"title":"Accepted follow-up","readyToTurnIn":false}]}
            """)!.AsObject());
        Assert.Empty(MainAdvice.StepLocations(state, 1008));
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void AdviceShowsEachContactAtASharedPointAndKeepsReadinessSeparate(bool retail, int mapId)
    {
        var state = RetailTests.State(retail);
        state.Sections["quests"] = new("available", 1001, JsonNode.Parse("""
            {"active":[
                {"id":900001,"title":"First task","readyToTurnIn":false},
                {"id":900002,"title":"Second task","readyToTurnIn":false},
                {"id":900003,"title":"Third task","readyToTurnIn":true}
            ]}
            """)!.AsObject());
        var first = Pin(900001) with { MapId = mapId, Name = "First contact" };
        var second = Pin(900002) with { MapId = mapId, Name = "Second contact" };
        var ready = Pin(900003) with { MapId = mapId, Name = "Ready contact" };
        var itinerary = new ProgressionItinerary([
            new("report", 1, "Report to each contact when their work is ready.",
                [new(900001, "TurnIn"), new(900002, "TurnIn"), new(900003, "TurnIn")],
                false, [first.Id, second.Id, ready.Id], [], "", [])
        ]);
        state = ResearchFixture.Ground(state with
        {
            AssessedAt = 1000, Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary),
            AdviceMapPins = [first, second, ready]
        });

        var locations = MainAdvice.StepLocations(state, 1002)[1];
        Assert.Equal(3, locations.Count);
        Assert.Equal(new[]
        {
            "**Turn-in when ready**  First contact / Second contact · Fixture map (65.2, 21.2)",
            "**Location**  Ready contact · Fixture map (65.2, 21.2)"
        }, AdvicePanels.FormatStepLocations(locations, _ => "Fixture map"));
    }

    [Fact]
    public void EmptyAssessmentSharesObservedStepsWithTheChecklistAndLocalSolver()
    {
        var marker = Game(900002);
        var state = ObjectivePlanner.Refresh(State(marker) with
        {
            Advice = new(Itinerary: new([])), AdviceMapPins = [], Research = [],
            PreferredObjectiveOrder = [900001, 900002], Preferences = new() { MaximumNextSteps = 1 }
        }, 1002);
        Assert.Equal(900002, Assert.Single(state.Plan.Steps).QuestId);
        var before = JsonSerializer.Serialize(state, Protocol.Json);
        var step = Assert.Single(NextStepChecklist.Current(state, 1003));
        Assert.Equal(new StepQuestRequirement(900002, "TurnIn"), Assert.Single(step.Requirements));
        Assert.Equal(step.Number, MainAdvice.StepNumbers(state)[marker.Id]);
        var stop = Assert.Single(LocalNavigationPlanner.Destinations(state, 1003));
        Assert.Equal(step.Number, stop.AdviceStep);
        Assert.Equal(new MapPoint(marker.X, marker.Y), stop.Position);
        Assert.Equal(NavigationNetworks.ObservedQuestMapSource, stop.SourceUrl);
        Assert.Equal(1001, stop.ObservedAt);
        var pending = state with { UncertainBatchId = "pending", UncertainWorkKind = AdviceWorkKind.Advice };
        Assert.True(NavigationPlanner.AwaitingAssessment(pending));
        Assert.False(LocalNavigationPlanner.WaitingForItinerary(pending));
        Assert.True(LocalNavigationPlanner.WaitingForItinerary(pending with { MapObservation = null }));
        Assert.True(LocalNavigationPlanner.WaitingForItinerary(pending with { Advice = new(NextSteps:"1. Previous plan.") }));
        Assert.False(LocalNavigationPlanner.NeedsFactResearch(state, 1003));
        Assert.Empty(ProgressionItineraries.For(state).Actions);
        Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
        var context = JsonSerializer.SerializeToNode(QuestAreas.Context(state, 1003), Protocol.Json)!;
        var identity = Assert.Single(context["observedStops"]!.AsArray())!;
        Assert.Equal(900002, identity["questId"]!.GetValue<int>());
        Assert.Equal("TurnIn", identity["phase"]!.GetValue<string>());
        Assert.Null(identity["x"]); Assert.Null(identity["y"]);
        Assert.Equal(900001, Assert.Single(context["handInsWithoutMarker"]!.AsArray())!.GetValue<int>());
        var done = NextStepChecklist.Set(state, step.Key, true, 1004);
        Assert.Empty(LocalNavigationPlanner.Destinations(done, 1004));
        Assert.Equal("Manual", Assert.Single(NextStepChecklist.Current(done, 1004)).CompletionSource);
        Assert.Empty(LocalNavigationPlanner.Destinations(state with { MapObservation = null }, 1004));
        Assert.Empty(LocalNavigationPlanner.Destinations(state with { MapObservation = State(marker, marker with { X = .1 }).MapObservation }, 1004));
        Assert.Empty(LocalNavigationPlanner.Destinations(state with { MapObservation = State(Game(900002, "Objective")).MapObservation }, 1004));
        Assert.Empty(LocalNavigationPlanner.Destinations(state with { OpportunisticQuestIds = [900002], PreferredObjectiveOrder = [] }, 1004));
        Assert.Empty(LocalNavigationPlanner.Destinations(state with { Preferences = state.Preferences with { IsBankAlt = true } }, 1004));
    }

    [Fact]
    public void LocalClearCannotEraseAnUnfinishedObservedQuestTrip()
    {
        var trip = new ProgressionItinerary([new("deliver", 1, "Deliver the parcel.", [new(900001, "TurnIn")],
            false, [], [], "", [])]);
        var state = ObjectivePlanner.Refresh(State(Game()) with
        {
            Advice = new(NextSteps: trip.Text, Itinerary: trip), AdviceMapPins = [], Research = []
        }, 1002);
        var answer = JsonNode.Parse("""
            {"researchCheck":"Local","itinerary":[],"nextSteps":"[clear]","independentReview":{"blockedByMissingDestination":false}}
            """)!.AsObject();
        Assert.True(ResearchCheck.RetainDestinations(state, answer, 1003));
        Assert.False(ResearchCheck.RetainDestinations(state with { MapObservation = null }, answer, 1003));
        Assert.False(ResearchCheck.RetainDestinations(state with { Advice = new() }, answer, 1003));
        var done = NextStepChecklist.Set(state, Assert.Single(NextStepChecklist.Current(state, 1003)).Key, true, 1004);
        Assert.False(ResearchCheck.RetainDestinations(done, answer, 1004));
        answer["itinerary"]!.AsArray().Add(new JsonObject());
        Assert.False(ResearchCheck.RetainDestinations(state, answer, 1004));
    }

    [Fact]
    public void CachedStopCanUseItsPinIdButKeepsOriginalForecastAndExpiry()
    {
        var pin=Pin() with { ItineraryKey="stop" };
        var state=ResearchFixture.Ground(State() with { AdviceMapPins=[pin],Research=[] });
        List<Citation> links=[new("Fixture",pin.SourceUrl!)];
        var opportunity=new StrategicOpportunity("deliver","Quests","Deliver.",[],[],[],[],[],
            "Original",30,0,.8,1,["stop"],[new(900001,"TurnIn")],[],
            new("Research","fixture","",1001,0,new('0',64),links)) { AdviceStep=1 };
        var first=StrategicValidation.BindSources(state,new([opportunity],[],[],[],[],[]),links,true,"request",1001);
        state=state with { Strategy=state.Strategy with { Opportunities=first.Opportunities } };
        var saved=first.Opportunities.Single();
        var next=saved with { DestinationKeys=[pin.Id],ExpectedOutcome="Discarded forecast" };
        StrategicOpportunity Resolve(StrategicOpportunity candidate,long now=1002) =>
            StrategicValidation.BindSources(state,first with { Opportunities=[candidate] },links,false,"later",now).Opportunities.Single();
        var reused=Resolve(next);
        Assert.Equal(saved.Source,reused.Source);
        Assert.Equal(saved.ExpectedOutcome,reused.ExpectedOutcome);
        var reworded=next with { Description="Discarded summary" };
        var alternative=reworded with { Id="echo",AdviceStep=0 };
        var projected=StrategicValidation.BindSources(state,first with { Opportunities=[reworded,alternative] },links,false,"later",1002);
        Assert.Equal(saved.Description,Assert.Single(projected.Opportunities).Description);
        var forecast=new StrategicHorizon("Immediate","","","Unverified forecast","",saved.Source);
        var clean=StrategicValidation.BindSources(state,first with { Opportunities=[next], Horizons=[forecast] },links,false,"later",1002);
        Assert.Empty(clean.Horizons);
        Assert.Equal(saved.Source,Assert.Single(clean.Opportunities).Source);
        var shadow=next with { AdviceStep=0, RequiredItems=new() { [42]=2 } };
        var result=StrategicValidation.BindSources(state,first with { Opportunities=[next,shadow] },links,false,"later",1002);
        Assert.Empty(Assert.Single(result.Opportunities).RequiredItems);
        Assert.Throws<ProtocolException>(()=>Resolve(next with { RequiredItems=new() { [42]=2 } }));
        Assert.Throws<ProtocolException>(()=>Resolve(next with { Source=next.Source with { ContentHash=new('A',64) } }));
        Assert.Throws<ProtocolException>(()=>Resolve(next with { CostCopper=1 }));
        Assert.Throws<ProtocolException>(()=>Resolve(next with { DestinationKeys=["other"] }));
        Assert.Throws<ProtocolException>(()=>Resolve(next,saved.Source.ExpiresAt));
    }

    [Fact]
    public void CatalogProposalUsesOnlyCompleteObservedStopsAndNeverCreatesResearch()
    {
        var state = State(Game(),Game(900002)) with { Research = [], AdviceMapPins = [] };
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        var action = new ItineraryAction("deliver",1,"Deliver both.",[new(900001,"TurnIn"),new(900002,"TurnIn")],
            false,["first","second"],[],"",[]);
        var plan = new ProgressionItinerary([action]);
        var opportunity = new StrategicOpportunity("deliver","Quests","Deliver both.",[],[],[],[],[],
            "Delivered",30,0,.8,1,action.DestinationKeys,action.Requirements,[],
            new("Observation","pois",client,1001,0,new('0',64))) { AdviceStep=1 };
        var answer = new Recommendation("Deliver both.",[],"fixture",Advice:new(NextSteps:plan.Text,Itinerary:plan))
            { StrategyResponse = new([opportunity],[],[],[],[],[]) };
        Recommendation Resolve(CharacterState s) => ReplyEvidence.Reconcile(s,answer,null,1002,(_,_)=>{});
        var resolved=Resolve(state);
        Assert.False(resolved.UnresolvedBindings);
        var bound=StrategicValidation.BindSources(state,resolved.StrategyResponse!,[],false,"fixture",1002);
        Assert.Equal("Model",Assert.Single(bound.Opportunities).Source.Origin);
        Assert.Null(resolved.MapPins);
        var accepted=state with { Advice=resolved.Advice! };
        Assert.Equal(2,LocalNavigationPlanner.Destinations(accepted,1002).Count);
        var searched=ReplyEvidence.Reconcile(state,answer with { WebResearchPerformed=true },null,1002,(_,_)=>{});
        Assert.False(searched.UnresolvedBindings);
        Assert.Empty(Assert.Single(searched.Advice!.Itinerary!.Actions).DestinationKeys);
        Assert.Empty(Assert.Single(searched.StrategyResponse!.Opportunities).DestinationKeys);
        Assert.Null(searched.MapPins);
        ProgressionItineraries.ValidateBindings(state,searched,1002);
        Assert.All(LocalNavigationPlanner.Destinations(state with { Advice=searched.Advice },1002),
            stop=>Assert.Equal(NavigationNetworks.ObservedQuestMapSource,stop.SourceUrl));
        var partial=Resolve(state with { MapObservation=State(Game()).MapObservation });
        Assert.True(partial.UnresolvedBindings);
        Assert.Throws<ProtocolException>(()=>StrategicValidation.BindSources(state,partial.StrategyResponse!,[],false,"fixture",1002));
    }

    [Fact]
    public void GameHandInPositionWinsWithoutChangingResearchIdentitySchedulingOrCompletion()
    {
        var game = Game(); var state = State(game);
        var before = JsonSerializer.Serialize(state, Protocol.Json);
        var destinationKey = MainAdvice.DestinationKey(state);
        var resolved = Assert.Single(ResearchMapPins.ForLocalPlan(state,1002));
        Assert.Equal(game.X, resolved.X); Assert.Equal(game.Y, resolved.Y);
        Assert.Equal(Pin().Id, resolved.Id); Assert.Equal(Pin().Name, resolved.Name);
        Assert.Equal(Pin().SourceUrl, resolved.SourceUrl); Assert.True(resolved.NextStep);
        Assert.Contains("Exported game map", resolved.Source); Assert.Contains("1001", resolved.Notes);
        Assert.Contains("65.2, 21.2", resolved.Notes); Assert.Contains(Pin().Notes!, resolved.Notes);
        var destination = Assert.Single(LocalNavigationPlanner.Destinations(state, 1002));
        Assert.Equal(new MapPoint(game.X, game.Y), destination.Position);
        Assert.Equal(destinationKey, MainAdvice.DestinationKey(state));
        Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
        Assert.Empty(state.NextStepChecks); Assert.Empty(state.AutomaticAttempts);
        Assert.Equal(Pin(), Assert.Single(ResearchMapPins.ForPlan(state,1002)));
    }

    [Fact]
    public async Task WarmRouteDropsObsoleteTurnInAndRedrawsFromFreshCoordinatesDuringAssessment()
    {
        using var scope=PublicNavigationData.Use(null);
        var pin=Pin() with { X=.259, Y=.785 };
        var state=ResearchFixture.Ground(State() with { AdviceMapPins=[pin] });
        var origin=new PlayerMapSnapshot(1453,"City",new(.635,.725),null,1002,[],"");
        using var display=new NavigationDisplay(useLocal:true);
        async Task<NavigationPresentation> WaitForPath(PlayerMapSnapshot snapshot)
        {
            var deadline=DateTime.UtcNow.AddSeconds(15);
            NavigationPresentation plan;
            do
            {
                plan=display.Update(state,snapshot,snapshot.ObservedAt).Progression;
                if(plan.Paths.Any(p=>p.Geometry=="Path"))return plan;
                await Task.Delay(20);
            }while(DateTime.UtcNow<deadline);
            Assert.Fail(plan.Route.Status);
            return plan;
        }
        var initial=await WaitForPath(origin);
        Assert.Equal(pin.X,Assert.Single(initial.Paths,p=>p.RouteDestination).X);
        var observed=Game() with { X=.4,Y=.854 };
        state=state with { MapObservation=State(observed).MapObservation! with {ObservedAt=1006},
            UncertainBatchId="pending",UncertainWorkKind=AdviceWorkKind.Advice };
        var saved=origin with {ObservedAt=900,Position=new(.72,.72)};
        for(var i=0;i<5;i++)
        {
            Assert.Empty(display.Update(state,saved,1006,false).Progression.Paths);
            await Task.Delay(10);
        }
        // An unknown starting floor with no safe anchor still clears the obsolete line.
        var fresh=new PlayerMapSnapshot(1455,"Interior",new(.459,.582),null,1007,[],"");
        var deadline=DateTime.UtcNow.AddSeconds(15);
        NavigationPresentation blocked;
        do
        {
            blocked=display.Update(state,fresh,1007).Progression;
            Assert.All(blocked.Paths,pin=>
            {
                Assert.True(pin.RouteDestination);
                Assert.Equal(observed.X,pin.X);
                Assert.Equal(observed.Y,pin.Y);
            });
            if(blocked.LocalRouteNotice.Length>0)break;
            await Task.Delay(20);
        }while(DateTime.UtcNow<deadline);
        Assert.Contains("floor is uncertain",blocked.LocalRouteNotice);
        Assert.Single(blocked.Paths);

        // From a usable origin a stacked destination can now show a nearby walk.
        // Its marker must match the new observation, never the obsolete hand-in.
        var nearby=await WaitForPath(origin with {ObservedAt=1020});
        var marker=Assert.Single(nearby.Paths,p=>p.RouteDestination);
        Assert.Equal((observed.X,observed.Y),(marker.X,marker.Y));
        Assert.True(nearby.UnresolvedApproach);
        Assert.Equal(0,nearby.Route.CompletedStops);
        Assert.Null(nearby.CompletionKey);

        observed=observed with {X=.402};
        state=state with {MapObservation=State(observed).MapObservation! with {ObservedAt=1021}};
        var updated=await WaitForPath(origin with {ObservedAt=1021});
        var end=Assert.Single(updated.Paths,p=>p.RouteDestination);
        Assert.Equal((observed.X,observed.Y),(end.X,end.Y));
        Assert.True(updated.Retained);
        Assert.True(updated.UnresolvedApproach);
        Assert.Null(updated.CompletionKey);
        Assert.Empty(state.NextStepChecks);
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void LateGameImportReconcilesEachQuestInsteadOfAddingCompetingMarkers()
    {
        var state = ResearchFixture.Ground(State() with { AdviceMapPins = [Pin(), Pin(900002)] });
        List<MapPoi> Display(CharacterState current) => QuestMapLocations.Combine(current,
            ResearchMapPins.Resolve(current,1002), PlayerMapSnapshot.From(current).Points);
        Assert.Equal(2, Display(state).Count);
        var imported = ResearchFixture.Ground(State(Game(), Game(900002)) with { AdviceMapPins = state.AdviceMapPins });
        var shown = Display(imported);
        Assert.Equal(2, shown.Count); Assert.All(shown, pin => Assert.Equal(Game().Y, pin.Y));
        Assert.Equal(state.AdviceMapPins.Select(pin => pin.Id), shown.Select(pin => pin.Id));
        Assert.Equal(JsonSerializer.Serialize(shown, Protocol.Json), JsonSerializer.Serialize(Display(imported), Protocol.Json));
    }

    [Fact]
    public void MapWindowRefreshReplacesTheDisplayedPositionWithoutAddingASecondQuestMarker()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-quest-location-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = ResearchFixture.Ground(State(),DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                using var form = new MapForm(() => [state], directory, state.CharacterId);
                var canvas = (MapCanvas)typeof(MapForm).GetField("canvas", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;
                var refresh = typeof(MapForm).GetMethod("RefreshMap", BindingFlags.NonPublic | BindingFlags.Instance)!;
                Assert.Equal(Pin().Y, Assert.Single(canvas.Points, pin => pin.QuestId == Pin().QuestId).Y);
                state = ResearchFixture.Ground(State(Game()),DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                refresh.Invoke(form, null); refresh.Invoke(form, null);
                var shown = Assert.Single(canvas.Points, pin => pin.QuestId == Pin().QuestId);
                Assert.Equal(Pin().Id, shown.Id); Assert.Equal(Game().Y, shown.Y);
                Assert.Equal(Game().X, shown.X);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void MapWindowShowsTheSameConditionalDestinationAsAdvice(bool retail, int mapId)
    {
        var directory = Directory.CreateTempSubdirectory("aac-advice-map-");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var state = RetailTests.State(retail);
                var contact = Pin() with { MapId = mapId };
                state.Sections["quests"] = new("available", now, JsonNode.Parse("""
                    {"active":[{"id":900001,"title":"Fixture hand-in","readyToTurnIn":false}]}
                    """)!.AsObject());
                var trip = new ProgressionItinerary([
                    new("report", 1, "Report when ready.", [new(900001, "TurnIn")],
                        false, [contact.Id], [], "When ready", [])
                ]);
                state = ResearchFixture.Ground(state with
                {
                    AssessedAt = now, Advice = new(NextSteps: trip.Text, Itinerary: trip),
                    AdviceMapPins = [contact],
                    Telemetry = new("available", now, new() { ["mapId"] = mapId, ["x"] = .2, ["y"] = .3 })
                }, now);
                using var form = new MapForm(() => [state], directory.FullName, state.CharacterId, useLocalRouting: false);
                var sources = (Dictionary<string, ToolStripMenuItem>)typeof(MapForm)
                    .GetField("sources", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;
                var filter = typeof(MapForm).GetMethod("Filter", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var refresh = typeof(MapForm).GetMethod("RefreshMap", BindingFlags.NonPublic | BindingFlags.Instance)!;
                var location = Assert.Single(MainAdvice.StepLocations(state, now)[1]);
                var visible = Assert.Single(form.Canvas.Points, pin => pin.Id == contact.Id);
                Assert.Equal((location.Point.MapId, location.Point.X, location.Point.Y), (visible.MapId, visible.X, visible.Y));
                Assert.Equal(location.Availability, visible.AdviceAvailability);
                Assert.Equal(1, form.Canvas.StepNumbers[visible.Id]);
                Assert.Contains("Turn-in when ready", MapPoiTooltip.Format(visible, state));
                Assert.False(MapRelevance.Includes(contact, state));
                sources["Research pins"].Checked = false;
                filter.Invoke(form, null);
                Assert.DoesNotContain(form.Canvas.Points, pin => pin.Id == contact.Id);
                sources["Research pins"].Checked = true;
                state = state with { Research = [] };
                refresh.Invoke(form, null);
                Assert.DoesNotContain(form.Canvas.Points, pin => pin.Id == contact.Id);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
    }

    [Theory]
    [InlineData("Objective")]
    [InlineData("other phase")]
    [InlineData("other map")]
    [InlineData("other quest")]
    [InlineData("ambiguous")]
    [InlineData("unavailable")]
    [InlineData("removed quest")]
    [InlineData("area")]
    public void UnrelatedApproximateOrUnusableGameMarkersCannotRelocateResearch(string condition)
    {
        var game = Game(); var state = State(game);
        state = condition switch
        {
            "Objective" => State(Game(phase: "Objective")) with { AdviceMapPins = [Pin(phase: "Objective")] },
            "other phase" => State(Game(phase: "Pickup")),
            "other map" => State(game with { MapId = 1436 }),
            "other quest" => State(Game(900002)),
            "ambiguous" => State(game, game with { Id = "alternative", X = .6 }),
            "unavailable" => state with { MapObservation = state.MapObservation! with { Status = "unavailable" } },
            "area" => state with { AdviceMapPins = [Pin() with { Geometry = "Area", Radius = .1 }] },
            _ => state with { Sections = new(state.Sections) { ["quests"] = new("available", 1002, new() { ["active"] = new JsonArray() }) } }
        };
        state=ResearchFixture.Ground(state);
        Assert.Equal(state.AdviceMapPins[0], Assert.Single(ResearchMapPins.ForLocalPlan(state,1002)));
    }

    [Fact]
    public void CachedGraphDestinationUsesSameObservedPositionWithoutRewritingTheGraph()
    {
        var state = State(Game()); var pin = Pin();
        var graph = new NavigationNetwork(LocalTerrain.Client, 1000, 2000,
            [new("goal", pin.Name, pin.MapId, pin.X, pin.Y, pin.SourceUrl!)], [],
            [new(1, "goal", pin.QuestId!.Value, pin.QuestPhase)], [new("Fixture", pin.SourceUrl!)],
            AdviceFingerprint: NavigationNetworks.Fingerprint(state.Advice.NextSteps));
        state = state with { NavigationNetwork = graph };
        var destination = Assert.Single(LocalNavigationPlanner.Destinations(state, 1002));
        Assert.Equal(new MapPoint(Game().X, Game().Y), destination.Position);
        Assert.Same(graph, state.NavigationNetwork); Assert.Equal(pin.Y, graph.Nodes[0].Y);
    }
}
