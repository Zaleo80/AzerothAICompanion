using AzerothAICompanion.Core;
using System.Text.Json;
namespace AzerothAICompanion.Tests;

public sealed class NextStepChecklistTests
{
    [Fact]
    public void LocalPlanReplacementRecordsRemovedTurnInAndOnlyCarriesUnchangedPhases()
    {
        ObjectiveStep Step(int id, string phase) => new(id, "Quest " + id, phase, null, null, "Action " + id, "", []);
        var state = new CharacterState { CharacterId = "fixture",
            Plan = new([Step(1, "TurnIn"), Step(2, "Objective"), Step(3, "TurnIn")], 100) };
        var checks = NextStepChecklist.Current(state, 101);
        state = NextStepChecklist.Set(state, checks[1].Key, true, 102);
        state = NextStepChecklist.Set(state, checks[2].Key, true, 103);
        state = state with { History = [new("fixture", new(1, "quest_turned_in", "1", 104))] };
        var updated = state with { Plan = new([Step(3, "TurnIn"), Step(2, "TurnIn")], 105) };
        var saved = NextStepChecklist.Refresh(NextStepChecklist.ReplaceLocalPlan(state, updated, 105), 105);
        Assert.Equal("Observed", saved.NextStepChecks.Single(c => c.Key == checks[0].Key).CompletionSource);
        var current = NextStepChecklist.Current(saved, 106);
        Assert.Equal("Manual", current[0].CompletionSource);
        Assert.Null(current[1].CompletedAt);
        Assert.Throws<ProtocolException>(() => NextStepChecklist.Set(saved, checks[0].Key, true, 106));
    }

    [Fact]
    public void RetainedChecksRebindAllQuestInteractionsAndConditionalPickupWithoutConjunctionVeto()
    {
        var state=State() with {Advice=new(NextSteps:"1. Search for [Fixture Quest](https://example.com/guide); watch your breath and nearby enemies.\n"
            +"2. Give the find to [First Keeper](https://example.com/guide) and turn in [Other Quest](https://example.com/guide) to [Second Keeper](https://example.com/guide). Accept [Followup Quest] if offered.\n"
            +"3. Find a party, then enter together.")};
        var actions=MainAdvice.Actions(state.Advice.NextSteps);
        state=state with {NextStepChecks=[new(NextStepChecklist.Key(state,1,actions[0].Text),1,actions[0].Text,100,[new(42,"Objective")],true),
            new(NextStepChecklist.Key(state,2,actions[1].Text),2,actions[1].Text,100,[new(43,"TurnIn")],true)],
            AssessedSections=new(){["quests"]=new("available",100,System.Text.Json.Nodes.JsonNode.Parse("""
                {"active":[{"id":42,"title":"Fixture Quest"},{"id":43,"title":"Other Quest"}]}
                """)!.AsObject())},
            AdviceMapPins=[new("first",1433,"First Keeper","Quest",.2,.3,"Fixture",QuestId:42,QuestPhase:"TurnIn",NextStep:true),
                new("second",1433,"Second Keeper","Quest",.3,.4,"Fixture",QuestId:43,QuestPhase:"TurnIn",NextStep:true)],
            Sections=new(){["quests"]=new("available",110,System.Text.Json.Nodes.JsonNode.Parse("""
                {"active":[{"id":42,"title":"Fixture Quest","complete":true},{"id":43,"title":"Other Quest","complete":true}]}
                """)!.AsObject())}};
        var first=NextStepChecklist.Refresh(state,111);
        Assert.Equal("Observed",first.NextStepChecks[0].CompletionSource);
        Assert.Null(first.NextStepChecks[1].CompletedAt); // Ready quests are not turn-ins; the conditional pickup is unresolved.
        state=first with {History=[new("fixture",new(1,"quest_turned_in","43",112),112),
            new("fixture",new(2,"quest_turned_in","42",113),113),new("fixture",new(3,"quest_accepted","44",114),114)],
            Sections=new(){["quests"]=new("available",115,System.Text.Json.Nodes.JsonNode.Parse("""
                {"active":[{"id":44,"title":"Followup Quest","complete":false}]}
                """)!.AsObject())}};
        var result=NextStepChecklist.Refresh(state,116);
        Assert.Equal("Observed",result.NextStepChecks[1].CompletionSource);
        Assert.Equal(new[]{new StepQuestRequirement(43,"TurnIn"),new(42,"TurnIn"),new(44,"Pickup")},result.NextStepChecks[1].Requirements);
        Assert.Equal(100,result.NextStepChecks[1].CreatedAt);
        Assert.Null(result.NextStepChecks[2].CompletedAt);
        var manual=NextStepChecklist.Set(result,result.NextStepChecks[2].Key,true,117);
        Assert.Equal("Manual",manual.NextStepChecks[2].CompletionSource);
        Assert.Equal(state.History,manual.History);Assert.Equal(state.Sections,manual.Sections);
    }

    [Fact]
    public void LateStructuredStopsRepairEarlyEmptyChecksWithoutResettingTheirEvidenceDate()
    {
        var state=NextStepChecklist.Refresh(State(),100);
        Assert.True(state.NextStepChecks[0].ManualOnly);
        state=state with {NavigationNetwork=new(LocalTerrain.Client,100,1000,[],[],[new(1,"fixture",42,"TurnIn")],[],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps)),
            History=[new("fixture",new(1,"quest_turned_in","42",101),101)]};
        var result=NextStepChecklist.Refresh(state,102);
        Assert.Equal("Observed",result.NextStepChecks[0].CompletionSource);
        Assert.Equal(100,result.NextStepChecks[0].CreatedAt);
    }

    [Fact]
    public void ExplicitCriteriaAutoConfirmQuestStepsButAdditionalUnobservedActionsStayManuallyCheckable()
    {
        var state=State();
        state=state with {Advice=state.Advice with {StepCompletion=[new(1,[new(42,"TurnIn")],false),new(2,[new(43,"TurnIn")],true)]},
            History=[new("fixture",new(1,"quest_turned_in","42",101),101),new("fixture",new(2,"quest_turned_in","43",102),102)]};
        var checks=NextStepChecklist.Current(state,103);
        Assert.Equal("Observed",checks[0].CompletionSource);Assert.Null(checks[1].CompletedAt);
        Assert.Equal("Manual",NextStepChecklist.Set(state,checks[1].Key,true,104).NextStepChecks[1].CompletionSource);
        Assert.Equal("Observed",NextStepChecklist.Set(state,checks[0].Key,true,104).NextStepChecks[0].CompletionSource);
    }
    private sealed class NoProvider : IAdvisor
    { public Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)=>throw new Exception("Local edits cannot call a provider."); }
    private static CharacterState State()=>new(){CharacterId="one",SessionId="fixture",AssessedAt=100,
        Advice=new(NextSteps:"1. Finish Fixture Quest.\n2. Speak to the trainer.")};
    [Fact]
    public async Task PreferencesDefaultToSevenAndChecklistAndLimitPersistPerCharacterWithoutProviderWork()
    {
        Assert.Equal(7,JsonSerializer.Deserialize<CharacterPreferences>("{}",Protocol.Json)!.MaximumNextSteps);
        Assert.Equal(5,JsonSerializer.Deserialize<CharacterPreferences>("{\"maximumNextSteps\":5}",Protocol.Json)!.MaximumNextSteps);
        Assert.Throws<ProtocolException>(()=>new CharacterPreferences(MaximumNextSteps:11).Validate());
        Assert.Throws<ProtocolException>(()=>new CharacterPreferences(MaximumNextSteps:0).Validate());
        var eight=string.Join("\n",Enumerable.Range(1,8).Select(number=>$"{number}. Visit destination {number}."));
        MainAdvice.Validate(eight,8);Assert.Throws<ProtocolException>(()=>MainAdvice.Validate(eight,5));
        if (EngineFixture.Official)
        {
            Assert.Contains("at most 8",EngineFixture.Prompt("advice", steps: 8));
        }
        var directory=Path.Combine(Path.GetTempPath(),"checklist-"+Guid.NewGuid());
        try
        {
            var store=new SqliteCharacterStore(directory);await store.SaveAsync(State(),default);await store.SaveAsync(State() with{CharacterId="two"},default);
            var engine=new ObservationEngine(store,new NoProvider(),TimeProvider.System);
            await engine.SavePreferencesAsync("one",new(MaximumNextSteps:8),default);
            var check=NextStepChecklist.Current(State(),101)[0];await engine.SetNextStepCompleteAsync("one",check.Key,true,default);
            var saved=(await new SqliteCharacterStore(directory).LoadAsync("one",default))!;
            Assert.Equal(8,MainAdvice.Limit(saved));Assert.Equal("Manual",saved.NextStepChecks[0].CompletionSource);
            Assert.Empty(saved.History);Assert.Empty(saved.PendingEvents);Assert.Empty(saved.AutomaticAttempts);
            var other=(await store.LoadAsync("two",default))!;Assert.Empty(other.NextStepChecks);Assert.Equal(7,MainAdvice.Limit(other));
            saved=await engine.SetNextStepCompleteAsync("one",check.Key,false,default);Assert.Null(saved.NextStepChecks[0].CompletedAt);
        }
        finally{Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
    [Fact]
    public void OnlyObservedTurnInConfirmsTurnInAndManualCompletionNeverChangesQuestFacts()
    {
        var state=State();var key=NextStepChecklist.Key(state,1,"Finish Fixture Quest.");
        state=state with{NextStepChecks=[new(key,1,"Finish Fixture Quest.",100,[new(42,"TurnIn")])]};
        state.Sections["quests"]=new("available",101,System.Text.Json.Nodes.JsonNode.Parse("""{"active":[{"id":42,"complete":true}]}""")!.AsObject());
        Assert.Null(NextStepChecklist.Current(state,102)[0].CompletedAt);
        var manual=NextStepChecklist.Set(state,key,true,103);Assert.Equal(state.Sections,manual.Sections);Assert.Empty(manual.History);
        state=state with{History=[new("fixture",new(1,"quest_turned_in","42",104),104)]};
        var observed=NextStepChecklist.Refresh(state,105);Assert.Equal("Observed",observed.NextStepChecks[0].CompletionSource);
        Assert.Throws<ProtocolException>(()=>NextStepChecklist.Set(observed,key,false,106));
    }
    [Fact]
    public void AllCompoundRequirementsMustBeConfirmedAndUnchangedAssessmentKeepsManualConfirmation()
    {
        var state=State();var key=NextStepChecklist.Key(state,1,"Finish Fixture Quest.");
        state=state with{NextStepChecks=[new(key,1,"Finish Fixture Quest.",100,[new(42,"TurnIn"),new(43,"TurnIn")])],
            History=[new("fixture",new(1,"quest_turned_in","42",101),101)]};
        Assert.Null(NextStepChecklist.Current(state,102)[0].CompletedAt);
        var manual=NextStepChecklist.Set(state,key,true,103) with{LastAdviceBatchId="replacement-assessment"};
        Assert.Equal("Manual",NextStepChecklist.Current(manual,104)[0].CompletionSource);
        Assert.Throws<ProtocolException>(()=>NextStepChecklist.Set(manual with{Advice=new(NextSteps:"1. Visit another place.")},key,true,105));
        Assert.NotEqual(key,NextStepChecklist.Key(state with{CharacterId="two"},1,"Finish Fixture Quest."));
    }
}
