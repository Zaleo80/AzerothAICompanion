using System.Text.Json;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class LifecycleSyncTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds = 1000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Store : ICharacterStore
    {
        public CharacterState? State;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult(State);
        public Task SaveAsync(CharacterState state, CancellationToken token) { State = state; return Task.CompletedTask; }
    }
    private sealed class Provider : IAdvisor
    {
        public List<ContextUpdate> Calls = [];
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        { Calls.Add(update); return Task.FromResult(new Recommendation("Updated.", [], "fake")); }
    }
    private static ObservationExport Export(string id, long at, params GameplayEvent[] events) =>
        new(2, "Player-test", "session", id, at, ContextTests.Update().Sections, [.. events], null, false);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoginAfterUnsavedFramesAdvancesCountersWithoutLosingHistoryOrReusingEventIdentities(bool clockBasedCounters)
    {
        const long at = 1700000100;
        var savedSequence = clockBasedCounters ? (at - 100) * 1000 : 6101;
        var savedRevision = clockBasedCounters ? (at - 100) * 1000 : 177300;
        var ended = new GameplayEvent(savedSequence, "session_ended", "logout_or_reload", at - 100);
        var pending = new GameplayEvent(savedSequence + 35, "quest_accepted", "123", at - 50);
        var saved = Export("disk-before-crash", at - 100, ended) with { CollectorRevision = savedRevision };
        var cached = Export("visual-before-crash", at - 40, ended, pending) with { CollectorRevision = savedRevision + 1000 };
        var clock = new Clock { Seconds = at }; var store = new Store(); var provider = new Provider();
        var engine = new ObservationEngine(store, provider, clock);
        await engine.ImportAsync(cached, default);
        store.State = store.State! with { QuestContextRevision = savedRevision + 1130,
            PriorityNotice = new(4, "event", "Player-test", "session", pending.Sequence, pending.Kind,
                pending.ObservedAt, at - 40, savedRevision + 1100) };
        Assert.True(PriorityScheduling.ContextPending(store.State));

        var lua = AddonTests.Runtime();
        lua.Globals["savedJson"] = JsonSerializer.Serialize(saved, Protocol.Json);
        lua.Globals["restoredSequence"] = savedSequence; lua.Globals["restoredRevision"] = savedRevision;
        lua.DoString("""
            clock=1700000100;time=function()return clock end;UnitGUID=function()return 'Player-test'end
            local saved=A.Json.decode(savedJson)
            AzerothAICompanionExport=savedJson
            AzerothAICompanionDB={schemaVersion=1,characters={['Player-test']={characterId='Player-test',collectContext=true,
                collectorSession='session',collectorSequence=restoredSequence,collectorExport=restoredRevision,collectorEvents=saved.events}}}
            A.collectors.location=function()return{}end
            A.Collect=function()A.sections=saved.sections end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,k,v)self[k]=v end};return rootFrame end
            """);
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(
            TestRepository.Root, "addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',true,false);rootFrame.OnUpdate(rootFrame,1)
            """);
        var loaded = ObservationProtocol.Read(lua.Globals.Get("AzerothAICompanionExport").String);
        Assert.True(loaded.CollectorRevision > store.State.QuestContextRevision);
        Assert.Equal(ended, loaded.Events[0]);
        var login = Assert.Single(loaded.Events, e => e.Kind == "session_loaded");
        Assert.True(login.Sequence > pending.Sequence); Assert.Equal(at, login.ObservedAt);
        Assert.Equal(saved.Sections["character"].ObservedAt, loaded.Sections["character"].ObservedAt);
        var state = await engine.ImportAsync(loaded, default);
        Assert.False(PriorityScheduling.ContextPending(state)); Assert.False(PriorityScheduling.IsUnloadedSnapshot(state));
        Assert.Contains(state.History, h => h.Event == pending);
        Assert.Contains(state.PendingEvents, h => h.Event == pending);
        Assert.Empty(provider.Calls);

        lua.DoString("rootFrame.OnEvent(rootFrame,'MAIL_SHOW');rootFrame.OnUpdate(rootFrame,1)");
        var mailbox = ObservationProtocol.Read(lua.Globals.Get("AzerothAICompanionExport").String);
        Assert.Single(mailbox.Events, e => e.Kind=="mailbox_opened");
        lua.DoString("clock=clock+1;rootFrame.OnEvent(rootFrame,'QUEST_ACCEPTED',456);rootFrame.OnUpdate(rootFrame,1)");
        var changed = ObservationProtocol.Read(lua.Globals.Get("AzerothAICompanionExport").String);
        var quest = Assert.Single(changed.Events, e => e.Kind == "quest_accepted");
        Assert.True(quest.Sequence > login.Sequence); Assert.Equal(at + 1, quest.ObservedAt);
        clock.Seconds = at + 1;
        state = await engine.ImportAsync(changed, default);
        Assert.Equal(2, state.History.Count(h => h.Event.Kind == "quest_accepted"));
        Assert.Equal(state.Version, (await engine.ImportAsync(cached, default)).Version);
        Assert.Equal(state.History.Count, (await engine.ImportAsync(changed, default)).History.Count);
        Assert.Empty(provider.Calls);
    }

    [Theory]
    [InlineData(true, false, "session_loaded")]
    [InlineData(false, false, "session_loaded")]
    [InlineData(false, true, "session_started")]
    public async Task LoginAndUnchangedReloadRestoreContextUntilAQuestChange(
        bool initialLogin, bool reload, string kind)
    {
        var clock = new Clock(); var store = new Store(); var provider = new Provider();
        var engine = new ObservationEngine(store, provider, clock);
        var ended = new GameplayEvent(1, "session_ended", "logout_or_reload", 950);
        var saved = Export("saved-logout", 1000, ended);
        await engine.ImportAsync(saved, default);
        clock.Seconds = 1015;
        Assert.False(ObservationEngine.AutomaticReady(store.State!,clock.Seconds));
        await engine.AskAsync("Player-test", "Manual baseline", null, false, default);
        Assert.True(PriorityScheduling.IsUnloadedSnapshot(store.State!));
        provider.Calls.Clear();

        var lua = AddonTests.Runtime();
        lua.Globals["savedJson"] = JsonSerializer.Serialize(saved, Protocol.Json);
        lua.Globals["initialLogin"] = initialLogin;
        lua.Globals["reload"] = reload;
        lua.DoString("""
            clock=1020;time=function()return clock end;UnitGUID=function()return 'Player-test'end
            local saved=A.Json.decode(savedJson)
            AzerothAICompanionExport=savedJson
            AzerothAICompanionDB={schemaVersion=1,characters={['Player-test']={characterId='Player-test',collectContext=true,
                collectorSession='session',collectorSequence=1,collectorEvents=saved.events}}}
            A.collectors.location=function()return{}end
            A.Collect=function()A.sections=saved.sections end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,k,v)self[k]=v end};return rootFrame end
            """);
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(
            TestRepository.Root, "addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',initialLogin,reload);rootFrame.OnUpdate(rootFrame,1)
            -- Ordinary loading screens must not create another lifecycle event.
            rootFrame.OnEvent(rootFrame,'PLAYER_LEAVING_WORLD')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,false);rootFrame.OnUpdate(rootFrame,1)
            """);
        var loaded = ObservationProtocol.Read(lua.Globals.Get("AzerothAICompanionExport").String);
        Assert.Equal(2, loaded.Events.Count);
        Assert.Equal(kind, loaded.Events[1].Kind);
        Assert.Equal(reload ? "reload" : "login", loaded.Events[1].Key);
        Assert.Equal(1000, loaded.Sections["character"].ObservedAt);
        clock.Seconds = 1020;
        await engine.ImportAsync(loaded, default);
        Assert.False(PriorityScheduling.IsUnloadedSnapshot(store.State!));
        Assert.Equal(2, store.State!.History.Count);
        Assert.Equal(kind, Assert.Single(store.State.PendingEvents).Event.Kind);
        Assert.Null(store.State.NavigationRefresh);
        var prepared = await engine.PrepareAutomaticRefreshAsync("Player-test", default);
        Assert.Null(prepared.PendingAutomaticRefresh);
        clock.Seconds = 1045;
        Assert.False(ObservationEngine.AutomaticReady(prepared, clock.Seconds));
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync("Player-test", "ignored", null, true, default));
        Assert.Empty(provider.Calls);

        provider.Calls.Clear();
        clock.Seconds = 1060;
        await engine.ImportAsync(loaded with { ExportId = "actual-quest-change", ObservedAt = 1060,
            CollectorRevision = loaded.CollectorRevision + 1,
            Events = [.. loaded.Events, new(loaded.Events[^1].Sequence+1, "quest_accepted", "123", 1060)] }, default);
        clock.Seconds = 1075;
        Assert.True(ObservationEngine.AutomaticReady(store.State!, clock.Seconds));
        await engine.AskAsync("Player-test", "ignored", null, true, default);
        Assert.Contains(Assert.Single(provider.Calls).Events, entry => entry.Kind == "quest_accepted");
    }

    [Fact]
    public void LogoutSuspendsAutomaticNavigationEvenWithAnAssessedTicket()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with{Advice=new(NextSteps:"1. Visit the onward town."),
            ExportedAt=1000,AssessedAt=1100,LastAdviceBatchId="assessed-final"};
        state=state with{History=[new(state.SessionId,new(1,"session_ended","logout_or_reload",1000))],
            AssessedSections=new(state.Sections),NavigationRefresh=new(MainAdvice.DestinationKey(state),1100,NavigationNetworks.Goals(state)),
            PendingAutomaticRefresh=new("route",NavigationRequests.Question,1100,1100)};
        Assert.False(PriorityScheduling.HasRecentContext(state,1150));
        Assert.False(PriorityScheduling.Ready(state,1150));
        Assert.Null(AutomaticRefresh.Required(state,1150));
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public async Task LogoutAndLoginPreserveUnsatisfiedEventsWithoutReplayingThem()
    {
        var clock=new Clock(); var store=new Store(); var provider=new Provider();
        var engine=new ObservationEngine(store,provider,clock);
        var saved=Export("logout",1000,new GameplayEvent(1,"quest_accepted","123",999),
            new(2,"session_ended","logout_or_reload",1000));
        await engine.ImportAsync(saved,default);
        clock.Seconds=1100;
        Assert.False(ObservationEngine.AutomaticReady(store.State!,1100,true));
        engine=new ObservationEngine(store,provider,clock);
        await engine.ImportAsync(saved with {ExportId="login",ObservedAt=1100,Events=[..saved.Events,new(3,"session_loaded","login",1100)]},default);
        clock.Seconds=1200;
        var ready=await engine.PrepareAutomaticRefreshAsync("Player-test",default);
        Assert.Null(ready.PendingAutomaticRefresh);
        Assert.False(ObservationEngine.AutomaticReady(ready,1200,true));
        Assert.Empty(ready.AutomaticAttempts);
        Assert.Empty(provider.Calls);
        await engine.ImportAsync(saved with {ExportId="changed",ObservedAt=1200,Events=[new(4,"level_changed","level",1200)]},default);
        clock.Seconds=1220;
        await engine.AskAsync("Player-test","ignored",null,true,default);
        Assert.Equal(4,Assert.Single(provider.Calls).Events.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReloadUsesMaterialSnapshotChangesOnlyOnce(bool changed)
    {
        var clock=new Clock(); var store=new Store(); var provider=new Provider();
        var engine=new ObservationEngine(store,provider,clock);
        await engine.ImportAsync(Export("initial",1000),default);
        await engine.AskAsync("Player-test","Manual baseline",null,false,default);
        provider.Calls.Clear();
        clock.Seconds=1100;
        var snapshot=Export("reload",1100,new GameplayEvent(1,"session_ended","logout_or_reload",1098),
            new(2,"session_started","reload",1100));
        snapshot.Sections["character"].Data!["moneyCopper"]=12345;
        if(changed)snapshot.Sections["character"].Data!["level"]=15;
        await engine.ImportAsync(snapshot,default);
        Assert.False(ObservationEngine.AutomaticReady(store.State!,1114));
        clock.Seconds=1115;
        Assert.Equal(changed,ObservationEngine.AutomaticReady(store.State!,1115));
        if (changed) await engine.AskAsync("Player-test","ignored",null,true,default);
        Assert.Equal(changed?1:0,provider.Calls.Count);
        engine=new ObservationEngine(store,provider,clock);
        await engine.ImportAsync(snapshot with {ExportId="again",ObservedAt=1115},default);
        Assert.Null((await engine.PrepareAutomaticRefreshAsync("Player-test",default)).PendingAutomaticRefresh);
        Assert.False(ObservationEngine.AutomaticReady(store.State!,1200));
    }

    [Theory]
    [InlineData(4)]
    [InlineData(7)]
    public async Task IdleVisitStaysLocalEvenAfterTheOldLogoutDeadline(int bagChanges)
    {
        var clock=new Clock(); var store=new Store(); var provider=new Provider();
        var engine=new ObservationEngine(store,provider,clock);
        var events=new List<GameplayEvent>{new(1,"session_loaded","login",1000)};
        for (var i=0;i<bagChanges;i++) events.Add(new(i+2,"bag_gear_changed","carried-gear",1000+i));
        clock.Seconds=1010;
        await engine.ImportAsync(Export("idle",1010,events.ToArray()),default);
        Assert.False(ObservationEngine.AutomaticReady(store.State!,1050,true));
        clock.Seconds=1100;
        events.Add(new(events.Count+1,"session_ended","logout_or_reload",1100));
        await engine.ImportAsync(Export("saved",1100,events.ToArray()),default);
        engine=new ObservationEngine(store,provider,clock);
        foreach (var now in new[]{1160,1200,86400})
        {
            clock.Seconds=now;
            var state=await engine.PrepareAutomaticRefreshAsync("Player-test",default,true);
            Assert.Null(state.PendingAutomaticRefresh);
            Assert.False(ObservationEngine.AutomaticReady(state,now,true));
            await Assert.ThrowsAsync<ProviderRejectedException>(()=>engine.AskAsync("Player-test","automatic",null,true,default));
            Assert.Empty(state.AutomaticAttempts);
            Assert.Equal(events.Count,state.PendingEvents.Count);
        }
        Assert.Empty(provider.Calls);
    }

    [Fact]
    public async Task ConfirmedReloadCanRequestAnInitialPlanAfterQuietTime()
    {
        var clock = new Clock(); var store = new Store(); var provider = new Provider();
        var engine = new ObservationEngine(store, provider, clock);
        var ended = new GameplayEvent(1, "session_ended", "logout_or_reload", 1000);
        await engine.ImportAsync(Export("disk", 1000, ended), default);
        Assert.False(ObservationEngine.AutomaticReady(store.State!, 1018));
        Assert.False(ObservationEngine.AutomaticReady(store.State!, 1060));
        clock.Seconds = 1053;
        await engine.ImportAsync(Export("visual", 1053, ended, new(2, "session_started", "reload", 1016)), default);
        Assert.False(ObservationEngine.AutomaticReady(store.State!, 1067));
        clock.Seconds = 1068;
        await engine.AskAsync("Player-test", "ignored", null, true, default);
        Assert.Equal(2, Assert.Single(provider.Calls).Events.Count);
        Assert.False(ObservationEngine.AutomaticReady(store.State!, 1200));
    }

    [Fact]
    public async Task ReloadUnloadingLoadingAndQuestBurstShareTheQuietWindow()
    {
        var clock = new Clock(); var store = new Store(); var provider = new Provider();
        var engine = new ObservationEngine(store, provider, clock);
        var ended = new GameplayEvent(1, "session_ended", "lifecycle", 1000);
        await engine.ImportAsync(Export("unload", 1000, ended), default);
        Assert.True(PriorityScheduling.IsUnloadedSnapshot(store.State!));
        clock.Seconds = 1008;
        var started = new GameplayEvent(2, "session_started", "lifecycle", 1008);
        var quest = new GameplayEvent(3, "quest_turned_in", "quest", 1008);
        await engine.ImportAsync(Export("loaded", 1008, ended, started, quest), default);
        Assert.False(PriorityScheduling.IsUnloadedSnapshot(store.State!));
        Assert.False(ObservationEngine.AutomaticReady(store.State!, 1022));
        clock.Seconds = 1023;
        Assert.True(ObservationEngine.AutomaticReady(store.State!, 1023));
        await engine.AskAsync("Player-test", "ignored", null, true, default);
        Assert.Equal(3, Assert.Single(provider.Calls).Events.Count);
        Assert.Empty(store.State!.PendingEvents);
    }

    [Fact]
    public void AddonRecordsReloadOnceAndFinalizesLogoutWithoutClearedPlayerApis()
    {
        var lua = AddonTests.Runtime();
        lua.DoString("""
            clock=1000;collections=0;time=function()return clock end;UnitGUID=function()return 'Player-test'end
            AzerothAICompanionDB={schemaVersion=1,characters={['Player-test']={characterId='Player-test',collectContext=true}}}
            AzerothAICompanionExport='previous complete snapshot'
            A.VisualContext={UseSavedSnapshot=function(raw) capturedSavedSnapshot=raw end}
            A.collectors.location=function()return{zone='Fixture'}end
            A.Collect=function()collections=collections+1;A.sections={character={status='available',observedAt=clock,data={level=18,moneyCopper=12345}}}end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,k,v)self[k]=v end};return rootFrame end
            """);
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(
            TestRepository.Root, "addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');assert(collections==0)
            assert(capturedSavedSnapshot=='previous complete snapshot')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true);rootFrame.OnUpdate(rootFrame,1)
            local before=A.Json.decode(AzerothAICompanionExport)
            assert(#before.events==1 and before.events[1].kind=='session_started')
            rootFrame.OnEvent(rootFrame,'PLAYER_LEAVING_WORLD')
            A.Collect=function()error('No collection outside the world')end
            A.collectors.location=function()error('No location outside the world')end
            clock=1010;rootFrame.OnEvent(rootFrame,'PLAYER_LOGOUT')
            local final=A.Json.decode(AzerothAICompanionExport)
            assert(final.sections.character.observedAt==1000 and final.sections.character.data.moneyCopper==12345)
            assert(final.observedAt==1010 and final.collectorRevision>before.collectorRevision and not final.blocked)
            assert(#final.events==2 and final.events[2].kind=='session_ended')
            local saved=AzerothAICompanionExport;rootFrame.OnEvent(rootFrame,'PLAYER_LOGOUT');assert(AzerothAICompanionExport==saved)
            """);
    }

    private sealed class Capture(Func<System.Drawing.Bitmap?> read) : IVisualLocationCapture
    {
        public (System.Drawing.Bitmap? Image, string Status) Read(string directory) => (read(), "Generated frames only.");
    }

    [Theory]
    [InlineData("quest_turned_in")]
    [InlineData("quest_accepted")]
    [InlineData("level_changed")]
    public async Task MissingPagesRecoverOnThirdPassAndReleaseOnlyTheMatchingEventContext(string kind)
    {
        var clock = new Clock(); var store = new Store(); var provider = new Provider();
        var engine = new ObservationEngine(store, provider, clock);
        await engine.ImportAsync(Export("saved", 999), default);
        var random = new byte[6000]; new Random(91).NextBytes(random);
        var baseline = Export("base", 1000) with { CollectorRevision = 1 };
        baseline.Sections["fixture"] = new("available", 1000, new() { ["data"] = Convert.ToHexString(random) });
        var lua = AddonTests.Runtime();
        var root = TestRepository.Root;
        foreach (var file in new[] { "VisualLocation.lua", "VisualContext.lua" })
            lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(root, "addon/AzerothAICompanion_Collector", file)));
        lua.Globals["raw"] = JsonSerializer.Serialize(baseline, Protocol.Json);
        lua.DoString("clock=1000;time=function()return clock end;A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=0};value=A.Json.decode(raw);A.VisualContext.Prepare(value)");
        VisualContextPacket Packet(string expression)
        {
            lua.DoString("packet=" + expression);
            var table = lua.Globals.Get("packet").Table;
            return VisualContextPacket.Decode(Enumerable.Range(1, table.Length).Select(i => (byte)table.Get(i).Number).ToArray())!;
        }
        var first = Packet("A.VisualContext.NextPacket(false,true)");
        Assert.True(first.PageCount > 4);
        var changed = baseline with { ExportId = "changed", ObservedAt = 1060, CollectorRevision = 2,
            Sections = new(baseline.Sections) { ["character"] = new("available", 1060, new() { ["level"] = 18 }) },
            Events = [new(1, kind, "event", 1060)] };
        lua.Globals["raw"] = JsonSerializer.Serialize(changed, Protocol.Json);
        lua.DoString("clock=1060;value=A.Json.decode(raw);A.state.collectorSequence=1;A.VisualContext.Prepare(value)");
        clock.Seconds = 1060;
        var notice = PriorityEventNotice.Read(Packet("A.VisualContext.NextEventPacket(false)"), 1060);
        await engine.ObservePriorityAsync(notice, default);
        var assembler = new VisualContextAssembler(clock);
        Assert.Null(assembler.Accept(Packet("A.VisualContext.NextChangedPacket(false)"), ["Player-test"]));
        // Queue the complete delta as well as the earlier compact observation bundle.
        Assert.Null(assembler.Accept(Packet("A.VisualContext.NextChangedPacket(false)"), ["Player-test"]));
        // Lose page zero on both first passes while a replacement baseline is already pending.
        for (var index = 1; index < first.PageCount * 2; index++)
        {
            var page = Packet("A.VisualContext.NextPacket(false,true)");
            Assert.Equal(first.TransferHash, page.TransferHash);
            if (page.PageIndex != 0) Assert.Null(assembler.Accept(page, ["Player-test"]));
        }
        Assert.True(PriorityScheduling.ContextPending(store.State!));
        Assert.Empty(provider.Calls);
        var recoveredPage = Packet("A.VisualContext.NextPacket(false,true)");
        Assert.Equal(first.TransferHash, recoveredPage.TransferHash);
        var recovered = assembler.Accept(recoveredPage, ["Player-test"]);
        Assert.NotNull(recovered);
        Assert.Equal(2, recovered.CollectorRevision);
        await engine.ImportAsync(recovered, default);
        Assert.False(PriorityScheduling.ContextPending(store.State!));
        clock.Seconds = 1075;
        Assert.True(ObservationEngine.AutomaticReady(store.State!, clock.Seconds));
        await engine.AskAsync("Player-test", "ignored", null, true, default);
        Assert.Equal(kind, Assert.Single(Assert.Single(provider.Calls).Events).Kind);
        Assert.Equal(18, store.State!.Sections["character"].Data!["level"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public void ReceiverRecoversEveryPageDespiteDisplayTransitionGapsAtEverySupportedRate(int rate)
    {
        var random = new byte[4000]; new Random(42).NextBytes(random);
        var snapshot = Export("baseline", 1000);
        snapshot.Sections["fixture"] = new("available", 1000, new() { ["data"] = Convert.ToHexString(random) });
        var payload = VisualContextCompression.Encode(JsonSerializer.SerializeToUtf8Bytes(snapshot, Protocol.Json));
        var count = (payload.Length + 1023) / 1024;
        Assert.True(count > 3);
        var clock = new Clock(); double elapsed = 0;
        var capture = new Capture(() =>
        {
            // A sample on a display boundary sees only the transition gap.
            var displayTime=elapsed*rate;
            if (displayTime % 1 < .15) return null;
            var index = (int)displayTime % count;
            var page = new VisualContextPacket(VisualLocationPacket.HashCharacter("Player-test"), VisualLocationPacket.Checksum(payload),
                1000, clock.Seconds, payload.Length, (ushort)index, (ushort)count,
                payload.Skip(index * 1024).Take(1024).ToArray(), false,UpdatesPerSecond:rate);
            return VisualContextStripCodec.RenderFixture(page, 1);
        });
        var imports = new List<ObservationExport>();
        using var receiver = new VisualLocationReceiver(new(new() { EnableVisualLocationCapture = true, EnableVisualContextImport = true }),
            () => ["Player-test"], capture, clock, imports.Add);
        // Initial 250 ms discovery can miss a fast first page; the repeated baseline recovers it.
        for (; elapsed < count*2d/rate+.5; elapsed += receiver.CurrentPollInterval.TotalSeconds)
        { clock.Seconds = 1000 + (long)elapsed; receiver.Tick(); }
        Assert.Equal("baseline", Assert.Single(imports).ExportId);
        Assert.Equal(TimeSpan.FromTicks(VisualLocationReceiver.PollInterval.Ticks/rate),receiver.CurrentPollInterval);
    }
}
