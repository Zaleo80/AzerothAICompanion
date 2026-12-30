using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using Microsoft.Extensions.Logging.Abstractions;
using System.Windows.Forms;

namespace AzerothAICompanion.Tests;

public sealed class MajorEventStatusTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds=1000;
        public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Store(CharacterState state) : ICharacterStore
    {
        public CharacterState State=state;
        public Task<CharacterState?> LoadAsync(string id,CancellationToken token)=>Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState next,CancellationToken token){State=next;return Task.CompletedTask;}
    }
    private sealed class Provider : IAdvisor
    {
        public List<ContextUpdate> Calls=[];
        public Recommendation Reply=new("Done.",[],"fake");
        public TaskCompletionSource? Hold;
        public async Task<Recommendation> RecommendAsync(CharacterState state,ContextUpdate update,CancellationToken token)
        {Calls.Add(update);if(Hold is not null)await Hold.Task.WaitAsync(token);return Reply;}
    }
    private static CharacterState Checklist(int count)
    {
        var state=State();
        return state with { Advice=new(NextSteps:string.Join("\n",Enumerable.Range(1,count).Select(n=>$"{n}. Task {n}.")),
            StepCompletion:Enumerable.Range(1,count).Select(n=>new StepCompletionDefinition(n,[new(n,"Objective")],false)).ToList()),
            Preferences=state.Preferences with {MaximumNextSteps=count}, AdviceMapPins=[], PendingEvents=[], History=[] };
    }

    [Theory]
    [InlineData(4, 1)]
    [InlineData(10, 2)]
    public async Task LocalQuestStepsUseObservedPhasesAndManualLookahead(int count, int left)
    {
        var state = Checklist(count) with { Advice = new(), AssessedAt = 0,
            Plan = new(Enumerable.Range(1, count).Select(id => new ObjectiveStep(id, "Delivery " + id,
                "TurnIn", null, null, "Deliver " + id, "", [])).ToList(), 900) };
        var progress = new HistoricalEvent(state.SessionId, new(1, "quest_turned_in", "1", 950), 950);
        state = state with { History = [progress, new(state.SessionId, new(2, "quest_objectives_completed", "2", 951))] };
        var checks = NextStepChecklist.Current(state, 1000);
        Assert.Equal(count, checks.Count);
        Assert.Equal("Observed", checks[0].CompletionSource);
        Assert.Null(checks[1].CompletedAt);
        var store = new Store(state);
        var clock = new Clock();
        var engine = new ObservationEngine(store, new Provider(), clock);
        foreach (var check in checks.Skip(1).Take(count - left - 1))
            await engine.SetNextStepCompleteAsync(state.CharacterId, check.Key, true, default);
        Assert.Equal(2, store.State.History.Count);
        Assert.Equal(ChecklistPlanning.Question, AutomaticRefresh.Required(store.State, clock.Seconds)?.Question);
        var ready = await engine.PrepareAutomaticRefreshAsync(state.CharacterId, default);
        Assert.True(ObservationEngine.AutomaticReady(ready, clock.Seconds + PriorityScheduling.QuestQuietSeconds));
        Assert.Equal(left, NextStepChecklist.Current(ready, 1015).Count(check => check.CompletedAt is null));
    }

    [Theory]
    [InlineData(7,5)]
    [InlineData(3,2)]
    [InlineData(10,8)]
    public async Task ManualProgressSchedulesOneExtensionAcrossRestartAndUndo(int count,int completed)
    {
        var store=new Store(Checklist(count));var clock=new Clock();var provider=new Provider();
        var engine=new ObservationEngine(store,provider,clock);var id=store.State.CharacterId;
        var checks=NextStepChecklist.Current(store.State,1000);
        foreach(var check in checks.Take(completed))
        {
            clock.Seconds+=60;
            await engine.SetNextStepCompleteAsync(id,check.Key,true,default);
            if(check.Number<completed)Assert.Null(AutomaticRefresh.Required(store.State,clock.Seconds));
        }
        Assert.Empty(store.State.PendingEvents);
        Assert.Equal(ChecklistPlanning.Question,AutomaticRefresh.Required(store.State,clock.Seconds)?.Question);
        var last=checks[completed-1];
        await engine.SetNextStepCompleteAsync(id,last.Key,false,default);
        Assert.Null(AutomaticRefresh.Required(store.State,clock.Seconds));
        await engine.SetNextStepCompleteAsync(id,last.Key,true,default);
        engine=new ObservationEngine(store,provider,clock);
        var ready=await engine.PrepareAutomaticRefreshAsync(id,default);
        Assert.False(ObservationEngine.AutomaticReady(ready,clock.Seconds));
        clock.Seconds+=PriorityScheduling.QuestQuietSeconds;
        Assert.True(ObservationEngine.AutomaticReady(ready,clock.Seconds));
        await engine.AskAsync(id,AutomaticRefresh.AssessmentQuestion,null,true,default);
        Assert.Empty(Assert.Single(provider.Calls).Events);
        Assert.Null(AutomaticRefresh.Required(store.State,clock.Seconds));
        await engine.SetNextStepCompleteAsync(id,last.Key,false,default);
        await engine.SetNextStepCompleteAsync(id,last.Key,true,default);
        Assert.Null(AutomaticRefresh.Required(store.State,clock.Seconds));
    }

    [Theory]
    [InlineData("level_changed")]
    [InlineData("equipment_changed")]
    [InlineData("quest_objectives_reopened")]
    [InlineData("quest_accepted")]
    [InlineData("quest_removed")]
    public void ExpectedProgressRemainsLocalUntilIndependentChange(string kind)
    {
        var progress=new HistoricalEvent(Checklist(7).SessionId,new(1,"quest_objectives_completed","1",1001),1001);
        var state=Checklist(7) with {History=[progress],PendingEvents=[progress],ImportedAt=1001};
        Assert.True(ChecklistPlanning.LocalProgress(state));
        Assert.False(NavigationPlanner.AwaitingAssessment(state));
        Assert.False(ObservationEngine.AutomaticReady(state,1100));
        Assert.Null(AutomaticRefresh.Required(state,1100));
        Assert.Single(state.PendingEvents);
        state=state with{PendingEvents=[progress,new(state.SessionId,new(2,kind,"99",1020),1020)]};
        Assert.True(ObservationEngine.AutomaticReady(state,1100));
        Assert.Equal(AutomaticRefresh.AssessmentQuestion,AutomaticRefresh.Required(state,1100)?.Question);
    }

    [Theory]
    [InlineData("Objective")]
    [InlineData("TurnIn")]
    public void ConfirmedIntermediateProgressKeepsTheRemainingPlan(string phase)
    {
        var state=Checklist(3);
        state.Advice.StepCompletion![0]=new(1,[new(1,phase),new(4,phase)],false);
        var progress=new HistoricalEvent(state.SessionId,new(1,"quest_objectives_completed","1",1001),1001);
        state=state with {History=[progress],PendingEvents=[progress],ImportedAt=1001};
        Assert.True(ChecklistPlanning.LocalProgress(state));
        Assert.Null(NextStepChecklist.Current(state,1001)[0].CompletedAt);
        Assert.Single(state.PendingEvents);
        var reopened=new HistoricalEvent(state.SessionId,new(2,"quest_objectives_reopened","1",1002),1002);
        Assert.False(ChecklistPlanning.LocalProgress(state with {History=[progress,reopened],PendingEvents=[progress,reopened]}));
    }

    [Fact]
    public void ObservedProgressCanTriggerLookaheadWithoutAnUnrelatedChange()
    {
        var state=Checklist(7);
        var progress=Enumerable.Range(1,5).Select(n=>new HistoricalEvent(state.SessionId,
            new(n,"quest_objectives_completed",n.ToString(),1000+n),1000+n)).ToList();
        state=state with{History=progress,PendingEvents=progress,ImportedAt=1005};
        Assert.False(ObservationEngine.AutomaticReady(state,1019));
        Assert.True(ObservationEngine.AutomaticReady(state,1020));
        Assert.Equal(5,NextStepChecklist.Current(state,1020).Count(check=>check.CompletionSource=="Observed"));
        Assert.False(ObservationEngine.AutomaticReady(state with{BlockedAtExport=true},1020));
        Assert.False(ObservationEngine.AutomaticReady(state with{FailedAdviceBatchFingerprint=PriorityScheduling.BatchFingerprint(state)},1020));
    }

    private static CharacterState State()
    {
        var state=ContextMerger.Apply(null,ContextTests.FutureClient()) with{Advice=new(NextSteps:"1. Visit **Fixture stop**."),AssessedAt=900};
        state.Sections["zone"]=new("available",900,new(){["mapId"]=1432});
        return ResearchFixture.Ground(state with{AssessedSections=new(state.Sections),AdviceMapPins=[new("first",9999,"Fixture stop","Landmark",.2,.3,"Fixture","https://example.com/stop",NextStep:true)]},900);
    }

    [Fact]
    public async Task WalkingAndOtherUnitsSpecializationNotificationsNeverRequestAdviceButPlayerChangesStillDo()
    {
        var clock=new Clock();var provider=new Provider();var store=new Store(State() with{CharacterId="Player-test"});
        var engine=new ObservationEngine(store,provider,clock);
        var lua=AddonTests.Runtime();
        lua.Globals["sectionsJson"]=System.Text.Json.JsonSerializer.Serialize(store.State.Sections,Protocol.Json);
        lua.DoString("""
            clock=1000;time=function()return clock end;UnitGUID=function()return 'Player-test'end
            SlashCmdList={};position=.2;GetUnitSpeed=function()return 1 end;GetZoneText=function()return 'Fixture zone'end
            function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,k,v)self[k]=v end};return rootFrame end
            A.collectors.location=function()return {mapId=1432,x=position,y=.3}end
            collections=0;A.Collect=function()collections=collections+1;A.sections=A.Json.decode(sectionsJson)end
            """);
        var root=TestRepository.Root;
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',true,false)
            SlashCmdList.AZEROTHAICOMPANION('export');assert(#A.state.collectorEvents==1 and A.state.collectorEvents[1].kind=='session_loaded')
            local before=collections
            for _,unit in ipairs({'party1','party2','party3','party4','raid1','target','pet',''}) do
                rootFrame.OnEvent(rootFrame,'PLAYER_SPECIALIZATION_CHANGED',unit)
            end
            rootFrame.OnEvent(rootFrame,'PLAYER_SPECIALIZATION_CHANGED')
            clock=1001;position=.8;rootFrame.OnUpdate(rootFrame,1)
            assert(collections==before,'Unrelated specialization notifications recollected player context')
            rootFrame.OnEvent(rootFrame,'GROUP_ROSTER_UPDATE')
            rootFrame.OnEvent(rootFrame,'ZONE_CHANGED_NEW_AREA')
            clock=1002;rootFrame.OnUpdate(rootFrame,1)
            """);
        var walking=ObservationProtocol.Read(lua.Globals.Get("AzerothAICompanionExport").String);
        Assert.DoesNotContain(walking.Events,entry=>PriorityScheduling.IsPriority(entry.Kind));
        Assert.Contains(walking.Events,entry=>entry.Kind=="group_changed");
        clock.Seconds=1002;await engine.ImportAsync(walking,default);
        var prepared=await engine.PrepareAutomaticRefreshAsync(walking.CharacterId,default);
        Assert.False(PriorityScheduling.ContextPending(prepared));
        Assert.Null(prepared.PendingAutomaticRefresh);Assert.Null(prepared.NavigationRefresh);
        Assert.False(ObservationEngine.AutomaticReady(prepared,1100));
        await Assert.ThrowsAsync<ProviderRejectedException>(()=>engine.AskAsync(walking.CharacterId,"ignored",null,true,default));
        Assert.Empty(provider.Calls);

        lua.DoString("""
            clock=1003;rootFrame.OnEvent(rootFrame,'PLAYER_SPECIALIZATION_CHANGED','player');rootFrame.OnUpdate(rootFrame,1)
            """);
        var changed=ObservationProtocol.Read(lua.Globals.Get("AzerothAICompanionExport").String);
        var change=Assert.Single(changed.Events,entry=>entry.Kind=="specialization_changed");
        Assert.Equal("player",change.Key);Assert.Equal(1003,change.ObservedAt);
        clock.Seconds=1003;await engine.ImportAsync(changed,default);
        clock.Seconds=1006;Assert.True(ObservationEngine.AutomaticReady(store.State,clock.Seconds));
        await engine.AskAsync(changed.CharacterId,"ignored",null,true,default);
        Assert.Contains(Assert.Single(provider.Calls).Events,entry=>entry.Kind=="specialization_changed");
    }

    [Fact]
    public async Task RewordedAdviceDoesNotQueueNavigationButChangedStepsQueueItOnce()
    {
        var store=new Store(State());var clock=new Clock();var provider=new Provider();var engine=new ObservationEngine(store,provider,clock);
        Assert.Null((await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default)).PendingAutomaticRefresh);
        provider.Reply=new("Done.",[],"fake",Advice:new(NextSteps:"1. Travel to **Fixture stop** now."));
        await engine.AskAsync(store.State.CharacterId,"Update advice",null,false,default);
        Assert.Null(store.State.NavigationRefresh);
        Assert.Null((await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default)).PendingAutomaticRefresh);
        provider.Reply=new("Done.",[new("Fixture","https://example.com/second")],"fake",WebResearchPerformed:true,Advice:new(NextSteps:"1. Visit **Second fixture**."),
            MapPins:[new("second",9999,"Second fixture","Landmark",.6,.3,"Fixture","https://example.com/second",NextStep:true)]);
        clock.Seconds=1005;await engine.AskAsync(store.State.CharacterId,"Update advice",null,false,default);
        Assert.NotNull(store.State.NavigationRefresh);
        var queued=await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default);
        Assert.Equal(NavigationRequests.Question,queued.PendingAutomaticRefresh!.Question);
        clock.Seconds=1008;await engine.AskAsync(store.State.CharacterId,"ignored",null,true,default);
        Assert.Equal(NavigationRequests.Question,provider.Calls[^1].Question);
        Assert.Null(store.State.NavigationRefresh);
        Assert.Null((await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default)).PendingAutomaticRefresh);
        Assert.Null(AutomaticRefresh.Required(store.State,10000));
        Assert.Equal(3,provider.Calls.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CitationOnlyChangesForAnUnresolvedLaterStepDoNotAuthorizeAnotherNavigationRequest(bool structured)
    {
        var state=State();
        var original=state.Advice.NextSteps+"\n2. Recover [Fixture item](https://example.com/first-source).";
        AdviceSections Advice(string text)=>new(NextSteps:text,Itinerary:structured?new(MainAdvice.Actions(text).Select(action=>
            new ItineraryAction("action:"+action.Number,action.Number,action.Text,[],true,action.Number==1?["first"]:[],[],"",[])).ToList()):null);
        state=state with{Advice=Advice(original)};
        var store=new Store(state);var clock=new Clock();
        var revised=original.Replace("https://example.com/first-source","https://example.com/another-source",StringComparison.Ordinal);
        var provider=new Provider{Reply=new("Updated citation.",[],"fake",Advice:Advice(revised))};
        var engine=new ObservationEngine(store,provider,clock);
        Assert.Equal(MainAdvice.DestinationKey(state),MainAdvice.DestinationKey(state with { Advice=Advice(revised) }));
        Assert.Equal(NavigationMapScope.CrossMap,NavigationScope.For(state,clock.Seconds));
        await engine.AskAsync(state.CharacterId,"Update advice",null,false,default);
        // The future client has no applicable frame for map 9999. Neither structured
        // stop is publishable, so the prior journey must survive both updates.
        Assert.Equal(structured ? original : revised,store.State.Advice.NextSteps);
        Assert.Equal(MainAdvice.DestinationKey(state),MainAdvice.DestinationKey(store.State));
        Assert.Null(store.State.NavigationRefresh);
        Assert.Null((await engine.PrepareAutomaticRefreshAsync(state.CharacterId,default)).PendingAutomaticRefresh);
        Assert.False(ObservationEngine.AutomaticReady(store.State,1100));Assert.Single(provider.Calls);

        var changed=Advice(revised.Replace("Fixture item","Different item",StringComparison.Ordinal));
        Assert.NotEqual(MainAdvice.DestinationKey(state),MainAdvice.DestinationKey(state with { Advice=changed }));
        provider.Reply=new("Changed destination.",[],"fake",Advice:changed);
        clock.Seconds=1100;await engine.AskAsync(state.CharacterId,"Update advice",null,false,default);
        if(structured)
        {
            Assert.Equal(original,store.State.Advice.NextSteps);
            Assert.Null(store.State.NavigationRefresh);
            Assert.Null((await engine.PrepareAutomaticRefreshAsync(state.CharacterId,default)).PendingAutomaticRefresh);
            Assert.Equal(2,provider.Calls.Count);
            return;
        }
        Assert.NotEqual(MainAdvice.DestinationKey(state),MainAdvice.DestinationKey(store.State));
        Assert.NotNull(store.State.NavigationRefresh);
        Assert.Equal(NavigationRequests.Question,(await engine.PrepareAutomaticRefreshAsync(state.CharacterId,default)).PendingAutomaticRefresh!.Question);
        Assert.Equal(2,provider.Calls.Count);
    }

    [Fact]
    public async Task ChangedGoalsCannotReuseAnOlderAdviceNavigationTicket()
    {
        var store=new Store(State());var clock=new Clock();
        var provider=new Provider{Reply=new("Done.",[new("Fixture","https://example.com/different")],"fake",WebResearchPerformed:true,Advice:new(NextSteps:"1. Visit a different destination."),
            MapPins:[new("different",9999,"different destination","Landmark",.6,.3,"Fixture","https://example.com/different",NextStep:true)])};
        var engine=new ObservationEngine(store,provider,clock);
        await engine.AskAsync(store.State.CharacterId,"Update advice",null,false,default);
        Assert.NotNull(store.State.NavigationRefresh);
        store.State=store.State with{PlayerNotes=[new("goal",1001,"A different goal.")]};
        Assert.Null(AutomaticRefresh.Required(store.State,1002));
        Assert.Null((await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default)).NavigationRefresh);
        Assert.Single(provider.Calls);
    }

    [Fact]
    public async Task QuestTurnInsAcceptsAndLevelGainShareOneQuietBurstAssessment()
    {
        var clock=new Clock();var store=new Store(State());var provider=new Provider();var engine=new ObservationEngine(store,provider,clock);
        var events=new List<GameplayEvent>();
        foreach(var at in new long[]{1000,1008,1020,1035})
        {
            clock.Seconds=at;events.Add(new(events.Count+1,events.Count==0?"quest_turned_in":"quest_accepted","fixture",at));
            if(at==1020)events.Add(new(events.Count+1,"level_changed","level",at));
            await engine.ImportAsync(new(2,store.State.CharacterId,store.State.SessionId,"export-"+at,at,store.State.Sections,events.ToList(),null,false),default);
            Assert.False(ObservationEngine.AutomaticReady(store.State,at+3));
            Assert.Empty(provider.Calls);
        }
        Assert.False(ObservationEngine.AutomaticReady(store.State,1049));
        clock.Seconds=1050;Assert.True(ObservationEngine.AutomaticReady(store.State,1050));
        await engine.AskAsync(store.State.CharacterId,"ignored",null,true,default);
        Assert.Equal(5,Assert.Single(provider.Calls).Events.Count);
        Assert.Empty(store.State.PendingEvents);
        Assert.False(ObservationEngine.AutomaticReady(store.State,2000));
    }

    [Fact]
    public async Task RoutineImportsAndStaleOrMissingCoverageDoNotRequestAI()
    {
        var clock=new Clock();var store=new Store(State());var provider=new Provider();var engine=new ObservationEngine(store,provider,clock);
        var next=new Dictionary<string,ObservedSection>(store.State.Sections){["equipment"]=new("available",1001,new(){["fixture"]=true})};
        clock.Seconds=1001;
        await engine.ImportAsync(new(2,store.State.CharacterId,store.State.SessionId,"routine",1001,next,
            [new(1,"bag_gear_changed","carried",1001),new(2,"zone_changed","zone",1001)],null,false),default);
        var state=await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default);
        Assert.Null(state.PendingAutomaticRefresh);
        Assert.False(ObservationEngine.AutomaticReady(state,10000));
        Assert.Empty(provider.Calls);Assert.Equal(2,state.PendingEvents.Count);
    }

    [Theory]
    [InlineData("group_changed")]
    [InlineData("dungeon_completed")]
    public async Task GroupAndDungeonObservationsNeverScheduleAdviceOrNavigationIncludingAfterRestart(string kind)
    {
        var clock=new Clock();var store=new Store(State());var provider=new Provider();var engine=new ObservationEngine(store,provider,clock);
        var sections=new Dictionary<string,ObservedSection>(store.State.Sections)
        {
            ["party"]=new("available",1000,new(){["instanceType"]="party",["instanceName"]="Fixture dungeon"})
        };
        await engine.ImportAsync(new(2,store.State.CharacterId,store.State.SessionId,"context-only",1000,sections,
            [new(1,kind,"fixture",1000)],null,false),default);
        // Persisted events from older collectors must also remain non-triggering after restart.
        store.State=System.Text.Json.JsonSerializer.Deserialize<CharacterState>(
            System.Text.Json.JsonSerializer.Serialize(store.State,Protocol.Json),Protocol.Json)!;
        engine=new ObservationEngine(store,provider,clock);
        var prepared=await engine.PrepareAutomaticRefreshAsync(store.State.CharacterId,default);
        Assert.Null(prepared.PendingAutomaticRefresh);
        Assert.Null(prepared.NavigationRefresh);
        Assert.False(NavigationPlanner.AwaitingAssessment(prepared));
        clock.Seconds=1100;
        Assert.False(ObservationEngine.AutomaticReady(prepared,clock.Seconds));
        await Assert.ThrowsAsync<ProviderRejectedException>(()=>engine.AskAsync(prepared.CharacterId,"ignored",null,true,default));
        Assert.Empty(provider.Calls);
        Assert.Equal(kind,Assert.Single(prepared.PendingEvents).Event.Kind);

        await engine.ImportAsync(new(2,prepared.CharacterId,prepared.SessionId,"dungeon-quest-turn-in",1100,sections,
            [new(1,kind,"fixture",1000),new(2,"quest_turned_in","123",1100)],null,false),default);
        clock.Seconds=1115;
        Assert.True(ObservationEngine.AutomaticReady(store.State,clock.Seconds));
        await engine.AskAsync(prepared.CharacterId,"ignored",null,true,default);
        Assert.Contains(Assert.Single(provider.Calls).Events,entry=>entry.Kind=="quest_turned_in");
    }

    [Theory]
    [InlineData("session_loaded")]
    [InlineData("group_changed")]
    [InlineData("dungeon_completed")]
    public void ContextOnlyEventsNeverProducePriorityVisualNoticesButQuestEventsDo(string kind)
    {
        var lua=VisualDeltaTests.Runtime();
        lua.Globals["kind"]=kind;
        lua.DoString("""
            clock=1000;time=function()return clock end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=1}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='first',observedAt=clock,
                collectorRevision=1,sections={},events={{sequence=1,kind=kind,key='fixture',observedAt=clock}},blocked=false}
            A.VisualContext.Prepare(value)
            assert(A.VisualContext.NextEventPacket(false)==nil)
            clock=1001;value.observedAt=clock;value.collectorRevision=2;A.state.collectorSequence=2
            value.events[2]={sequence=2,kind='quest_turned_in',key='123',observedAt=clock}
            A.VisualContext.Prepare(value)
            assert(A.VisualContext.NextEventPacket(false)~=nil)
            """);
    }

    [Fact]
    public async Task WorkerReportsTheActualResolvedAutomaticWorkKind()
    {
        var state=State();state=state with{NavigationRefresh=new(MainAdvice.DestinationKey(state),1000)};
        var store=new Store(state);var clock=new Clock{Seconds=1003};var provider=new Provider{Hold=new()};
        var engine=new ObservationEngine(store,provider,clock);
        await engine.PrepareAutomaticRefreshAsync(state.CharacterId,default);
        clock.Seconds=1006;
        using var worker=new BridgeWorker(new RuntimeSettings(new()),new SqliteCharacterStore(Path.Combine(Path.GetTempPath(),"unused-status-fixture")),engine,NullLogger<BridgeWorker>.Instance);
        var request=worker.AskAsync(state.CharacterId,AutomaticRefresh.AssessmentQuestion,null,true,default);
        Assert.Equal(AdviceWorkKind.Navigation,worker.WorkKind);Assert.Equal("Updating navigation",worker.Status);
        provider.Hold.SetResult();await request;Assert.Equal(AdviceWorkKind.None,worker.WorkKind);
        store.State=store.State with{PendingEvents=[new(state.SessionId,new(1,"legacy_points_earned","legacy",1030),1030)],FirstPendingAt=1030,LastPendingAt=1030};
        clock.Seconds=1036;provider.Hold=new();
        request=worker.AskAsync(state.CharacterId,AutomaticRefresh.AssessmentQuestion,null,true,default);
        Assert.Equal(AdviceWorkKind.Advice,worker.WorkKind);Assert.Equal("Updating advice",worker.Status);
        provider.Hold.SetResult();await request;
    }

    [Fact]
    public async Task InterruptedNavigationPersistsItsOwnWorkKindAndDoesNotInvalidateFreshAdvice()
    {
        var store=new Store(State());var provider=new Provider{Hold=new()};var clock=new Clock();
        var engine=new ObservationEngine(store,provider,clock);
        var request=engine.AskAsync(store.State.CharacterId,NavigationRequests.Question,null,false,default);
        Assert.Equal(AdviceWorkKind.Navigation,store.State.UncertainWorkKind);
        provider.Hold.SetException(new IOException("Fake interrupted research"));
        await Assert.ThrowsAsync<IOException>(()=>request);
        var restored=System.Text.Json.JsonSerializer.Deserialize<CharacterState>(
            System.Text.Json.JsonSerializer.Serialize(store.State,Protocol.Json),Protocol.Json)!;
        Assert.NotNull(restored.UncertainBatchId);Assert.Equal(AdviceWorkKind.Navigation,restored.UncertainWorkKind);
        Assert.False(BriefingPresentation.From(restored.Advice,restored).AwaitingAssessment);
        Assert.Single(provider.Calls);
        Assert.False(ObservationEngine.AutomaticReady(restored,clock.Seconds));
    }

    [Fact]
    public void FooterDoesNotClaimUpdatingWhileNavigationRecoveryIsStillBeingReviewed()
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                var state=State() with{UncertainBatchId="interrupted",UncertainWorkKind=AdviceWorkKind.Navigation};var review=new TaskCompletionSource();var sends=0;
                using var view=new AdviceView(()=>(null,"Idle"),(id,text,keep)=>{sends++;return Task.FromResult("reply");},
                    states:()=>[state],recover:_=>review.Task,compact:true);
                using var host=new Form{Opacity=0,ShowInTaskbar=false};host.Controls.Add(view);host.Show();view.SelectCharacter(state.CharacterId);
                using var menu=new ToolStripMenuItem();view.PopulateActions(menu);
                menu.DropDownItems.OfType<ToolStripMenuItem>().Single(item=>item.Text=="Research navigation").PerformClick();
                static IEnumerable<Control> Children(Control c)=>c.Controls.Cast<Control>().SelectMany(child=>new[]{child}.Concat(Children(child)));
                Assert.DoesNotContain(Children(view), control => control.Name == "AdviceStatus");
                Assert.False(Children(view).OfType<TitleUpdateSpinner>().Single(s => s.Name == "AdviceTitleSpinner").Updating); Assert.Equal(0,sends);
                review.SetResult();Application.DoEvents();Assert.Equal(0,sends);Assert.NotNull(state.UncertainBatchId);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();Assert.Null(failure);
    }

    [Fact]
    public void TitleSpinnersSeparateActiveAdviceAndNavigationWithoutAStatusRow()
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                var state=State() with { UncertainBatchId="live-intent" };var kind=AdviceWorkKind.Advice;var busy=true;
                using var view=new AdviceView(()=>(null,"Idle"),states:()=>[state],compact:true,readWorkBusy:()=>busy,readWorkKind:()=>kind);
                using var host=new Form{Opacity=0,ShowInTaskbar=false};host.Controls.Add(view);host.Show();view.SelectCharacter(state.CharacterId);
                static IEnumerable<Control> Children(Control c)=>c.Controls.Cast<Control>().SelectMany(child=>new[]{child}.Concat(Children(child)));
                Assert.DoesNotContain(Children(view), control => control.Name == "AdviceStatus");
                var briefing=Children(view).OfType<RichTextBox>().Single(box=>box.Name=="QuestBriefing");
                var adviceSpinner=Children(view).OfType<TitleUpdateSpinner>().Single(spinner=>spinner.Name=="AdviceTitleSpinner");
                Assert.True(adviceSpinner.Updating);
                Assert.Contains("Fixture stop",briefing.Text);
                Assert.DoesNotContain("did not finish reliably",briefing.Text);
                view.SetNavigation(state.CharacterId,new(NavigationRoute.Empty("Fixture"),[],"Previous complete navigation.",[],Retained:true));
                kind=AdviceWorkKind.Navigation;view.SelectCharacter(state.CharacterId);
                Application.DoEvents();
                Assert.DoesNotContain(Children(view).OfType<TabPage>(),tab=>tab.Text=="Navigation");
                kind=AdviceWorkKind.Navigation;view.SelectCharacter(state.CharacterId);Application.DoEvents();
                Assert.False(adviceSpinner.Updating);
                if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
                {
                    Directory.CreateDirectory(preview);host.ClientSize=new(680,650);host.PerformLayout();Application.DoEvents();
                    using(var frame=new System.Drawing.Bitmap(host.Width,host.Height))
                    {host.DrawToBitmap(frame,new(System.Drawing.Point.Empty,frame.Size));frame.Save(Path.Combine(preview,"navigation-updating.png"));}
                    kind=AdviceWorkKind.Advice;view.SelectCharacter(state.CharacterId);Application.DoEvents();
                    Assert.True(adviceSpinner.Visible);
                    using var frameAdvice=new System.Drawing.Bitmap(host.Width,host.Height);
                    host.DrawToBitmap(frameAdvice,new(System.Drawing.Point.Empty,frameAdvice.Size));frameAdvice.Save(Path.Combine(preview,"advice-updating.png"));
                }
                busy=false;view.SelectCharacter(state.CharacterId);
                Assert.DoesNotContain(Children(view), control => control.Name == "AdviceStatus");
                Assert.False(adviceSpinner.Updating);Assert.DoesNotContain(Children(view),control=>control.Name=="NavigationTitleSpinner");
                Assert.DoesNotContain("did not finish reliably",briefing.Text);Assert.NotNull(state.UncertainBatchId);
                state=state with{UncertainBatchId=null};view.SelectCharacter(state.CharacterId);
            }
            catch(Exception error){failure=error;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();Assert.Null(failure);
    }

    [Fact]
    public void DungeonCompletionRequiresTheObservedCompletionEventInAPartyInstance()
    {
        var lua=AddonTests.Runtime();
        lua.DoString("""
            clock=1000;kind='party';time=function()return clock end;UnitGUID=function()return 'completion-fixture'end
            GetInstanceInfo=function()return 'Fixture dungeon',kind,1,nil,nil,nil,nil,123 end
            A.collectors.location=function()return{mapId=1,x=.2,y=.3}end
            A.Collect=function()A.sections={}end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,k,v)self[k]=v end};return rootFrame end
            """);
        var root=TestRepository.Root;
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export');assert(#A.state.collectorEvents==1)
            rootFrame.OnEvent(rootFrame,'ENCOUNTER_END',1,'Boss',1,5,1);assert(#A.state.collectorEvents==1)
            rootFrame.OnEvent(rootFrame,'LFG_COMPLETION_REWARD');assert(#A.state.collectorEvents==2)
            assert(A.state.collectorEvents[2].kind=='dungeon_completed')
            rootFrame.OnEvent(rootFrame,'LFG_COMPLETION_REWARD');assert(#A.state.collectorEvents==2)
            kind='raid';clock=1100;rootFrame.OnEvent(rootFrame,'LFG_COMPLETION_REWARD');assert(#A.state.collectorEvents==2)
            kind='party';rootFrame.OnEvent(rootFrame,'LFG_COMPLETION_REWARD');assert(#A.state.collectorEvents==3)
            """);
    }
}
