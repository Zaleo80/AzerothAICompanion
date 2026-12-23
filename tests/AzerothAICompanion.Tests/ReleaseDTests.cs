using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ReleaseDTests
{
    private static CharacterState State() => ContextMerger.Apply(null, ContextTests.Update());
    private static CharacterState Accept(CharacterState state, string id, ObjectiveCriterion criterion, ActivityPlan? plan = null)
    {
        state = PlayerObjectives.Apply(state, new("Create", "objective:"+id, new(id, Criteria:[criterion])
            { Activity = plan, ExpectedCopper = 100 }), 998);
        return PlayerObjectives.Apply(state, new("Accept","objective:"+id),999);
    }
    private static HistoricalEvent Encounter(int success, long at = 1000, string difficulty = "2")
    {
        var row = new JsonObject { ["sourceEvent"]="ENCOUNTER_END", ["encounterId"]=15, ["difficultyId"]=int.Parse(difficulty),
            ["client"]=State().Sections["client"].Data!.DeepClone(), ["success"]=success };
        return new("session-1",new(at,"encounter_result","15:"+difficulty,at,null,row));
    }
    private static CharacterState Observe(CharacterState state, long now, params HistoricalEvent[] events) =>
        PlayerObjectives.Observe(state with { History=[..state.History,..events] },events,"fixture",now);

    [Fact]
    public void EncounterRequiresExactSuccessfulEventAndKeepsOtherAmbitionsOpen()
    {
        var state=Accept(State(),"boss",new("boss","Victory","Encounter"){Target="15:2"},new(){Kind="Raid"});
        state=Accept(state,"clear",new("clear","Reward","DungeonReward"){Target="42:2"});
        state=Accept(state,"skill",new("skill","Master positioning"),new(){Kind="Mastery"});
        state.Sections["progression"]=new("partial",1000,JsonNode.Parse("""{"currentInstance":{"instanceId":42}}""")!.AsObject());
        var wrong=Encounter(1,1002);
        wrong.Event.Current!["client"]!["build"]="71140";
        state=Observe(state,1004,Encounter(0),Encounter(1,1001,"3"),wrong,Encounter(1,1003) with { SessionId="other" });
        Assert.All(state.Objectives.Items,o=>Assert.Equal(ObjectiveStatus.Active,o.Status));
        Assert.Equal(1,ActivityReview.Assess(state,1004).First().FailedAttempts);
        state=Observe(state,1005,Encounter(1,1005));
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items[0].Status);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items[1].Status);
        var reward=new JsonObject { ["sourceEvent"]="LFG_COMPLETION_REWARD",["client"]=state.Sections["client"].Data!.DeepClone(),
            ["instanceType"]="party", ["instanceId"]=42, ["difficultyId"]=2 };
        state=Observe(state,1006,new HistoricalEvent("session-1",new(1006,"dungeon_completed","42:2",1006,null,reward)));
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items[1].Status);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items[2].Status);
        Assert.Empty(state.PendingEvents);
    }

    [Fact]
    public void ResetIsAnchoredToObservationAndFirstNewEventSurvivesReopening()
    {
        var state=Accept(State(),"cycle",new("boss","Victory","Encounter"){Target="15:2"},new(){Reset="Weekly"});
        state.Sections["activities"]=new("partial",1000,new(){["weeklySeconds"]=120});
        state=Observe(state,1001,Encounter(1));
        Assert.Equal(1120,state.Objectives.Items.Single().ResetAt);
        state=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!;
        Assert.Empty(Observe(state,1119).Objectives.Items.Single().Cycles);
        state.Sections["activities"]=new("partial",1122,new(){["weeklySeconds"]=604798});
        state=Observe(state,1123,Encounter(1,1121));
        var item=state.Objectives.Items.Single();
        Assert.Equal(1000,Assert.Single(item.Cycles).CompletedAt);
        Assert.Equal(1121,item.CompletedAt);
        Assert.Equal(605920,item.ResetAt);
        Assert.Throws<ProtocolException>(()=>PlayerObjectives.ValidateDefinition(item.Definition with {RepeatHours=12}));
    }

    [Fact]
    public void UnverifiedResetDoesNotReopenAndHonorDoesNotProveMatch()
    {
        var state=Accept(State(),"honor",new("h","Earn","Honor"){Minimum=500},new(){Kind="PvP",Reset="Daily"});
        state=Accept(state,"match",new("m","Play","PvPMatch"));
        state.Sections["activities"]=new("partial",1000,new(){["honor"]=550});
        state=Observe(state,1002);
        Assert.Null(state.Objectives.Items[0].ResetAt);
        state=Observe(state,99999);
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items[0].Status);
        Assert.Equal(ObjectiveStatus.Active,state.Objectives.Items[1].Status);
        var payload=new JsonObject{["sourceEvent"]="PVP_MATCH_COMPLETE",["client"]=state.Sections["client"].Data!.DeepClone()};
        state=Observe(state,100000,new HistoricalEvent("session-1",new(2,"match_finished","pvp",100000,null,payload)));
        Assert.Equal(ObjectiveStatus.Completed,state.Objectives.Items[1].Status);
    }

    [Fact]
    public void ReadinessSeparatesPlayerFeedbackFundsLocksAndAllFiveTimeEstimates()
    {
        var state=Accept(State(),"help",new("help","Help friends"),new(){Kind="Social",LockName="Hall",Difficulty=2,
            Notes="Wait for friends",Feedback="Learning",Readiness=new(){["Knowledge"]="Needs work"},
            Minutes=new(){["Travel"]=5,["Preparation"]=5,["Activity"]=25,["Group formation"]=5,["Return"]=5}});
        state.Sections["character"].Data!["moneyCopper"]=80;
        state.Sections["activities"]=new("partial",1000,JsonNode.Parse("""
            {"locks":[{"name":"Hall","difficulty":2,"resetSeconds":120,"locked":true}]}
            """)!.AsObject());
        state=StrategicOrchestrator.Apply(state,new("SessionWindow",Amount:45,Text:"Guild run"),1000);
        var result=Assert.Single(ActivityReview.Assess(state,1000));
        Assert.Equal("Fits estimate",result.Timing);
        Assert.Equal("Shortfall",result.Finance);
        Assert.Equal(1120,result.PossibleLockUntil);
        Assert.Contains("Knowledge",result.Preparation);
        Assert.Contains("Group",result.Unconfirmed);
        Assert.Equal("Insufficient time",ActivityReview.Assess(state,1010).Single().Timing);
        Assert.Empty(ActivityReview.Locks(state,1120));
        Assert.Null(ActivityReview.Window(state with { SessionId="next" },1010));
        Assert.Null(ActivityReview.Window(state,3700));
        Assert.Contains("Wait for friends",ActivityReview.Describe(state,1010));
        Assert.Empty(state.PendingEvents);
    }

    [Fact]
    public void KnownDurationsShareTheSessionBudget()
    {
        var state=StrategicOrchestrator.Apply(State(),new("SessionWindow",Amount:3),1000);
        StrategicOpportunity Option(string id,double seconds)=>new(id,"Outdoor","Activity",[],[],[],[],[],"Outcome",seconds,null,1,1,[],[],[],
            new("Model","fixture","Forever/1.60.1/71139",1000,2000,new string('a',64)));
        Assert.Single(StrategicOpportunities.Select(state,[Option("a",120),Option("b",120)],1001));
        Assert.False(StrategicOpportunities.Rank(state,[Option("long",200)],1001).Single().Eligible);
        Assert.Empty(StrategicOpportunities.Select(state,[Option("a",120)],1100));
    }

    [Fact]
    public void OptionalCollectorKeepsLocksSeparateAndOutcomeEventsNonPriority()
    {
        var lua=AddonTests.Runtime();
        void Load(string file)=>lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector",file)));
        Load("ContextCollectors.lua");
        lua.DoString("""
            clock=1000; time=function()return clock end; UnitGUID=function() return 'activity-fixture' end
            A.collectors.client=function() return {flavor="Forever",version="1.60.1",build="71139"} end
            A.collectors.location=function() return {mapId=1,x=.2,y=.3} end
            A.Collect=function() A.sections={} end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,k,v)self[k]=v end};return rootFrame end
            UnitHonor=function() return 500 end
            C_DateAndTime={GetSecondsUntilDailyReset=function()return 100 end}
            GetNumSavedInstances=function() return 2 end
            GetSavedInstanceInfo=function(i) return "Hall",999,120,2,i==1,false,0,true end
            local d=A.collectors.activities()
            assert(d.honor==500 and d.dailySeconds==100 and d.weeklySeconds==nil and #d.locks==1)
            assert(d.locks[1].name=="Hall" and d.locks[1].resetSeconds==120)
            """);
        Load("CollectorCore.lua");
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export')
            rootFrame.OnEvent(rootFrame,'ENCOUNTER_END',15,'Boss',2,5,0)
            rootFrame.OnEvent(rootFrame,'PLAYER_DEAD');rootFrame.OnEvent(rootFrame,'PLAYER_DEAD')
            rootFrame.OnEvent(rootFrame,'PLAYER_UNGHOST');rootFrame.OnEvent(rootFrame,'PLAYER_ALIVE')
            rootFrame.OnEvent(rootFrame,'PVP_MATCH_COMPLETE',1,600)
            assert(#A.state.collectorEvents==5)
            assert(A.state.collectorEvents[2].current.success==0 and A.state.collectorEvents[2].key=="15:2")
            assert(A.state.collectorEvents[5].kind=="match_finished")
            """);
        foreach(var kind in new[]{"match_finished","player_death","player_recovery","encounter_result"})
            Assert.False(PriorityScheduling.IsPriority(kind));
    }
}
