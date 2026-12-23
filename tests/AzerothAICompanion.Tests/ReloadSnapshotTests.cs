using System.Text;
using System.Text.Json;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using Microsoft.Extensions.Logging.Abstractions;
using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class ReloadSnapshotTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds = 1001;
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
        public readonly List<ContextUpdate> Calls = [];
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        { Calls.Add(update); return Task.FromResult(new Recommendation("Updated.", [], "fake")); }
    }
    private sealed class Capture : IVisualLocationCapture
    {
        public VisualContextPacket? Page;
        public int Calls;
        public (System.Drawing.Bitmap?, string) Read(string directory)
        {
            Calls++;
            return (Page is null ? null : VisualContextStripCodec.RenderBinaryFixture(Page), "Generated frames only.");
        }
    }
    private static Script Reload(bool change = false, bool budgeted = false)
    {
        var lua = VisualDeltaTests.Runtime();
        var random = new byte[9000]; new Random(76).NextBytes(random);
        var sections = ContextTests.Update().Sections;
        sections["bulk"] = new("available", 1000, new() { ["data"] = Convert.ToHexString(random) });
        sections["empty"] = new("available", 1000, new());
        var saved = new ObservationExport(2, "Player-test", "session", "saved", 1000, sections,
            [new(1, "session_ended", "reload", 1000)], null, false, CollectorRevision: 10);
        lua.Globals["source"] = JsonSerializer.Serialize(saved, Protocol.Json);
        lua.Globals["change"] = change;
        lua.DoString("""
            clock=1001;time=function()return clock end
            A.state={visualLocationEnabled=true,collectContext=true,collectorSequence=2}
            value=A.Json.decode(source)
            saved=A.Json.encode(value)
            A.VisualContext.UseSavedSnapshot(saved)
            value.observedAt=clock;value.exportId='loaded';value.collectorRevision=11
            -- Observation timestamps alone must not resend identical sections, including empty objects.
            for _,section in pairs(value.sections) do section.observedAt=clock end
            value.events[2]={sequence=2,kind='session_started',key='reload',observedAt=clock}
            if change then
                value.sections.quests={status='available',observedAt=clock,data={active={},details=value.sections.bulk.data.data}}
                value.events[3]={sequence=3,kind='quest_turned_in',key='123',observedAt=clock}
                A.state.collectorSequence=3
            end
            """);
        if (budgeted)
            lua.DoString("""
                A.VisualContext.Queue(value)
                for i=1,3000 do
                    A.VisualContext.Update()
                end
                assert(A.VisualContext.NextPacket(false,true), 'SavedVariables changes were not published')
                """);
        else lua.DoString("A.VisualContext.Prepare(value)");
        return lua;
    }
    private static VisualContextPacket Packet(Script lua, string expression)
    {
        lua.DoString("packet=" + expression);
        var table = lua.Globals.Get("packet").Table;
        Assert.NotNull(table);
        return VisualContextPacket.Decode(Enumerable.Range(1, table.Length).Select(i => (byte)table.Get(i).Number).ToArray())!;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReloadReusesCompleteDiskSnapshotAndWaitsOnlyForActualChanges(bool change, bool budgeted)
    {
        var lua = Reload(change, budgeted);
        var json = lua.Globals.Get("saved").String;
        var clock = new Clock(); var store = new Store(); var provider = new Provider();
        var engine = new ObservationEngine(store, provider, clock);
        await engine.ImportAsync(ObservationProtocol.Read(json), default);
        var notice = PriorityEventNotice.Read(Packet(lua, "A.VisualContext.NextEventPacket(false)"), clock.Seconds);
        await engine.ObservePriorityAsync(notice, default);
        Assert.True(PriorityScheduling.ContextPending(store.State!));
        var assembler = new VisualContextAssembler(clock);
        Assert.Null(assembler.SeedSavedSnapshot(json));
        // The primary channel carries only changes relative to the exact file snapshot.
        var page = Packet(lua, "A.VisualContext.NextPacket(false,true)");
        Assert.True(page.IsDelta);
        Assert.Equal(VisualLocationPacket.Checksum(Encoding.UTF8.GetBytes(json)), page.BaseHash);
        Assert.Equal(!change, page.PageCount == 1);
        ObservationExport? restored = null;
        var maximumPages = page.PageCount + 1;
        for (var index = 0; index < maximumPages && restored is null; index++)
        {
            if (index > 0) page = Packet(lua, "A.VisualContext.NextPacket(false,true)");
            var received = assembler.Accept(page, ["Player-test"]);
            if (received is { IsQuestChange: true })
            {
                await engine.ImportAsync(received, default);
                Assert.Empty(store.State!.Sections["quests"].Data!["active"]!.AsArray());
            }
            else restored = received;
            if (restored is not null) break;
            Assert.True(PriorityScheduling.ContextPending(store.State!));
            Assert.False(ObservationEngine.AutomaticReady(store.State!, 1020));
        }
        Assert.NotNull(restored);
        await engine.ImportAsync(restored, default);
        Assert.False(PriorityScheduling.ContextPending(store.State!));
        Assert.Equal(9000 * 2, restored.Sections["bulk"].Data!["data"]!.GetValue<string>().Length);
        Assert.Equal(1000, restored.Sections["bulk"].ObservedAt);
        Assert.Empty(restored.Sections["empty"].Data!);
        Assert.Equal(change, restored.Sections.ContainsKey("quests"));
        Assert.False(ObservationEngine.AutomaticReady(store.State!, 1015));
        clock.Seconds = 1016;
        Assert.True(ObservationEngine.AutomaticReady(store.State!, clock.Seconds));
        await engine.AskAsync("Player-test", "ignored", null, true, default);
        Assert.Equal(change ? 3 : 2, Assert.Single(provider.Calls).Events.Count);
        Assert.Empty(store.State!.PendingEvents);

        // A restart and repeated compact transfer cannot duplicate lifecycle assessments.
        engine = new ObservationEngine(store, provider, clock);
        await engine.ImportAsync(restored, default);
        Assert.False(ObservationEngine.AutomaticReady(store.State!, 1050));
        await engine.ObservePriorityAsync(notice with { Sequence = notice.Sequence + 1, Kind = "equipment_changed", ContextRevision = 12,
            EventAt = 1016, ObservedAt = 1016 }, default);
        Assert.True(PriorityScheduling.ContextPending(store.State!));
        Assert.False(ObservationEngine.AutomaticReady(store.State!, 1050));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactSavedBaselineRecoversWhetherDiskOrDeltaArrivesFirst(bool seedFirst)
    {
        var lua = Reload(); var json = lua.Globals.Get("saved").String;
        var page = Packet(lua, "A.VisualContext.NextPacket(false,true)");
        var assembler = new VisualContextAssembler(new Clock());
        if (seedFirst) Assert.Null(assembler.SeedSavedSnapshot(json));
        var restored = assembler.Accept(page, ["Player-test"]);
        if (!seedFirst)
        {
            Assert.Null(restored);
            // Same identity/export ID with different bytes must not satisfy the baseline hash.
            Assert.Null(assembler.SeedSavedSnapshot(json + " "));
            restored = assembler.SeedSavedSnapshot(json);
        }
        Assert.NotNull(restored);
        Assert.Equal(11, restored.CollectorRevision);
        Assert.Equal("session_started", restored.Events.Last().Kind);
        Assert.Null(assembler.Accept(page, ["Player-test"]));
        Assert.Null(assembler.SeedSavedSnapshot(json));
        assembler.Clear();
        Assert.Null(assembler.Accept(page, ["Player-test"]));
        var expired = new VisualContextAssembler(new Clock { Seconds = 1361 });
        Assert.Null(expired.SeedSavedSnapshot(json));
        Assert.Null(expired.Accept(page with { EmittedAt = 1361, ObservedAt = 1361 }, ["Player-test"]));
    }

    [Fact]
    public void BankLogoutKeepsTheMainCharactersExactAnchorForReturnAfterDesktopRestart()
    {
        var sender = Reload();
        var main = sender.Globals.Get("saved").String;
        var bank = JsonSerializer.Serialize(ObservationProtocol.Read(main) with
            { CharacterId = "Player-bank", SessionId = "bank", ExportId = "bank-save" }, Protocol.Json);
        var lua = AddonTests.Runtime();
        lua.Globals["main"] = main;
        lua.Globals["bank"] = bank;
        lua.DoString("""
            time=function()return 1000 end
            UnitGUID=function()return current end
            SlashCmdList={}
            function CreateFrame()frame={RegisterEvent=function()end,SetScript=function(self,k,v)self[k]=v end};return frame end
            A.VisualContext={UseSavedSnapshot=function(raw) selected=raw end}
            AzerothAICompanionDB={schemaVersion=1,exportOwner='Player-test',characters={
                ['Player-test']={characterId='Player-test',collectContext=true,collectorSession='session'},
                ['Player-bank']={characterId='Player-bank',collectContext=true,collectorSession='bank'}}}
            current='Player-bank';AzerothAICompanionExport=main
            """);
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(
            TestRepository.Root, "addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            frame.OnEvent(frame,'PLAYER_LOGIN')
            assert(selected==nil)
            archived=AzerothAICompanionDB.characters['Player-test'].visualBaseline
            assert(archived==main)
            AzerothAICompanionExport=bank
            current='Player-test'
            frame.OnEvent(frame,'PLAYER_LOGIN')
            assert(selected==main and AzerothAICompanionDB.characters['Player-bank'].visualBaseline==bank)
            """);
        static string Quote(string raw) => "\"" + raw.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n","\\n").Replace("\r","\\r") + "\"";
        var file = "AzerothAICompanionDB = {\n  [\"visualBaseline\"] = " + Quote(lua.Globals.Get("archived").String)
            + ",\n}\nAzerothAICompanionExport = " + Quote(bank);
        var saved = LuaExchange.ReadVisualBaselines(file).Append(LuaExchange.ReadExport(file)).ToArray();
        var capture = new Capture { Page = Packet(sender, "A.VisualContext.NextPacket(false,true)") };
        var received = new List<ObservationExport>();
        using var receiver = new VisualLocationReceiver(new(new BridgeSettings().WithCompanionEnabled()),
            () => ["Player-test", "Player-bank"], capture, new Clock(), received.Add, savedContext: () => saved);
        receiver.Tick();
        var result = Assert.Single(received);
        Assert.Equal("Player-test", result.CharacterId);
        Assert.Equal(11, result.CollectorRevision);
        Assert.Equal("Player-test", receiver.ActiveCharacterId);
    }

    [Fact]
    public async Task WorkerAndOptedInReceiverReuseTheActualSavedFileWithoutRecoveryPages()
    {
        var lua = Reload(); var json = lua.Globals.Get("saved").String;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-reload-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "AzerothAICompanion.lua");
            await File.WriteAllTextAsync(path, "AzerothAICompanionExport = \"" + json.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"\n");
            var settings = new RuntimeSettings(new() { SavedVariablesPath = path, StateDirectory = directory });
            var clock = new Clock(); var provider = new Provider(); var store = new SqliteCharacterStore(directory);
            var engine = new ObservationEngine(store, provider, clock);
            using var worker = new BridgeWorker(settings, store, engine, NullLogger<BridgeWorker>.Instance);
            await worker.ImportOnceAsync(default);
            Assert.Equal(json, Assert.Single(worker.SavedContexts));
            var capture = new Capture { Page = Packet(lua, "A.VisualContext.NextPacket(false,true)") };
            var received = new List<ObservationExport>();
            var blockers = new List<(string Id, bool Blocked, long At)>();
            using var receiver = new VisualLocationReceiver(settings, () => worker.Characters.Keys.ToArray(), capture, clock,
                received.Add, (id,blocked,at) => blockers.Add((id,blocked,at)), savedContext: () => worker.SavedContexts);
            receiver.Tick(); Assert.Equal(0, capture.Calls);
            settings.Current = settings.Current with { EnableVisualLocationCapture = true };
            receiver.Tick(); Assert.Empty(received);
            settings.Current = settings.Current with { EnableVisualContextImport = true };
            receiver.Tick();
            var restored = Assert.Single(received);
            Assert.Equal(("Player-test",false,1001L),Assert.Single(blockers));
            receiver.Tick(); Assert.Single(received); Assert.Equal(2,blockers.Count);
            await worker.ImportVisualAsync(restored, default);
            Assert.Equal(11, worker.Characters["Player-test"].CollectorRevision);
            Assert.Equal(2, worker.Characters["Player-test"].PendingEvents.Count);
            Assert.Empty(provider.Calls);
            await worker.ImportOnceAsync(default);
            Assert.Equal(11, worker.Characters["Player-test"].CollectorRevision);
            using var restartedWorker = new BridgeWorker(settings, store, engine, NullLogger<BridgeWorker>.Instance);
            restartedWorker.Characters["Player-test"] = worker.Characters["Player-test"];
            await restartedWorker.ImportOnceAsync(default);
            Assert.Equal(json,Assert.Single(restartedWorker.SavedContexts));
            Assert.Equal(11,restartedWorker.Characters["Player-test"].CollectorRevision);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
    }
}
