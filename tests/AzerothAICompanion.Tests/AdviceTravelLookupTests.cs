using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class AdviceTravelLookupTests
{
    private const long Now = 1000;

    private static CharacterState Trip(bool retail)
    {
        var state = retail ? AdviceTravelContinuityTests.Trip(true, (84,"Training court",.812,.66))
            : AdviceTravelContinuityTests.Trip(false, (1431,"Contact",.737,.49));
        return state with { Version=1, Telemetry = new("available",Now,new()
        {
            ["mapId"]=retail ? 84 : 1431, ["x"]=retail ? .70943 : .73, ["y"]=retail ? .72592 : .46
        }) };
    }

    private static JsonObject Args(params string[] ids) => new() { ["stops"] = JsonSerializer.SerializeToNode(ids) };
    private static JsonObject Read(JsonObject output)
    {
        Assert.True(output["success"]!.GetValue<bool>(), output.ToJsonString());
        return JsonNode.Parse(output["contentItems"]![0]!["text"]!.GetValue<string>())!.AsObject();
    }

    private static (GameDataToolSession Tools, string[] Ids) Capture(CharacterState state, long now = Now)
    {
        var payload = JsonSerializer.SerializeToNode(new
        {
            sessionBrief = new { reusableDestinations = state.AdviceMapPins.Select(p => new {key = p.Id}) },
            questAreas = QuestAreas.Context(state, now)
        }, Protocol.Json)!.AsObject();
        var lookup = new StrategicToolSession(state, ContextTests.Update() with {CharacterId=state.CharacterId}, now).BindTravel(payload);
        var ids = payload["sessionBrief"]!["reusableDestinations"]!.AsArray()
            .Concat(payload["questAreas"]!["observedStops"]!.AsArray())
            .Select(r => r!["travelId"]?.GetValue<string>()).OfType<string>().ToArray();
        return (new GameDataToolSession(new([],SqliteKnowledgeStore.ClientKey(state),now)) { Advice=true, Travel=lookup }, ids);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProviderCanPreviewBeforeAnswerOnSnapshotAndDelta(bool retail)
    {
        var state=Trip(retail);
        var rpc=new PreviewRpc();
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture",clock:new ResearchFixture.Clock(Now));
        var update=ContextTests.Update() with { CharacterId=state.CharacterId, Sections=state.Sections };
        var answer=await advisor.RecommendAsync(state,update,default);
        var delta=ContextTests.Update("delta",1,2,"next") with { CharacterId=state.CharacterId, Sections=[] };
        state=state with { Version=2, ProviderResponseId=answer.ProviderResponseId, RequestsSinceRefresh=1 };
        await advisor.RecommendAsync(state,delta,default);

        var thread=Assert.Single(rpc.Inner.Calls,c=>c.Method=="thread/start").Parameters;
        Assert.Single(thread["dynamicTools"]!.AsArray(),t=>t!["name"]!.ToString()=="compare_travel");
        Assert.Equal(2,rpc.Inner.Calls.Count(c=>c.Method=="turn/start"));
        Assert.Equal(2,rpc.Results.Count);
        Assert.All(rpc.Results,result =>
        {
            Assert.True(result["selected"]!["connected"]!.GetValue<bool>());
            Assert.Equal(SqliteKnowledgeStore.ClientKey(state),result["clientKey"]!.ToString());
            Assert.DoesNotContain(".70943",result.ToJsonString());
            Assert.DoesNotContain("characterId", result.ToJsonString());
            Assert.DoesNotContain("shapePoints", result.ToJsonString());
            Assert.DoesNotContain("sourceUrl", result.ToJsonString());
        });
        Assert.False(answer.WebResearchPerformed);
        Assert.Null(answer.MapPins);
        Assert.Empty(state.NextStepChecks);
        Assert.Empty(state.AutomaticAttempts);
        Assert.False((await rpc.Call(rpc.LastId!))["success"]!.GetValue<bool>());
    }

    private sealed class PreviewRpc : ICodexRpc
    {
        internal readonly ChatGptAdvisorTests.FakeRpc Inner = new();
        private readonly CodexToolRouter router = new();
        private string thread = "", turn = "";
        private int sequence;
        internal string? LastId;
        internal readonly List<JsonObject> Results = [];

        public async Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken token)
        {
            var result=await Inner.RequestAsync(method, parameters, token);
            if(method=="thread/start") thread=result["thread"]!["id"]!.ToString();
            if(method=="turn/start") turn=result["turn"]!["id"]!.ToString();
            return result;
        }

        public CodexToolScope RegisterTools(string id,GameDataToolSession tools,CancellationToken token) =>
            router.Register(id,tools,token);

        internal async Task<JsonObject> Call(string id)
        {
            var request = new JsonObject { ["method"]="item/tool/call", ["id"]=++sequence, ["params"]=new JsonObject
            {
                ["threadId"]=thread, ["turnId"]=turn, ["callId"]="comparison-"+sequence,
                ["tool"]="compare_travel", ["arguments"]=Args(id)
            }};
            return (await router.RespondAsync(request))["result"]!.AsObject();
        }

        public async IAsyncEnumerable<JsonObject> Notifications([EnumeratorCancellation] CancellationToken token)
        {
            var input = Inner.Calls.Last(c=>c.Method=="turn/start").Parameters["input"]!.AsArray();
            Assert.Contains(input, item=>item!["text"]!.ToString().Contains("compare_travel"));
            var payload=JsonNode.Parse(input[0]!["text"]!.GetValue<string>())!;
            var id=payload["sessionBrief"]!["reusableDestinations"]![0]!["travelId"]!.GetValue<string>();
            if (LastId != null) Assert.False((await Call(LastId))["success"]!.GetValue<bool>());
            Results.Add(Read(await Call(id)));
            LastId=id;
            await foreach (var notification in Inner.Notifications(token)) yield return notification;
        }
    }

    [Fact]
    public void IncompletePortalAndChangingPlayerPositionCannotProduceFalseTimeSavings()
    {
        var state=AdviceTravelContinuityTests.Trip(true,(2339,"Remote contact",.40,.12)) with
        { Telemetry=new("available",Now,new(){["mapId"]=84,["x"]=.495,["y"]=.8674}) };
        var (tools,ids)=Capture(state);
        state.Telemetry.Data!["mapId"]=2339;
        state.Research.Clear();
        var request=Args(Assert.Single(ids));
        var first=Read(tools.Invoke("compare_travel",request));
        var selected=first["selected"]!;
        Assert.Contains("Portal",selected["modes"]!.ToJsonString());
        Assert.False(selected["connected"]!.GetValue<bool>());
        Assert.Equal(1,selected["firstBlockedOrdinal"]!.GetValue<int>());
        Assert.Null(selected["totalSeconds"]);
        Assert.Null(selected["totalCopper"]);
        Assert.All(first["alternatives"]!.AsArray(),a=>Assert.Null(a!["extraSeconds"]));
        int size=tools.ResultBytes;
        Assert.True(JsonNode.DeepEquals(first,Read(tools.Invoke("compare_travel",request))));
        Assert.Equal(1,tools.ReusedPages);
        Assert.Equal(2*size,tools.ResultBytes);
    }

    [Fact]
    public void OnlyCurrentOwnedBoundStopsAreAcceptedAndNoOriginCanBeSupplied()
    {
        var state=Trip(true);
        var (tools,ids)=Capture(state);
        string id=Assert.Single(ids);
        var inject=Args(id);
        inject["x"]=.5;
        foreach (var args in new[] {new JsonObject(),Args(),Args(id,id),Args("invalid"),Args(id,"missing"),inject,
            new JsonObject { ["stops"]=new JsonArray(1) },Args(Enumerable.Repeat(id,11).ToArray())})
            Assert.False(tools.Invoke("compare_travel",args)["success"]!.GetValue<bool>());
        Assert.Empty(Capture(state with {Telemetry=null}).Ids);
        Assert.Empty(Capture(state with {NavigationOptions=new(Enabled:false)}).Ids);
        Assert.Empty(Capture(state with {Research=[state.Research[0] with {OwnerCharacterId="other"}]}).Ids);
        Assert.Empty(Capture(state with {Research=[state.Research[0] with {ExpiresAt=Now}]}).Ids);
        Assert.Empty(Capture(state with {Research=[state.Research[0] with {ClientKey=LocalTerrain.Client}]}).Ids);
        state.Telemetry!.Data!["clientKey"]=LocalTerrain.Client;
        Assert.Empty(Capture(state).Ids);
        state.Telemetry.Data.Remove("clientKey");
        state.Sections["client"].Data!["build"]="1";
        Assert.Empty(Capture(state).Ids);
        Assert.False(new GameDataToolSession(new([],RetailAtlas.Client,Now)) { Travel=tools.Travel }
            .Invoke("compare_travel",Args(id))["success"]!.GetValue<bool>());
    }

    [Fact]
    public void CurrentObservedQuestCanBeComparedWithoutPreviouslyPublishedAdvice()
    {
        var state=Trip(true) with { AdviceMapPins=[], Research=[], Advice=new(), AssessedAt=0, AssessedSections=[],
            MapObservation=new("partial",Now,new(){["mapId"]=84,["points"]=JsonSerializer.SerializeToNode(new[]
            {new MapPoi("quest",84,"Quest area","Quest",.812,.66,"Observed",QuestId:7)},Protocol.Json)}) };
        var (tools,ids)=Capture(state);
        var id=Assert.Single(ids);
        Assert.True(Read(tools.Invoke("compare_travel",Args(id)))["selected"]!["connected"]!.GetValue<bool>());
        Assert.Empty(state.AdviceMapPins);
        Assert.Equal(0,state.AssessedAt);
    }

    [Fact]
    public void DifferentOrdersStayBoundToTheSameOriginAndReplaysDoNotConsumeAnotherSolve()
    {
        var state=AdviceTravelContinuityTests.Trip(true,(84,"Training court",.812,.66),(84,"Tower entrance",.495,.8674))
            with { Telemetry=Trip(true).Telemetry, AssessedAt=0 };
        var (tools,ids)=Capture(state);
        Assert.Equal(2,ids.Length);
        var forward=Read(tools.Invoke("compare_travel",Args(ids)));
        var reverse=Read(tools.Invoke("compare_travel",Args(ids[1],ids[0])));
        Assert.Equal(ids[0],forward["stops"]![0]!["travelId"]!.ToString());
        Assert.Equal(ids[1],reverse["stops"]![0]!["travelId"]!.ToString());
        Assert.Equal(forward["positionObservedAt"]!.ToString(),reverse["positionObservedAt"]!.ToString());
        Assert.False(JsonNode.DeepEquals(forward["selected"],reverse["selected"]));
        Assert.Empty(forward["sameStops"]!.AsArray());
        var change=Assert.Single(reverse["sameStops"]!.AsArray())!;
        Assert.Equal(forward["order"]!.ToString(),change["previousOrder"]!.ToString());
        Assert.Equal(reverse["selected"]!["totalSeconds"]!.GetValue<double>() - forward["selected"]!["totalSeconds"]!.GetValue<double>(),
            change["secondsChange"]!.GetValue<double>(), 6);
        Assert.Equal(0,change["copperChange"]!.GetValue<long>());
        Assert.Empty(Read(tools.Invoke("compare_travel",Args(ids[0])))["sameStops"]!.AsArray());
        Assert.False(tools.Invoke("compare_travel",Args(ids[1]))["success"]!.GetValue<bool>());
        Assert.True(JsonNode.DeepEquals(forward,Read(tools.Invoke("compare_travel",Args(ids)))));
        Assert.Empty(state.NextStepChecks);
    }

    [Fact]
    public void AnUnverifiedFloorCannotMakeASecondOrderCheaperOrFaster()
    {
        var state=AdviceTravelContinuityTests.Trip(true,(84,"Training court",.812,.66),(84,"Tower entrance",.495,.8674),
            (2339,"Enchanting tutor",.518,.485)) with { Telemetry=Trip(true).Telemetry };
        var (tools,ids)=Capture(state);
        var first=Read(tools.Invoke("compare_travel",Args(ids)));
        Assert.Equal(3,first["selected"]!["firstBlockedOrdinal"]!.GetValue<int>());
        var entrance=Assert.Single(first["stops"]!.AsArray(),s=>s!["approachCheck"]!=null)!;
        Assert.Equal(2,entrance["ordinal"]!.GetValue<int>());
        Assert.Contains("floor",entrance["approachCheck"]!.ToString());
        var second=Read(tools.Invoke("compare_travel",Args(ids[1],ids[0],ids[2])));
        var change=Assert.Single(second["sameStops"]!.AsArray())!;
        Assert.False(change["previousConnected"]!.GetValue<bool>());
        Assert.Null(change["secondsChange"]);
        Assert.Null(change["copperChange"]);
        Assert.Null(change["beforeGapOnly"]);
    }

    [Fact]
    public void SameVisitsEndingAtTheSameEntranceCanBeComparedUpToTheMissingFloor()
    {
        var state=AdviceTravelContinuityTests.Trip(true,(84,"Training court",.812,.66),(84,"Roost",.70943,.72592),
            (84,"Tower entrance",.495,.8674),(2339,"Enchanting tutor",.518,.485)) with { Telemetry=Trip(true).Telemetry };
        var (tools,ids)=Capture(state);
        Read(tools.Invoke("compare_travel",Args(ids)));
        var second=Read(tools.Invoke("compare_travel",Args(ids[1],ids[0],ids[2],ids[3])));
        var change=Assert.Single(second["sameStops"]!.AsArray())!;
        Assert.Null(change["secondsChange"]);
        Assert.Null(change["copperChange"]);
        var prefix=change["beforeGapOnly"]!;
        Assert.Equal(3,prefix["throughOrdinal"]!.GetValue<int>());
        Assert.NotEqual(0,prefix["secondsChange"]!.GetValue<double>());
        Assert.Equal(0,prefix["copperChange"]!.GetValue<long>());
    }

    [Fact]
    public void ComparisonHonorsOneBudgetAndUnquotedFlightsStayUnknown()
    {
        var state=HearthstoneNavigationTests.NativeState(1000,900);
        state.TravelKnowledge!.Fares.Clear();
        state=ResearchFixture.Ground(state with
        {
            AdviceMapPins=[new("goal",1431,"Destination","Landmark",.719,.464,"Fixture","https://example.com/inn",NextStep:true)],
            Telemetry=new("available",Now,new(){["mapId"]=1442,["x"]=.3709,["y"]=.0784})
        });
        var (tools,ids)=Capture(state);
        var answer=Read(tools.Invoke("compare_travel",Args(Assert.Single(ids))));
        Assert.Equal(100,answer["spendableCopper"]!.GetValue<int>());
        Assert.True(answer["selected"]!["hasUnknownFare"]!.GetValue<bool>());
        Assert.True(answer["stops"]![0]!["checkFare"]!.GetValue<bool>());
        var plan=LocalNavigationPlanner.Build(state,PlayerMapSnapshot.From(state,Now),Now);
        var check=TravelStepChecks.Checks(state,plan,Now)[1];
        Assert.Null(TravelStepChecks.MapTarget(state,plan,Now));
        Assert.Contains("If you use a flight master",check);
        Assert.Contains("fare",check);
        var flight=plan.Route.Legs.First(l=>l.Edge.Mode=="Flight");
        var boarded=plan with {Route=plan.Route with { Legs=[flight] }, TravelProgress=new(InTransit:true)};
        Assert.Empty(TravelStepChecks.Checks(state,boarded,Now));
        Assert.Null(answer["selected"]!["totalCopper"]);
        Assert.Contains("Flight",answer["selected"]!["modes"]!.ToJsonString());
        Assert.DoesNotContain("PersonalFlight",answer.ToJsonString());
        var free=Assert.Single(answer["alternatives"]!.AsArray(),a=>a!["variant"]!.ToString()=="KnownFree");
        Assert.Equal(0,free!["totalCopper"]!.GetValue<int>());
    }
}
