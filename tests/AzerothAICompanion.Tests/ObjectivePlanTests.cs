using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ObjectivePlanTests
{
    private static CharacterState State() => ResearchFixture.Ground(new() {CharacterId="Player-test",Sections=new()
    {
        ["character"]=new("available",1000,new(){["level"]=15}),
        ["zone"]=new("available",1000,new(){["mapId"]=1432}),
        ["quests"]=new("available",1000,JsonNode.Parse("""
        {"active":[{"id":1,"title":"Nearby","level":15,"requiresGroup":false},
          {"id":2,"title":"Next","level":16,"requiresGroup":false},
          {"id":3,"title":"Dangerous","level":19,"requiresGroup":false},
          {"id":4,"title":"Dungeon","level":15,"requiresGroup":true}]}
        """)!.AsObject())
    },AdviceMapPins=[new("p1",1432,"Nearby","Quest",.4,.5,"Researched source",QuestId:1),
        new("p2",1432,"Next","Quest",.6,.5,"Researched source",QuestId:2)]});

    [Fact]
    public void RaisingTheLimitExpandsEligibleNumberedActionsWithoutCountingItemRequirements()
    {
        var state = State() with { Preferences = new(MaximumNextSteps: 5) };
        var active = state.Sections["quests"].Data!["active"]!.AsArray();
        active[0]!["objectives"] = new JsonArray(new JsonObject { ["type"] = "item" });
        for (var id = 5; id <= 10; id++)
            active.Add(new JsonObject { ["id"] = id, ["title"] = "Delivery " + id, ["readyToTurnIn"] = true });
        state = ObjectivePlanner.Refresh(state, 1001);
        Assert.Equal(5, NextStepChecklist.Current(state, 1001).Count);
        state = ObjectivePlanner.Refresh(state with { Preferences = new(MaximumNextSteps: 7) }, 1002);
        var checks = NextStepChecklist.Current(state, 1002);
        Assert.Equal(7, checks.Count);
        Assert.DoesNotContain(checks, c => c.Requirements.Any(r => r.QuestId == 1));
        Assert.Contains(state.Plan.Steps, step => step.QuestId == 1);
    }

    [Fact]
    public void PlanPersistsFocusExcludesHardSoloObjectivesAndAdvancesOnlyToSourcedTurnIn()
    {
        var state=ObjectivePlanner.Refresh(State(),1001);
        Assert.Equal(new[]{1,2},state.Plan.Steps.Select(s=>s.QuestId));
        Assert.Equal("p1",state.Plan.Steps[0].PinId);
        state=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!;
        state.Sections["quests"].Data!["active"]![0]!["complete"]=true;
        state=ObjectivePlanner.Refresh(state,1002);
        var pending=Assert.Single(state.Plan.Steps,step=>step.QuestId==1);
        Assert.Equal("TurnIn",pending.Phase); Assert.Null(pending.PinId);
        state=state with{AdviceMapPins=[..state.AdviceMapPins,new("return",1432,"Return","Quest",.2,.5,"Source",QuestId:1,QuestPhase:"TurnIn")]};
        state=ObjectivePlanner.Refresh(ResearchFixture.Ground(state),1003);
        Assert.Equal("return",state.Plan.Steps.Single(step=>step.QuestId==1).PinId);
        state.Sections["quests"].Data!["active"]!.AsArray().RemoveAt(0);
        state=ObjectivePlanner.Refresh(state,1004); Assert.Equal(2,Assert.Single(state.Plan.Steps).QuestId);
        Assert.Equal("Objective",state.Plan.Steps[0].Phase);
    }

    [Fact]
    public void MissingQuestSectionPreservesUncertaintyAndPositionDoesNotChangePlan()
    {
        var state=ObjectivePlanner.Refresh(State(),1001);
        var plan=state.Plan;
        state=state with{Telemetry=new("available",1002,new(){["x"]=.9,["y"]=.2,["facing"]=3})};
        Assert.Equal(plan,ObjectivePlanner.Refresh(state,1002).Plan);
        state.Sections["quests"]=new("unavailable",1003,null);
        Assert.Equal(plan,ObjectivePlanner.Refresh(state,1003).Plan);
    }

    [Fact]
    public void LocalWorkPrecedesRemoteTurnInUnlessTheProviderSelectsAnotherOrder()
    {
        var state = State();
        state.Sections["quests"].Data!["active"]!.AsArray().Add(new JsonObject
            { ["id"] = 5, ["title"] = "Ready Delivery", ["readyToTurnIn"] = true });
        state = state with { AdviceMapPins = [..state.AdviceMapPins,
            new("return", 1455, "Delivery", "Quest", .2, .5, "Source", QuestId: 5, QuestPhase: "TurnIn")] };
        state = ObjectivePlanner.Refresh(ResearchFixture.Ground(state with { PreferredObjectiveOrder = [1, 5, 2] }), 1001);
        Assert.Equal(new[] { 1, 5, 2 }, state.Plan.Steps.Select(step => step.QuestId));
        state = ObjectivePlanner.Refresh(state with { PreferredObjectiveOrder = [] }, 1002);
        Assert.Equal(new[] { 1, 2, 5 }, state.Plan.Steps.Select(step => step.QuestId));
        state = ObjectivePlanner.Refresh(state with { PreferredObjectiveOrder = [1, 2, 5] }, 1003);
        Assert.Equal(new[] { 1, 2, 5 }, state.Plan.Steps.Select(step => step.QuestId));
    }

    [Fact]
    public void SameMapCircuitBeatsIsolatedReadyStopAndOmitsPlayerCoordinates()
    {
        var state=State();
        state.Sections["quests"].Data!["active"]!.AsArray().Add(new JsonObject
            { ["id"]=5, ["title"]="Delivery", ["readyToTurnIn"]=true });
        state=ResearchFixture.Ground(state with { AdviceMapPins=[
            state.AdviceMapPins[0], state.AdviceMapPins[1] with { X=.43 },
            new("far",1432,"Delivery","Quest",.88,.8,"Source",QuestId:5,QuestPhase:"TurnIn"),
            new("wrong",1432,"Old objective","Quest",.41,.5,"Source",QuestId:5)] });
        state=ObjectivePlanner.Refresh(state,1001);
        Assert.Equal(new[]{1,2,5},state.Plan.Steps.Select(step=>step.QuestId));
        string Summary(CharacterState input)=>JsonSerializer.Serialize(QuestAreas.Context(input,1001),Protocol.Json);
        var summary=Summary(state);
        Assert.Contains("\"questIds\":[1,2]",summary);
        Assert.Contains("\"questIds\":[5]",summary);
        Assert.DoesNotContain("0.43",summary);
        Assert.Equal(summary,Summary(state with {Telemetry=new("available",1002,
            new(){["mapId"]=1432,["x"]=.88,["y"]=.8})}));
        Assert.Empty(JsonSerializer.SerializeToNode(QuestAreas.Context(state,1001+8*86400),Protocol.Json)!["groups"]!.AsArray());
    }

    [Fact]
    public void ProximityCannotChainAcrossAnEntireMapOrBetweenMaps()
    {
        var pin=State().AdviceMapPins[0];
        var groups=QuestAreas.Group([pin,pin with {X=.45},pin with {X=.50},pin with {MapId=99}]);
        Assert.Equal(new[]{1,1,2},groups.Select(group=>group.Count).Order());
    }

    [Fact]
    public void SelectedLowLevelStoryAndPrerequisiteStagesPersistWhileTheFutureGroupStageWaits()
    {
        var state=State();
        state.Sections["character"].Data!["level"]=20;
        var active=state.Sections["quests"].Data!["active"]!.AsArray();
        active[0]!["level"]=5; active[0]!["title"]="Early Chapter";
        active[1]!["level"]=8; active[1]!["title"]="Follow-up Chapter";
        active[2]!["level"]=24;
        active[3]!["level"]=22; active[3]!["title"]="Later Group Finale";
        active.Add(new JsonObject{["id"]=5,["title"]="Level-appropriate Work",["level"]=20,["requiresGroup"]=false});
        state=ObjectivePlanner.ApplySelection(state,new("Preparation reviewed",[],"fake",
            Advice:new(Quests:"The early chapters carry the story and prepare the chosen milestone."),PlannedQuestIds:[1,2]));
        state=ObjectivePlanner.Refresh(state,1001);
        Assert.Equal(new[]{1,2,5},state.Plan.Steps.Select(step=>step.QuestId));
        Assert.Equal(QuestDifficulty.Band.Easy,QuestDifficulty.Assess(state.AdviceMapPins[0],state).Difficulty);
        Assert.DoesNotContain(state.Plan.Steps,step=>step.QuestId==4);
        state=JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state,Protocol.Json),Protocol.Json)!;
        state.Sections["quests"].Data!["active"]!.AsArray().RemoveAt(0);
        state=state with {History=[new("fixture",new(1,"quest_turned_in","1",1002))]};
        state=ObjectivePlanner.Refresh(state,1002);
        Assert.Equal(new[]{2,5},state.Plan.Steps.Select(step=>step.QuestId));
        Assert.DoesNotContain(state.Plan.Steps,step=>step.QuestId==4);
    }

    [Fact]
    public async Task OpportunisticObjectivesSurviveRestartAndImportWithoutBecomingRequiredSteps()
    {
        var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-objective-roles-"+Guid.NewGuid());
        try
        {
            var state=State() with {PreferredObjectiveOrder=[1,2]};
            state.Sections["client"]=ContextTests.Update().Sections["client"];
            var store=new SqliteCharacterStore(directory);
            await store.SaveAsync(state,default);
            var advisor=new RoleAdvisor();
            var engine=new ObservationEngine(store,advisor,TimeProvider.System);
            await engine.AskAsync(state.CharacterId,"Review my current priorities",null,false,default);
            var restartedStore=new SqliteCharacterStore(directory);
            var restored=(await restartedStore.LoadAsync(state.CharacterId,default))!;
            Assert.Equal(new[]{1},restored.PreferredObjectiveOrder);
            Assert.Equal(new[]{2},restored.OpportunisticQuestIds);
            Assert.Equal(1,Assert.Single(restored.Plan.Steps).QuestId);
            Assert.Contains("Opportunistic supplies",restored.Advice.Professions);
            // Readiness changes evidence, not the retained role of a companion objective.
            restored.Sections["quests"].Data!["active"]![1]!["readyToTurnIn"]=true;
            var imported=await new ObservationEngine(restartedStore,advisor,TimeProvider.System).ImportAsync(
                new(2,state.CharacterId,"session","updated",1002,restored.Sections,[],
                    new("available",1002,new(){["mapId"]=1432,["x"]=.9,["y"]=.1}),false),default);
            Assert.Equal(1,Assert.Single(imported.Plan.Steps).QuestId);
            Assert.Equal(1,advisor.Calls);
            Assert.Equal(new[]{2},imported.OpportunisticQuestIds);
            Assert.Equal(4,imported.Sections["quests"].Data!["active"]!.AsArray().Count);
            // A changed focus can promote any eligible objective through the same general mechanism.
            advisor.Primary=[2]; advisor.Opportunities=[1];
            await engine.AskAsync(state.CharacterId,"Focus on my other goal",null,false,default);
            restored=(await store.LoadAsync(state.CharacterId,default))!;
            Assert.Equal(2,Assert.Single(restored.Plan.Steps).QuestId);
            Assert.Equal(new[]{1},restored.OpportunisticQuestIds);
            // An explicit empty primary selection must also remove the old preferred order.
            advisor.Primary=[]; advisor.Opportunities=[1,2];
            await engine.AskAsync(state.CharacterId,"Keep both goals opportunistic",null,false,default);
            restored=(await store.LoadAsync(state.CharacterId,default))!;
            Assert.Empty(restored.PreferredObjectiveOrder);
            Assert.Empty(restored.Plan.Steps);
        }
        finally { if(Directory.Exists(directory)) Directory.Delete(directory,true); }
    }

    [Theory]
    [InlineData(1,2)]
    [InlineData(2,1)]
    public void TheSameQuestsCanHaveEitherRoleAndUnrelatedChatCannotChangeThoseRoles(int primary,int opportunity)
    {
        var state=ObjectivePlanner.ApplySelection(State(),new("Reviewed",[],"fake",
            Advice:new(NextSteps:"1. Pursue the chosen objective."),PlannedQuestIds:[primary],OpportunisticQuestIds:[opportunity]));
        state=ObjectivePlanner.Refresh(state,1001);
        Assert.Equal(primary,Assert.Single(state.Plan.Steps).QuestId);
        var unrelated=new Recommendation("Hello",[],"fake",Advice:new(),PlannedQuestIds:[],OpportunisticQuestIds:[]);
        var unchanged=ObjectivePlanner.ApplySelection(state,unrelated);
        Assert.Equal(state.PreferredObjectiveOrder,unchanged.PreferredObjectiveOrder);
        Assert.Equal(state.OpportunisticQuestIds,unchanged.OpportunisticQuestIds);
    }

    private sealed class RoleAdvisor : IAdvisor
    {
        public int Calls {get;private set;}
        public List<int> Primary {get;set;}=[1];
        public List<int> Opportunities {get;set;}=[2];
        public Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new Recommendation("Priorities reviewed",[],"fake",
                Advice:new(Professions:"Opportunistic supplies remain useful along the chosen journey.",NextSteps:"1. Pursue the chosen objective."),
                PlannedQuestIds:Primary,OpportunisticQuestIds:Opportunities));
        }
    }

    [Theory]
    [InlineData(false,true,false)]
    [InlineData(true,false,false)]
    [InlineData(true,true,true)]
    public void AbandonmentSelectionNeedsObservedResearchAndCitationsWithoutChangingObservedQuestState(bool searched,bool cited,bool accepted)
    {
        var state=State();
        state.Sections["character"].Data!["level"]=25;
        var answer=new Recommendation("Review complete",cited ? [new("Quest reference","https://example.com/quest-chain")] : [],"fake",
            WebResearchPerformed:searched,Advice:new(Quests:"Consider abandoning Next after reviewing its remaining value."),
            PlannedQuestIds:[1],OpportunisticQuestIds:[],AbandonQuestIds:[2]);
        state=ObjectivePlanner.Refresh(ObjectivePlanner.ApplySelection(state,answer),1001);
        Assert.Equal(accepted,state.SuggestedAbandonQuestIds.Contains(2));
        Assert.Equal(!accepted,state.Plan.Steps.Any(step=>step.QuestId==2));
        Assert.Equal(4,state.Sections["quests"].Data!["active"]!.AsArray().Count);
        Assert.Empty(state.History);
        Assert.Null(state.Sections.GetValueOrDefault("completedQuests"));
    }

    [Fact]
    public void AbandonmentCannotSilentlyHideAQuestWithoutVisibleQuestAdvice()
    {
        var state=State();
        var answer=new Recommendation("Reviewed",[new("Quest reference","https://example.com/quest-chain")],"fake",
            WebResearchPerformed:true,Advice:new(Gear:"Keep your current equipment."),AbandonQuestIds:[2]);
        var result=ObjectivePlanner.ApplySelection(state,answer);
        Assert.Empty(result.SuggestedAbandonQuestIds);
    }

    [Fact]
    public async Task SuggestedAbandonmentSurvivesRestartUntilObservedRemovalAndDoesNotBlacklistReacceptedQuests()
    {
        var directory=Path.Combine(Path.GetTempPath(),"AzerothAICompanion-quest-cleanup-"+Guid.NewGuid());
        try
        {
            var state=State(); state.Sections["client"]=ContextTests.Update().Sections["client"];
            state=ObjectivePlanner.Refresh(ObjectivePlanner.ApplySelection(state,new("Reviewed",
                [new("Quest reference","https://example.com/quest-chain")],"fake",WebResearchPerformed:true,
                Advice:new(Quests:"Consider abandoning Next; retain Nearby for the chosen milestone."),
                PlannedQuestIds:[1],OpportunisticQuestIds:[],AbandonQuestIds:[2])),1001);
            var store=new SqliteCharacterStore(directory); await store.SaveAsync(state,default);
            var restored=(await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId,default))!;
            Assert.Equal(new[]{2},restored.SuggestedAbandonQuestIds);
            Assert.Equal(1,Assert.Single(restored.Plan.Steps).QuestId);
            var retainedQuest=restored.Sections["quests"].Data!["active"]![1]!.DeepClone();
            restored.Sections["quests"].Data!["active"]!.AsArray().RemoveAt(1);
            restored.Sections["quests"]=restored.Sections["quests"] with {Status="partial"};
            Assert.Equal(new[]{2},ObjectivePlanner.Refresh(restored,1002).SuggestedAbandonQuestIds);
            restored.Sections["quests"]=restored.Sections["quests"] with {Status="available"};
            var advisor=new RoleAdvisor();
            var engine=new ObservationEngine(store,advisor,TimeProvider.System);
            var removed=await engine.ImportAsync(new(2,state.CharacterId,"fixture","removed",1002,restored.Sections,
                [new(1,"quest_removed","2",1002)],null,false),default);
            Assert.Empty(removed.SuggestedAbandonQuestIds);
            Assert.DoesNotContain(removed.History,entry=>entry.Event.Kind=="quest_turned_in");
            Assert.Equal(0,advisor.Calls);
            removed.Sections["quests"].Data!["active"]!.AsArray().Add(retainedQuest);
            var accepted=await engine.ImportAsync(new(2,state.CharacterId,"fixture","accepted",1003,removed.Sections,
                [new(2,"quest_accepted","2",1003)],null,false),default);
            Assert.Empty(accepted.SuggestedAbandonQuestIds);
            Assert.Contains(accepted.Plan.Steps,step=>step.QuestId==2);
            Assert.Equal(0,advisor.Calls);
        }
        finally { if(Directory.Exists(directory)) Directory.Delete(directory,true); }
    }

    [Fact]
    public void KeepingOrDeferringAQuestWinsOverContradictoryAbandonmentAndChatCannotClearSuggestions()
    {
        var state=State() with {SuggestedAbandonQuestIds=[2]};
        var unrelated=new Recommendation("Hello",[],"fake",Advice:new(),AbandonQuestIds:[]);
        Assert.Equal(new[]{2},ObjectivePlanner.ApplySelection(state,unrelated).SuggestedAbandonQuestIds);
        var update=new Recommendation("Reviewed",[new("Quest reference","https://example.com/quest-chain")],"fake",
            WebResearchPerformed:true,Advice:new(Quests:"Keep the selected story and profession goals."),
            PlannedQuestIds:[1],OpportunisticQuestIds:[2],AbandonQuestIds:[1,2]);
        var kept=ObjectivePlanner.ApplySelection(state,update);
        Assert.Empty(kept.SuggestedAbandonQuestIds);
        Assert.Equal(new[]{1},kept.PreferredObjectiveOrder);
        Assert.Equal(new[]{2},kept.OpportunisticQuestIds);
        var cleared=ObjectivePlanner.ApplySelection(state,new("Reviewed",[],"fake",
            Advice:new(Quests:"Retain the quest for the revised goal."),AbandonQuestIds:[]));
        Assert.Empty(cleared.SuggestedAbandonQuestIds);
        Assert.Empty(JsonSerializer.Deserialize<CharacterState>("{}",Protocol.Json)!.SuggestedAbandonQuestIds);
    }

    [Fact]
    public void GroupPreferenceIncludesSuitableGroupPreparationButNeverHighLevelCombat()
    {
        var state=ObjectivePlanner.Refresh(State() with{Preferences=new(GroupRole:"Healer",GroupMode:"Group")},1001);
        Assert.Contains(state.Plan.Steps,s=>s.QuestId==4 && s.Action.StartsWith("Prepare a group"));
        Assert.DoesNotContain(state.Plan.Steps,s=>s.QuestId==3);
        state=ObjectivePlanner.Refresh(state with{Preferences=new(GroupMode:"Solo")},1002);
        Assert.DoesNotContain(state.Plan.Steps,s=>s.QuestId==4);
        state=ObjectivePlanner.Refresh(State() with{PreferredObjectiveOrder=[4]},1003);
        Assert.Equal(4,state.Plan.Steps[0].QuestId);
        Assert.StartsWith("Prepare a group",state.Plan.Steps[0].Action);
    }
}
