using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class QuestLogSpaceTests
{
    private static Script Collector()
    {
        var lua=AddonTests.Runtime();
        var root=TestRepository.Root;
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(root,"addon/AzerothAICompanion_Collector/Collectors.lua")));
        lua.DoString("""
            reported=2; maximum=40
            C_QuestLog={GetNumQuestLogEntries=function() return 4,reported end,
                GetInfo=function(i) return {questID=i,title='Fixture quest',isHeader=i%2==1} end,
                GetMaxNumQuestsCanAccept=function() return maximum end,
                GetMaxNumQuests=function() error('Hidden-quest capacity must not replace standard capacity') end,
                AbandonQuest=function() error('Read-only observations must not abandon quests') end}
            """);
        return lua;
    }

    [Fact]
    public void QuestCategoryStaysWithTheQuestAfterSortingAndStopsAtRestrictedOrMissingHeaders()
    {
        Collector().DoString("""
            local restricted={}
            issecretvalue=function(value) return rawequal(value,restricted) end
            local entries={
                {questID=7,title='No heading'},
                {isHeader=true,title='First category'},
                {questID=4,title='A'}, {questID=2,title='B'},
                {isHeader=true,title=restricted}, {questID=1,title='C'},
                {isHeader=true,title='Second category'}, {questID=3,title='D'},
                false, {questID=5,title='E'},
                {isHeader=true,title=string.rep('x',161)}, {questID=6,title='F'}}
            C_QuestLog.GetNumQuestLogEntries=function() return #entries,7 end
            C_QuestLog.GetInfo=function(i) return entries[i] or nil end
            local quests=A.collectors.quests().active
            assert(#quests==7)
            assert(quests[2].logHeader=='First category' and quests[4].logHeader=='First category')
            assert(quests[3].logHeader=='Second category')
            for _,i in ipairs({1,5,6,7}) do assert(quests[i].logHeader==nil) end
            """);
    }

    [Fact]
    public void CollectorKeepsReportedCountSeparateFromHeadersAndReadsTheActualStandardLimit()
    {
        Collector().DoString("""
            local data=A.collectors.quests()
            assert(#data.active==2 and data.logSpace.reportedQuestCount==2)
            assert(data.logSpace.maximumStandardQuests==40)
            assert(data.logSpace.countSource=='C_QuestLog.GetNumQuestLogEntries:numQuests')
            assert(data.logSpace.capacitySource=='C_QuestLog.GetMaxNumQuestsCanAccept')
            reported=0;maximum=25
            data=A.collectors.quests()
            assert(data.logSpace.reportedQuestCount==0 and data.logSpace.maximumStandardQuests==25)
            reported=45;maximum=40
            data=A.collectors.quests()
            assert(data.logSpace.reportedQuestCount==45 and data.logSpace.freeSlots==nil)
            """);
    }

    [Theory]
    [InlineData("nil")]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("40.5")]
    [InlineData("5000")]
    [InlineData("math.huge")]
    [InlineData("'40'")]
    [InlineData("restricted")]
    public void InvalidOrRestrictedCapacityNeverBecomesAFallbackOrLosesQuestObservations(string expression)
    {
        var lua=Collector();
        lua.DoString("restricted={};issecretvalue=function(value) return rawequal(value,restricted) end; maximum="+expression);
        lua.DoString("""
            local data=A.collectors.quests()
            assert(#data.active==2 and data.logSpace.reportedQuestCount==2)
            assert(data.logSpace.maximumStandardQuests==nil and data.logSpace.capacitySource==nil)
            A.Json.encode(data)
            """);
    }

    [Fact]
    public void MissingOrFailedOptionalCountsRemainUnknownWhileZeroRemainsObserved()
    {
        Collector().DoString("""
            restricted={};issecretvalue=function(value) return rawequal(value,restricted) end
            reported=restricted
            local data=A.collectors.quests()
            assert(#data.active==2 and data.logSpace.reportedQuestCount==nil and data.logSpace.maximumStandardQuests==40)
            C_QuestLog.GetMaxNumQuestsCanAccept=function() error('Unavailable') end
            data=A.collectors.quests();assert(#data.active==2 and data.logSpace==nil)
            C_QuestLog.GetMaxNumQuestsCanAccept=nil;reported=nil
            data=A.collectors.quests();assert(#data.active==2 and data.logSpace==nil)
            reported=0
            data=A.collectors.quests();assert(data.logSpace.reportedQuestCount==0 and data.logSpace.maximumStandardQuests==nil)
            """);
    }

    [Theory]
    [InlineData(29,40)]
    [InlineData(21,25)]
    [InlineData(34,40)]
    [InlineData(40,40)]
    [InlineData(45,40)]
    [InlineData(null,null)]
    public async Task OriginalSpaceEvidenceReachesFullAndIncrementalAssessmentsWithoutInventingFreeSlots(int? count,int? capacity)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        var space=new JsonObject();
        if(count is not null)space["reportedQuestCount"]=count.Value;
        if(capacity is not null)space["maximumStandardQuests"]=capacity.Value;
        state.Sections["quests"]=new("partial",980,new()
        {
            ["active"]=new JsonArray(new JsonObject{["id"]=101,["title"]="Retained story"}),
            ["logSpace"]=space.Count==0?null:space
        });
        var original=JsonSerializer.Serialize(state,Protocol.Json);
        var rpc=new ChatGptAdvisorTests.FakeRpc();var advisor=new ChatGptAdvisor(rpc,"fixture","fixture");
        var result=await advisor.RecommendAsync(state,ContextTests.Update(),default);
        var delta=ContextTests.Update("delta",1,2,"unchanged-quests") with {Sections=new()};
        var changed=ContextMerger.Apply(state with {ProviderResponseId=result.ProviderResponseId,RequestsSinceRefresh=1},delta);
        await advisor.RecommendAsync(changed,delta,default);
        if (EngineFixture.Official)
        {
            var instructions=Assert.Single(rpc.Calls,call=>call.Method=="thread/start").Parameters["baseInstructions"]!.GetValue<string>();
            Assert.Contains("a partial active list is not the whole log",instructions);
            Assert.Contains("Check quest space silently. Omit occupancy totals.",instructions);
            Assert.Contains("the action needed to make room and the pickup it enables",instructions);
            Assert.Contains("log pressure or a count change adds no AI trigger",instructions);
            Assert.Contains("make room for the selected dungeon quest bundle",instructions);
        }
        var turns=rpc.Calls.Where(call=>call.Method=="turn/start").ToList();Assert.Equal(2,turns.Count);
        foreach(var turn in turns)
        {
            var input=JsonNode.Parse(turn.Parameters["input"]![0]!["text"]!.GetValue<string>())!;
            if (EngineFixture.Official)
            {
                var policy=input["journeyPlanningPolicy"]!.GetValue<string>();
                Assert.Contains("Balance quest log space against weighted goals, pace and travel",policy);
                Assert.Contains("delay lower-priority pickups",policy);
            }
            var planning=input["questPlanning"]!;
            Assert.Equal(980,planning["observedAt"]!.GetValue<long>());
            Assert.Equal("partial",planning["status"]!.GetValue<string>());
            Assert.Equal(count,planning["logSpace"]?["reportedQuestCount"]?.GetValue<int>());
            Assert.Equal(capacity,planning["logSpace"]?["maximumStandardQuests"]?.GetValue<int>());
            Assert.Null(planning["logSpace"]?["freeSlots"]);
        }
        var deltaInput=JsonNode.Parse(turns[1].Parameters["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Null(deltaInput["sections"]!["quests"]);
        Assert.Equal(original,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.Empty(state.History);Assert.Empty(state.AutomaticAttempts);Assert.Null(result.Memory);
    }

    [Fact]
    public void CapacityBookkeepingDoesNotInvalidateAnAcceptedJourneyButQuestChangesStillDo()
    {
        var before=new ObservedSection("available",1000,JsonNode.Parse("""
            {"active":[{"id":101,"title":"Retained story"}]}
            """)!.AsObject());
        var data=(JsonObject)before.Data!.DeepClone();
        data["logSpace"]=new JsonObject{["reportedQuestCount"]=29,["maximumStandardQuests"]=40};
        var after=before with {ObservedAt=1001,Data=data};
        Assert.True(ObservationComparison.NavigationQuestsEquivalent(before,after));
        Assert.True(ObservationComparison.AdviceQuestsEquivalent(before,after));
        Assert.False(ObservationComparison.Equivalent("quests",before,after));
        var state=ContextMerger.Apply(null,ContextTests.Update());
        state=state with {AssessedSections=new(state.Sections){["quests"]=before}};
        state.Sections["quests"]=after;
        Assert.False(BriefingPresentation.From(state.Advice,state).AwaitingAssessment);
        after.Data!["active"]![0]!["id"]=202;
        Assert.False(ObservationComparison.NavigationQuestsEquivalent(before,after));
        Assert.False(ObservationComparison.AdviceQuestsEquivalent(before,after));
        Assert.True(BriefingPresentation.From(state.Advice,state).AwaitingAssessment);
    }
}
