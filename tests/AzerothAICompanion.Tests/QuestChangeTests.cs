using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using MoonSharp.Interpreter;
using Microsoft.Extensions.Logging.Abstractions;

namespace AzerothAICompanion.Tests;

public sealed class QuestChangeTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds = 1000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Provider : IAdvisor
    {
        public int Calls;
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        { Calls++; return Task.FromResult(new Recommendation("Updated", [], "fake")); }
    }
    private sealed class Capture(System.Drawing.Bitmap frame) : IVisualLocationCapture
    {
        public int Calls;
        public (System.Drawing.Bitmap? Image, string Status) Read(string directory)
        { Calls++; return ((System.Drawing.Bitmap)frame.Clone(), "Generated fixture only."); }
    }
    private static VisualContextPacket Packet(Script lua, string call)
    {
        lua.DoString("packet=" + call);
        var table = lua.Globals.Get("packet").Table;
        Assert.NotNull(table);
        return VisualContextPacket.Decode(Enumerable.Range(1, table.Length).Select(i => (byte)table.Get(i).Number).ToArray())!;
    }
    private static List<VisualContextPacket> Pages(object value, long at, bool delta = false, uint baseline = 0)
    {
        var bytes = VisualContextCompression.Encode(JsonSerializer.SerializeToUtf8Bytes(value, Protocol.Json));
        var count = (ushort)((bytes.Length + 1023) / 1024);
        return Enumerable.Range(0, count).Select(i => new VisualContextPacket(VisualLocationPacket.HashCharacter("Player-test"),
            VisualLocationPacket.Checksum(bytes), at, 1002, bytes.Length, (ushort)i, count,
            bytes.Skip(i * 1024).Take(1024).ToArray(), false, delta, baseline)).ToList();
    }
    private static ObservationExport Baseline() => new(2, "Player-test", "session", "base", 1000,
        ContextTests.Update().Sections, [], null, false, CollectorRevision: 1);
    private static VisualContextDelta Compact(string kind = "quest_turned_in", long revision = 3) => new(5, "quest-change",
        "Player-test", "session", "compact-" + revision, "base", 1001,
        new() { ["quests"] = new("available", 1001, new() { ["active"] = new JsonArray() }) }, [],
        [new(1, kind, "123", 1001)], false, CollectorRevision: revision);

    [Theory]
    [InlineData("quest_accepted")]
    [InlineData("quest_objectives_completed")]
    [InlineData("quest_turned_in")]
    [InlineData("quest_removed")]
    [InlineData("quest_objectives_reopened")]
    public void LuaSendsQuestBundleFirstAndBothCompleteDeltaAndRecoveryKeepProgressing(string kind)
    {
        var lua = VisualDeltaTests.Runtime();
        lua.Globals["kind"] = kind;
        lua.DoString("""
            clock=1000; time=function()return clock end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=0}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',collectorRevision=1,
                observedAt=clock,sections={client={status='available',observedAt=clock,data={flavor='Forever',version='1.60.1',build='71139'}},
                    character={status='available',observedAt=clock,data={level=17}},
                    quests={status='available',observedAt=clock,data={active={{id=123,complete=false}}}},
                    bulk={status='available',observedAt=clock,data={rows={}}}},events={},blocked=false}
            for i=1,2000 do value.sections.bulk.data.rows[i]='Observed item '..i end
            A.VisualContext.Prepare(value)
            """);
        var clock = new Clock(); var assembler = new VisualContextAssembler(clock);
        var first = Packet(lua, "A.VisualContext.NextPacket(false,true)");
        Assert.True(first.PageCount > 4);
        assembler.Accept(first, ["Player-test"]);
        ObservationExport? baseline = null;
        for (var i = 1; i < first.PageCount; i++) baseline = assembler.Accept(Packet(lua, "A.VisualContext.NextPacket(false,true)"), ["Player-test"]);
        Assert.NotNull(baseline);
        // Begin a repeat; the change must not interrupt this independent recovery stream.
        Assert.Equal(0, Packet(lua, "A.VisualContext.NextPacket(false,true)").PageIndex);
        lua.DoString("""
            clock=1001; value.exportId='changed'; value.observedAt=clock; value.collectorRevision=2
            value.sections.quests={status='available',observedAt=clock,data={active={{id=123,complete=true}}}}
            value.sections.character={status='available',observedAt=clock,data={level=18}}
            value.sections.bulk={status='available',observedAt=clock,data={rows={}}}
            for i=1,2000 do value.sections.bulk.data.rows[i]='Changed inventory item '..i end
            value.events={{sequence=1,kind=kind,key='123',observedAt=clock},
                {sequence=2,kind='level_changed',key='level',observedAt=clock,current=18}}
            A.state.collectorSequence=2; A.VisualContext.Prepare(value)
            """);
        clock.Seconds = 1001;
        var questPage = Packet(lua, "A.VisualContext.NextChangedPacket(false)");
        var quest = assembler.Accept(questPage, ["Player-test"]);
        Assert.NotNull(quest); Assert.True(quest.IsQuestChange);
        Assert.Equal(kind, Assert.Single(quest.Events).Kind);
        Assert.True(quest.Sections["quests"].Data!["active"]![0]!["complete"]!.GetValue<bool>());
        var normalPage = Packet(lua, "A.VisualContext.NextChangedPacket(false)");
        Assert.True(normalPage.TotalBytes > questPage.TotalBytes * 4);
        Assert.NotEqual(questPage.TransferHash, normalPage.TransferHash);
        Assert.Equal(1, Packet(lua, "A.VisualContext.NextPacket(false,true)").PageIndex);
        Assert.Null(assembler.Accept(normalPage, ["Player-test"]));
        ObservationExport? complete = null;
        for (var i = 0; i < normalPage.PageCount * 2 && complete is null; i++)
            complete = assembler.Accept(Packet(lua, "A.VisualContext.NextChangedPacket(false)"), ["Player-test"]);
        Assert.NotNull(complete); Assert.False(complete.IsQuestChange);
        Assert.Equal(18, complete.Sections["character"].Data!["level"]!.GetValue<int>());
        Assert.Equal(2, complete.Events.Count);
        Assert.Equal(2, complete.CollectorRevision);
        lua.DoString("""
            -- New quest events on every tick must still reserve every other changes page.
            for i=3,10 do
                value.collectorRevision=i;value.exportId='burst-'..i
                value.events[#value.events+1]={sequence=i,kind=kind,key='123',observedAt=clock}
                A.state.collectorSequence=i;A.VisualContext.Prepare(value)
                packet=A.VisualContext.NextChangedPacket(false)
                if i%2==0 then normal=packet end
            end
            """);
        var table = lua.Globals.Get("normal").Table;
        var reserved = VisualContextPacket.Decode(Enumerable.Range(1, table.Length).Select(i => (byte)table.Get(i).Number).ToArray())!;
        Assert.True(reserved.PageCount > 4); Assert.Equal(3, reserved.PageIndex);
    }

    [Fact]
    public void BudgetedWorkerPublishesQuestBundleBeforeCompressingUnrelatedChanges()
    {
        var lua = VisualDeltaTests.Runtime();
        lua.DoString("""
            clock=1000; time=function()return clock end; debugprofilestop=function()return 0 end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=0}
            value={schemaVersion=2,characterId='Player-test',sessionId='session',exportId='base',collectorRevision=1,
                observedAt=clock,sections={quests={status='available',observedAt=clock,data={active={}}}},events={},blocked=false}
            A.VisualContext.Prepare(value); A.VisualContext.NextPacket(false,true)
            clock=1001; value.observedAt=clock; value.exportId='changed'; value.collectorRevision=2
            value.sections.bulk={status='available',observedAt=clock,data={rows={}}}
            for i=1,10000 do value.sections.bulk.data.rows[i]='Unrelated inventory row '..i end
            value.events={{sequence=1,kind='quest_accepted',key='123',observedAt=clock}}
            A.state.collectorSequence=1
            local compress=A.VisualContext.Compress; normalStarted=false
            A.VisualContext.Compress=function(input)
                if input:find('"schemaVersion":3',1,true) then normalStarted=true end
                return compress(input)
            end
            A.VisualContext.Queue(value)
            for i=1,1000 do
                A.VisualContext.Update()
                packet=A.VisualContext.NextChangedPacket(false)
                if packet then break end
            end
            assert(packet and not normalStarted, 'Quest bundle was held behind unrelated context work')
            assert(not A.workActive)
            """);
    }

    [Fact]
    public void CompactBundleRequiresEveryPageAndExactBaselineWithoutReplacingStartupRecovery()
    {
        var baseline = Baseline(); var full = Pages(baseline, 1000);
        var compact = Compact();
        compact.Sections["quests"].Data!["fixture"] = Convert.ToHexString(Enumerable.Range(0, 10000).Select(i => (byte)(i * i + i / 13)).ToArray());
        var pages = Pages(compact, 1001, true, full[0].TransferHash);
        Assert.True(pages.Count > 1);
        var assembler = new VisualContextAssembler(new Clock { Seconds = 1002 });
        foreach (var page in pages.AsEnumerable().Reverse()) Assert.Null(assembler.Accept(page, ["Player-test"]));
        ObservationExport? recovered = null;
        foreach (var page in full) recovered = assembler.Accept(page, ["Player-test"]);
        Assert.NotNull(recovered); Assert.False(recovered.IsQuestChange); Assert.Equal("base", recovered.ExportId);
        foreach (var page in pages.Skip(1)) Assert.Null(assembler.Accept(page, ["Player-test"]));
        var quest = assembler.Accept(pages[0], ["Player-test"]);
        Assert.NotNull(quest); Assert.True(quest.IsQuestChange);
        Assert.Null(assembler.Accept(pages[0], ["Player-test"]));
        assembler.Clear();
        foreach (var page in full) assembler.Accept(page, ["Player-test"]);
        foreach (var page in pages) Assert.Null(assembler.Accept(page with { BaseHash = 123 }, ["Player-test"]));
        assembler.Clear();
        foreach (var page in pages) Assert.Null(assembler.Accept(page, [])); // A compact bundle cannot discover a character.
    }

    [Fact]
    public void CompactSchemaRejectsUnrelatedDataEventsIdentityAndRevisionChanges()
    {
        var baseline = Baseline(); var compact = Compact();
        var invalid = new[]
        {
            compact with { BaseExportId = "other" }, compact with { SessionId = "other" },
            compact with { CharacterId = "Player-other" }, compact with { CollectorRevision = 1 },
            compact with { Sections = new() { ["inventory"] = compact.Sections["quests"] } },
            compact with { RemovedSections = ["character"] }, compact with { ReplaceMap = true },
            compact with { ReplaceDiagnostics = true }, compact with { Events = [new(1,"level_changed","level",1001)] },
            compact with { Events = [] }, compact with { Events = [compact.Events[0], compact.Events[0]] }
        };
        foreach (var value in invalid)
            Assert.Throws<ProtocolException>(() => VisualContextDelta.Apply(JsonSerializer.Serialize(value, Protocol.Json), baseline));
        var valid = VisualContextDelta.Apply(JsonSerializer.Serialize(compact, Protocol.Json), baseline);
        Assert.True(valid.IsQuestChange);
        Assert.False(ObservationProtocol.Read(JsonSerializer.Serialize(valid, Protocol.Json)).IsQuestChange);
    }

    [Fact]
    public void ReceiverAcceptsGeneratedCompactPixelsOnlyWithBothExistingOptIns()
    {
        var clock = new Clock { Seconds = 1002 }; var baseline = JsonSerializer.Serialize(Baseline(), Protocol.Json);
        var page = Assert.Single(Pages(Compact(), 1001, true,
            VisualLocationPacket.Checksum(System.Text.Encoding.UTF8.GetBytes(baseline))));
        using var bitmap = VisualContextStripCodec.RenderFixture(page, 1, VisualContextChannel.Changes);
        var capture = new Capture(bitmap); var settings = new RuntimeSettings(new BridgeSettings());
        var received = new List<ObservationExport>();
        using var receiver = new VisualLocationReceiver(settings, () => ["Player-test"], capture, clock,
            contextReceived: received.Add, savedContext: () => [baseline]);
        receiver.Tick(); Assert.Equal(0, capture.Calls); Assert.Empty(received);
        settings.Current = settings.Current with { EnableVisualLocationCapture = true };
        receiver.Tick(); Assert.Empty(received);
        settings.Current = settings.Current with { EnableVisualContextImport = true };
        receiver.Tick();
        Assert.True(Assert.Single(received).IsQuestChange);
        receiver.Tick(); Assert.Single(received);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkerKeepsCompleteAndCompactImportsSeparateAndEstablishesSessionFirst(bool sectionChange)
    {
        var directory = Path.Combine(Path.GetTempPath(), "quest-queue-" + Guid.NewGuid());
        try
        {
            var clock = new Clock { Seconds = 1002 }; var store = new SqliteCharacterStore(directory); var provider = new Provider();
            var engine = new ObservationEngine(store, provider, clock); var baseline = Baseline();
            var delta = sectionChange ? Compact() with { SchemaVersion=6, Type="section-change" } : Compact();
            var compact = VisualContextDelta.Apply(JsonSerializer.Serialize(delta, Protocol.Json), baseline);
            var settings = new RuntimeSettings(new BridgeSettings { EnableVisualContextImport = true });
            using var worker = new BridgeWorker(settings, store, engine, NullLogger<BridgeWorker>.Instance);
            worker.QueueVisualContext(compact); worker.QueueVisualContext(baseline);
            await worker.ImportPendingVisualAsync(default);
            var state = worker.Characters["Player-test"];
            Assert.Equal(1, state.CollectorRevision); Assert.Equal(3, state.QuestContextRevision);
            Assert.Single(state.History); Assert.True(PriorityScheduling.ContextPending(state));
            worker.QueueVisualContext(compact);
            worker.QueueVisualContext(baseline with { CollectorRevision = 3, ObservedAt = 1001, ExportId = "complete", Events = compact.Events });
            await worker.ImportPendingVisualAsync(default);
            state = worker.Characters["Player-test"];
            Assert.Equal(3, state.CollectorRevision); Assert.Single(state.History);
            Assert.False(PriorityScheduling.ContextPending(state)); Assert.Equal(0, provider.Calls);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task QuestProgressPersistsBeforeCompleteContextWithoutRegressingOtherSectionsOrBypassingQuietPeriod()
    {
        var directory = Path.Combine(Path.GetTempPath(), "quest-change-" + Guid.NewGuid());
        try
        {
            var clock = new Clock(); var store = new SqliteCharacterStore(directory); var provider = new Provider();
            var engine = new ObservationEngine(store, provider, clock); var baseline = Baseline();
            baseline.Sections["character"] = new("available", 1000, new() { ["level"] = 17 });
            await engine.ImportAsync(baseline, default);
            var intermediate = baseline with { ExportId = "intermediate", CollectorRevision = 2,
                Sections = new(baseline.Sections) { ["character"] = new("available", 1000, new() { ["level"] = 18 }) } };
            var state = await engine.ImportAsync(intermediate, default);
            state = state with { Advice = new(NextSteps: "1. Turn in the quest."), AssessedAt = 1000 };
            var checkKey = NextStepChecklist.Key(state, 1, "Turn in the quest.");
            state = state with { NextStepChecks = [new(checkKey, 1, "Turn in the quest.", 1000, [new(123,"TurnIn")])] };
            await store.SaveAsync(state, default);
            var partial = VisualContextDelta.Apply(JsonSerializer.Serialize(Compact(), Protocol.Json), baseline);
            clock.Seconds = 1001; state = await engine.ImportAsync(partial, default);
            Assert.Empty(state.Sections["quests"].Data!["active"]!.AsArray());
            Assert.Equal(18, state.Sections["character"].Data!["level"]!.GetValue<int>());
            Assert.Equal("intermediate", state.LastExportId); Assert.Equal(1000, state.ExportedAt);
            Assert.Equal(1001, state.ImportedAt); Assert.Equal(2, state.CollectorRevision); Assert.Equal(3, state.QuestContextRevision);
            Assert.Single(state.History); Assert.Single(state.PendingEvents); Assert.Equal(1001, state.PendingEvents[0].ReceivedAt);
            Assert.True(PriorityScheduling.ContextPending(state)); Assert.False(ObservationEngine.AutomaticReady(state, 1100));
            state = (await store.LoadAsync("Player-test", default))!;
            Assert.Equal("Observed", state.NextStepChecks.Single(c => c.Key == checkKey).CompletionSource);
            Assert.Equal(0, provider.Calls);
            engine = new ObservationEngine(new SqliteCharacterStore(directory), provider, clock);
            state = (await engine.ReadAsync("Player-test", default))!;
            Assert.True(PriorityScheduling.ContextPending(state));
            await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync("Player-test", "Update advice", null, false, default));
            Assert.Equal(state.Version, (await engine.ImportAsync(partial, default)).Version);
            Assert.Equal(state.Version, (await engine.ImportAsync(intermediate with { ExportId = "older-full", ObservedAt = 1001 }, default)).Version);
            var complete = baseline with { ExportId = "complete", CollectorRevision = 3, ObservedAt = 1001,
                Sections = new(state.Sections), Events = partial.Events };
            clock.Seconds = 1002; state = await engine.ImportAsync(complete, default);
            Assert.False(PriorityScheduling.ContextPending(state)); Assert.Single(state.History); Assert.Single(state.PendingEvents);
            Assert.False(ObservationEngine.AutomaticReady(state, 1015)); Assert.True(ObservationEngine.AutomaticReady(state, 1016));
            Assert.Equal(0, provider.Calls);
            clock.Seconds = 1008;
            var nextCompact = Compact("quest_accepted", 4) with { ObservedAt = 1008,
                Events = [..partial.Events, new(2,"quest_accepted","124",1008)] };
            state = await engine.ImportAsync(VisualContextDelta.Apply(JsonSerializer.Serialize(nextCompact, Protocol.Json), baseline), default);
            Assert.Equal(2, state.PendingEvents.Count); Assert.True(PriorityScheduling.ContextPending(state));
            complete = complete with { ExportId = "complete-4", CollectorRevision = 4, ObservedAt = 1008, Events = nextCompact.Events };
            state = await engine.ImportAsync(complete, default);
            Assert.False(ObservationEngine.AutomaticReady(state, 1022)); Assert.True(ObservationEngine.AutomaticReady(state, 1023));
            var newSession = complete with { SessionId = "next-session", ExportId = "new-session", CollectorRevision = 1, ObservedAt = 1008 };
            state = await engine.ImportAsync(newSession, default);
            Assert.Equal(0, state.QuestContextRevision);
            Assert.Equal("next-session", (await engine.ImportAsync(partial, default)).SessionId);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
