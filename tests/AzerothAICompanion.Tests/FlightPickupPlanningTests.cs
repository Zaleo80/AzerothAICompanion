using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class FlightPickupPlanningTests
{
    private static CharacterState State()=>ContextMerger.Apply(null,ContextTests.Update()) with
    {
        TravelKnowledge=new("Forever/1.60.1/71139",
            [new("flight:1","Learned",1,false,800,"TaxiWindow"),
             new("flight:2","Unlearned",1,true,900,"MapHint"),
             new("flight:3","Unknown",1,null,950,"MapHint"),
             new("flight:4","Legacy flag",1,false,950,"MapHint")],[])
    };

    private static JsonNode Read(GameDataToolSession tools,string id)=>JsonNode.Parse(tools.Invoke("game_data_query",
        new(){["dataset"]="observations",["id"]=id})["contentItems"]![0]!["text"]!.GetValue<string>())!["records"]![0]!;

    private static GameDataRecord Reference(string id,string name,int map,string faction="Alliance",string? playerClass=null)
        =>new("flights",id,name,new FlightReference(id,name,name,faction,map,.1,.2,[],"https://example.com/flight",null,playerClass),
            new("Fixture public reference","Forever/1.60.1/71139",ObservedAt:900),map,Category:"Flight");

    [Fact]
    public void CandidateIndexCoversCurrentAndAcceptedJourneyMapsWithFrozenEligibilityAndNoCoordinates()
    {
        var state=State() with{Telemetry=new("available",1000,new(){["mapId"]=1})};
        state.Sections["zone"]=new("available",900,new(){["mapId"]=3});
        state.Sections["character"].Data!["faction"]="Alliance";state.Sections["character"].Data!["classToken"]="PALADIN";
        var action=new ItineraryAction("later",1,"Visit the later journey stop.",[],true,["later"],[],"",[]);
        state=state with{Advice=new(NextSteps:"1. "+action.Text,Itinerary:new([action])),AdviceMapPins=[
            new("later",2,"Later journey stop","Landmark",.3,.4,"Fixture","https://example.com/later",NextStep:true),
            new("obsolete",3,"Old saved destination","Landmark",.3,.4,"Fixture","https://example.com/old",NextStep:true)]};
        state=ResearchFixture.Ground(state,1000);
        var records=new[]{Reference("flight:1","Known",1),Reference("flight:2","Current unlearned",1),
            Reference("flight:3","Later unknown",2,"Neutral"),Reference("flight:4","Other faction",1,"Horde"),
            Reference("flight:5","Other class",1,playerClass:"MAGE"),Reference("flight:6","Other map",3)};
        var mutable=JsonSerializer.SerializeToNode(records[2].Data,Protocol.Json)!;
        records[2]=records[2] with{Data=mutable};
        var snapshot=new GameDataSnapshot(records,"Forever/1.60.1/71139",1000);mutable["name"]="Changed after capture";
        var context=JsonSerializer.SerializeToNode(CompactAdviceContext.Travel(state,snapshot),Protocol.Json)!;
        var candidates=context["flightDiscovery"]!["candidates"]!.AsArray();
        Assert.Equal(new[]{"flight:2","flight:3"},candidates.Select(row=>row!["id"]!.GetValue<string>()));
        Assert.True(candidates[0]!["undiscovered"]!.GetValue<bool>());Assert.Null(candidates[1]!["undiscovered"]);
        Assert.Equal("Later unknown",candidates[1]!["name"]!.GetValue<string>());
        Assert.DoesNotContain("\"x\"",context.ToJsonString());Assert.DoesNotContain("\"y\"",context.ToJsonString());
    }

    [Fact]
    public void CompactDiscoverySeparatesProofFromUnknownWithoutCoordinatesOrInventedUnlocks()
    {
        var state=State();var original=JsonSerializer.Serialize(state,Protocol.Json);
        var context=JsonSerializer.SerializeToNode(CompactAdviceContext.Travel(state),Protocol.Json)!;
        var discovery=context["flightDiscovery"]!;
        Assert.Equal("flight:1",Assert.Single(discovery["learnedIds"]!.AsArray())!.GetValue<string>());
        Assert.Equal("flight:2",Assert.Single(discovery["confirmedUnlearnedIds"]!.AsArray())!.GetValue<string>());
        Assert.Contains("Other nodes remain unknown",discovery["policy"]!.GetValue<string>());
        Assert.DoesNotContain("\"x\"",context.ToJsonString());Assert.DoesNotContain("\"y\"",context.ToJsonString());
        Assert.Equal(original,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Empty(TravelNavigation.PlanningContext(ContextMerger.Apply(null,ContextTests.Update())).Flights);
    }

    [Fact]
    public void RetainedAccessLookupPreservesOriginalProofAcrossPatchesWithoutACurrentTravelSection()
    {
        var state=State();state.Sections["client"].Data!["build"]="71346";
        var snapshot=new GameDataSnapshot(GameDataSnapshot.CharacterRecords(state,1100),"Forever/1.60.1/71346",1100);
        state=state with{TravelKnowledge=new("Forever/1.60.1/71346",[],[])};
        var row=Read(new(snapshot),"flightAccess/flight:1");
        Assert.False(row["data"]!["undiscovered"]!.GetValue<bool>());
        Assert.Equal("TaxiWindow",row["data"]!["evidence"]!.GetValue<string>());
        Assert.Equal(800,row["provenance"]!["observedAt"]!.GetValue<long>());
        Assert.Equal("Forever/1.60.1/71139",row["provenance"]!["sourceClientKey"]!.GetValue<string>());
        Assert.False(row["provenance"]!["requiresCurrentBuildVerification"]!.GetValue<bool>());
        Assert.Single(snapshot.Rows,row=>row.Category=="FlightAccess");
        Assert.Empty(TravelEvidence.Merge(state).Flights);
    }

    [Fact]
    public async Task DiscoveryAndRequiredFlightReviewReachFullAndDeltaAssessmentsInTheExistingRequests()
    {
        var state=State();var response=JsonNode.Parse(new ChatGptAdvisorTests.FakeRpc().Response)!;
        state.Sections["zone"]=new("available",1000,new(){["mapId"]=9999});
        state.Sections["character"].Data!["faction"]="Alliance";
        response["preparationReview"]=new JsonObject{["classTraining"]="Reviewed.",["activityReadiness"]="Reviewed.",
            ["talentAllocation"]="Reviewed.",["dungeonQuests"]="Reviewed.",
            ["flightPoints"]="Review eligible journey nodes and combine a useful pickup into the appropriate existing step."};
        var rpc=new ChatGptAdvisorTests.FakeRpc{Response=response.ToJsonString()};
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture",referenceData:_=>[Reference("flight:99999","Journey hub",9999)]);
        var answer=await advisor.RecommendAsync(state,ContextTests.Update(),default);
        var delta=ContextTests.Update("delta",1,2,"unchanged-flight-evidence") with{Sections=new()};
        await advisor.RecommendAsync(ContextMerger.Apply(state with{ProviderResponseId=answer.ProviderResponseId,RequestsSinceRefresh=1},delta),delta,default);
        var turns=rpc.Calls.Where(call=>call.Method=="turn/start").ToList();Assert.Equal(2,turns.Count);
        Assert.Single(rpc.Calls,call=>call.Method=="thread/start");
        foreach(var turn in turns)
        {
            var input=JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            Assert.Equal("flight:1",Assert.Single(input["travelPlanning"]!["flightDiscovery"]!["learnedIds"]!.AsArray())!.GetValue<string>());
            Assert.Equal("Journey hub",Assert.Single(input["travelPlanning"]!["flightDiscovery"]!["candidates"]!.AsArray())!["name"]!.GetValue<string>());
            Assert.Contains(turn.Parameters["outputSchema"]!["properties"]!["preparationReview"]!["required"]!.AsArray(),
                value=>value!.GetValue<string>()=="flightPoints");
        }
        Assert.All(rpc.ToolSessions,tools=>Assert.Null(Read(tools,"flightAccess/flight:4")["data"]!["undiscovered"]));
        Assert.Contains("combine a useful pickup",answer.Advice!.PreparationReview!.FlightPoints);
        Assert.False(answer.WebResearchPerformed);Assert.Null(answer.MapPins);Assert.Empty(state.AutomaticAttempts);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("42")]
    public void InvalidFlightFindingsAreRejectedWhileLegacyReviewsRemainReadable(string malformed)
    {
        var review=JsonNode.Parse("""{"classTraining":"Reviewed.","activityReadiness":"Reviewed."}""")!;
        Assert.Equal("",CharacterPreparation.Read(review)!.FlightPoints);
        review["flightPoints"]="";
        Assert.Equal("",CharacterPreparation.Read(review)!.FlightPoints);
        review["flightPoints"]=JsonNode.Parse(malformed);
        Assert.Throws<ProtocolException>(()=>CharacterPreparation.Read(review));
    }

    [Fact]
    public void CombinedFlightPickupKeepsTheStepLimitDestinationOrderAndManualConfirmationBoundary()
    {
        const string url="https://example.com/fixture";
        var state=State() with{Preferences=new(MaximumNextSteps:1),AssessedAt=1000};
        var action=new ItineraryAction("trip",1,"Learn the flight point if not learned, then deliver the supplies.",
            [new(42,"TurnIn")],true,["flight","return"],[],"",[]);
        state=state with{Advice=new(NextSteps:"1. "+action.Text,Itinerary:new([action])),AdviceMapPins=[
            new("flight",1431,"Flight master","Flight",.73,.46,"Fixture",url,NextStep:true),
            new("return",1431,"Return contact","Quest",.77,.44,"Fixture",url,QuestId:42,QuestPhase:"TurnIn",NextStep:true)]};
        state=ResearchFixture.Ground(state,1000);
        Assert.Equal(new[]{"Flight master","Return contact"},LocalNavigationPlanner.Destinations(state,1001).Select(stop=>stop.Name));
        state=state with{History=[new("fixture",new(1,"quest_turned_in","42",1002),1002)]};
        var check=Assert.Single(NextStepChecklist.Current(state,1003));
        Assert.True(check.ManualOnly);Assert.Null(check.CompletedAt);
        Assert.Single(ProgressionItineraries.For(state).Actions);Assert.DoesNotContain("flight:2",NavigationPlanner.Access(state));
    }

    [Theory]
    [InlineData(true, 84)]
    [InlineData(false, 1453)]
    public void AdviceShowsTheSourcedLearningStopUsingMatchingObservedFactionWithoutUnlockingTravel(bool retail, int mapId)
    {
        var state = RetailTests.State(retail);
        state.Sections["character"].Data!["faction"] = "Alliance";
        var client = SqliteKnowledgeStore.ClientKey(state)!;
        const string url = "https://example.com/fixture";
        var action = new ItineraryAction("learn", 1, "Learn the flight point when accessible.", [], true,
            ["master"], [], "The current phase permits access.", []);
        var itinerary = new ProgressionItinerary([action]);
        var stop = new MapPoi("researched", mapId, "Fixture flight master", "Flight", .51, .71,
            "AI research · Fixture", url, NextStep: true) { ItineraryKey = "master" };
        var observation = new FlightObservation("flight:8", stop.Name, mapId, true, 999, "MapHint", client)
            { Faction = "Neutral" };
        var member = new StrategicOpportunity("learn-master", "Travel", action.Text, [], [], [], [], [],
            "Learn the flight point", 90, 0, 1, 0, ["master"], [], [],
            new("Model", "fixture", client, 1000, 2000, new('A', 64)))
        {
            AdviceStep = 1,
            OutcomeCriteria = [new("learned", "Flight", "flight:8", 1, "The flight point is learned.")]
        };
        var step = new StrategicPlanStep(action.Id, 1, [], [member.Id], [], ["master"],
            member.ExpectedOutcome, [], 0, [], "");
        state = ResearchFixture.Ground(state with
        {
            AssessedAt = 1000,
            Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary),
            AdviceMapPins = [stop],
            TravelKnowledge = new(client, [observation], []),
            Strategy = new()
            {
                Plan = new("plan", 1, "context", client, state.SessionId, 1000, [step], [], ""),
                Opportunities = [member]
            }
        });

        Assert.False(MapRelevance.Includes(stop, state));
        var shown = Assert.Single(MainAdvice.StepLocations(state, 1002)[1]);
        Assert.Equal(stop, shown.Point);
        Assert.Equal(AdviceLocationAvailability.FlightMasterIfAccessible, shown.Availability);
        Assert.Equal("**Flight master if accessible**  Fixture flight master · Fixture map (51.0, 71.0)",
            Assert.Single(AdvicePanels.FormatStepLocations([shown], _ => "Fixture map")));
        Assert.DoesNotContain(observation.Id, NavigationPlanner.Access(state));
        Assert.Equal(new MapPoint(.51, .71), Assert.Single(LocalNavigationPlanner.Destinations(state, 1002)).Position);

        Assert.Empty(MainAdvice.StepLocations(state with { Research = [] }, 1002));
        Assert.Empty(MainAdvice.StepLocations(state with { Strategy = new() }, 1002));
        Assert.Empty(MainAdvice.StepLocations(state, 2001));
        foreach (var incompatible in new[]
        {
            observation with { Faction = "Horde" },
            observation with { Id = "flight:9" },
            observation with { Name = "Another flight master" },
            observation with { Undiscovered = null },
            observation with { Undiscovered = false, Evidence = "TaxiWindow" },
            observation with { SourceClientKey = retail ? "Forever/1.60.1/71139" : RetailAtlas.Client }
        })
            Assert.Empty(MainAdvice.StepLocations(state with { TravelKnowledge = new(client, [incompatible], []) }, 1002));
    }
}
