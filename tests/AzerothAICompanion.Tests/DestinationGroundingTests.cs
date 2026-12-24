using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class DestinationGroundingTests
{
    private const string Source="https://example.com/current-clue";
    private static ProgressionItinerary Itinerary()=>new([
        new("clue",1,"Visit the selected clue.",[],true,["selected-clue"],[],"",[])]);
    private static string Response(double x=.494,double y=.129,bool includePin=true)
    {
        var itinerary=Itinerary();
        var pin=new JsonObject
        {
            ["key"]="selected-clue",["mapId"]=1432,["name"]="Fixture clue",["category"]="Landmark",
            ["x"]=x,["y"]=y,["sourceUrl"]=Source,["nextStep"]=true
        };
        return new JsonObject
        {
            ["text"]="The clue remains next.",["nextSteps"]=itinerary.Text,
            ["questAdvice"]="",["professionAdvice"]="",["gearAdvice"]="",
            ["itinerary"]=JsonSerializer.SerializeToNode(itinerary.Actions,Protocol.Json),
            ["replaceMapPins"]=true,["mapPins"]=includePin?new JsonArray(pin):new JsonArray(),
            ["sources"]=new JsonArray(new JsonObject{["title"]="Fixture source",["url"]=Source})
        }.ToJsonString();
    }

    [Theory]
    [InlineData(true,49.4,12.9)]
    [InlineData(false,.494,.129)]
    public async Task RejectedSelectedPinsCannotSilentlyPublishAnUnmappedItinerary(bool searched,double x,double y)
    {
        var update=ContextTests.Update();var state=ContextMerger.Apply(null,update);
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var rpc=new ChatGptAdvisorTests.FakeRpc{WebSearch=searched,Response=Response(x,y)};
        var error=await Assert.ThrowsAsync<RecommendationRejectedException>(()=>
            new ChatGptAdvisor(rpc,"fixture","fixture",clock:new ResearchFixture.Clock(1001)).RecommendAsync(state,update,default));
        Assert.Contains(searched ? "current-client sourced map pins" : "matching research evidence",error.Message);
        Assert.Single(rpc.Calls,call=>call.Method=="turn/start");
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }

    [Fact]
    public async Task NormalizedResearchedCoordinatesBindTheSameTextAndMapWithoutAnotherRequest()
    {
        var update=ContextTests.Update();var state=ContextMerger.Apply(null,update);
        var rpc=new ChatGptAdvisorTests.FakeRpc{WebSearch=true,Response=Response()};
        var result=await new ChatGptAdvisor(rpc,"fixture","fixture",clock:new ResearchFixture.Clock(1001)).RecommendAsync(state,update,default);
        var pin=Assert.Single(result.MapPins!);
        Assert.Equal(.494,pin.X);Assert.Equal(.129,pin.Y);
        var accepted=state with{Advice=result.Advice!,AdviceMapPins=result.MapPins!,Research=ResearchMapPins.FromAnswer(state,result,1001)};
        var destination=Assert.Single(LocalNavigationPlanner.Destinations(accepted,1001));
        Assert.Equal(pin.MapId,destination.MapId);Assert.Equal(pin.X,destination.Position.X);Assert.Equal(pin.Y,destination.Position.Y);
        Assert.Equal(NavigationMapScope.CrossMap,NavigationScope.For(accepted,1001,1442));
        var request=rpc.Calls.Single(call=>call.Method=="turn/start").Parameters;
        var properties=request["outputSchema"]!["properties"]!["mapPins"]!["items"]!["properties"]!;
        foreach(var coordinates in new[]{properties,properties["shapePoints"]!["items"]!["properties"]!})
            foreach(var axis in new[]{"x","y"})
            {
                Assert.Equal(0,coordinates[axis]!["minimum"]!.GetValue<int>());
                Assert.Equal(1,coordinates[axis]!["maximum"]!.GetValue<int>());
            }
        if (EngineFixture.Official)
        {
            Assert.Contains("49.4%, 12.9%",rpc.Calls.Single(call=>call.Method=="thread/start").Parameters["baseInstructions"]!.GetValue<string>());
        }
        Assert.Single(rpc.Calls,call=>call.Method=="turn/start");
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("expired")]
    [InlineData("other-build")]
    [InlineData("other-character")]
    public async Task CachedBindingReusePreservesOriginalEvidenceAndRejectsInapplicableReferences(string evidence)
    {
        var update=ContextTests.Update();var state=ContextMerger.Apply(null,update);
        var pin=new MapPoi("cached",1432,"Fixture clue","Landmark",.494,.129,"Fixture",Source,NextStep:true){ItineraryKey="selected-clue"};
        var entry=new ResearchKnowledge(SqliteKnowledgeStore.ClientKey(state)!,900,2000,pin,OwnerCharacterId:state.CharacterId);
        entry=evidence switch
        {
            "expired"=>entry with{ExpiresAt=1001},
            "other-build"=>entry with{ClientKey="Forever/other/build"},
            "other-character"=>entry with{OwnerCharacterId="Player-other"},
            _=>entry
        };
        state=state with{Research=[entry]};
        var cached = JsonNode.Parse(Response(includePin:false))!;
        cached["researchCheck"] = "Cached";
        var rpc=new ChatGptAdvisorTests.FakeRpc{Response=cached.ToJsonString()};
        var advisor=new ChatGptAdvisor(rpc,"fixture","fixture",clock:new ResearchFixture.Clock(1001));
        if(evidence!="valid")
            await Assert.ThrowsAsync<RecommendationRejectedException>(()=>advisor.RecommendAsync(state,update,default));
        else
        {
            var answer=await advisor.RecommendAsync(state,update,default);
            Assert.False(answer.WebResearchPerformed);Assert.Empty(answer.MapPins!);
            var accepted=state with{Advice=answer.Advice!};
            Assert.Single(LocalNavigationPlanner.Destinations(accepted,1001));
            Assert.Same(entry,Assert.Single(accepted.Research));Assert.Equal(900,entry.ResearchedAt);Assert.Equal(2000,entry.ExpiresAt);
        }
        Assert.Single(rpc.Calls,call=>call.Method=="turn/start");
    }

    [Fact]
    public async Task ChangedClientStartsAFreshResearchThreadInsteadOfReusingPreviousBuildConversation()
    {
        var rpc=new ChatGptAdvisorTests.FakeRpc();var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var update=ContextTests.Update();var state=ContextMerger.Apply(null,update);
        var first=await advisor.RecommendAsync(state,update,default);
        var client=state.Sections["client"] with{Data=state.Sections["client"].Data!.DeepClone().AsObject()};
        client.Data!["build"]="different-build";
        var delta=ContextTests.Update("delta",1,2,"client-change") with{Sections=new(){["client"]=client}};
        state=ContextMerger.Apply(state with{ProviderResponseId=first.ProviderResponseId,RequestsSinceRefresh=1},delta);
        var second=await advisor.RecommendAsync(state,delta,default);
        Assert.True(second.ContextRebuilt);Assert.NotEqual(first.ProviderResponseId,second.ProviderResponseId);
        Assert.Equal(2,rpc.Calls.Count(call=>call.Method=="thread/start"));
        Assert.Empty(state.AutomaticAttempts);
    }
}
