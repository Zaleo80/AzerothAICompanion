using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using Microsoft.Extensions.Logging.Abstractions;

namespace AzerothAICompanion.Tests;

public sealed class VisualContextTests
{
    private const string Id = "Player-test";
    private sealed class Clock : TimeProvider
    {
        internal long Seconds = 1000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private static string Root => TestRepository.Root;
    private static ObservationExport Export()
    {
        var sections = ContextTests.Update().Sections;
        var random = new Random(42); var data = new byte[9000]; random.NextBytes(data);
        sections["fixture"] = new("available", 1000, new JsonObject { ["testData"] = Convert.ToHexString(data) });
        return new(2, Id, "test-session", "visual-test", 1000, sections, [], null, false);
    }
    private static List<VisualContextPacket> Pages(ObservationExport value)
    {
        var bytes = VisualContextCompression.Encode(JsonSerializer.SerializeToUtf8Bytes(value, Protocol.Json));
        var count = (ushort)((bytes.Length + VisualContextPacket.PayloadBytes - 1) / VisualContextPacket.PayloadBytes);
        return Enumerable.Range(0, count).Select(index => new VisualContextPacket(VisualLocationPacket.HashCharacter(value.CharacterId),
            VisualLocationPacket.Checksum(bytes), value.ObservedAt, 1000, bytes.Length, (ushort)index, count,
            bytes.Skip(index * VisualContextPacket.PayloadBytes).Take(VisualContextPacket.PayloadBytes).ToArray(), false)).ToList();
    }

    [Fact]
    public void LuaCompressionAndPagesMatchWindowsAndExcludeCoordinates()
    {
        var lua = AddonTests.Runtime();
        foreach (var file in new[] { "VisualContext.lua", "VisualLocation.lua" })
            lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector", file)));
        var value = Export() with { Telemetry = new("available", 1000,
            JsonNode.Parse("""{"mapId":1455,"minimapMapId":310,"zone":"Ironforge","x":0.2,"y":0.3,"facing":1.2,"moving":true}""")!.AsObject()) };
        var json = JsonSerializer.Serialize(value, Protocol.Json);
        lua.Globals["source"] = json;
        lua.DoString("""
            time=function() return 1000 end
            compressed=A.VisualContext.Compress(source)
            A.state={visualLocationEnabled=true,collectContext=true}
            A.VisualContext.Prepare(A.Json.decode(source))
            bytes=A.VisualContext.NextPacket(true)
            """);
        Assert.Equal(VisualContextCompression.Encode(Encoding.UTF8.GetBytes(json)), lua.Globals.Get("compressed").String.Select(c => (byte)c).ToArray());
        var assembler = new VisualContextAssembler(new Clock()); ObservationExport? restored = null;
        var first = lua.Globals.Get("bytes").Table;
        var packet = VisualContextPacket.Decode(Enumerable.Range(1, first.Length).Select(i => (byte)first.Get(i).Number).ToArray())!;
        Assert.True(packet.Blocked); Assert.Equal(packet.Encode(), VisualContextPacket.Decode(packet.Encode())!.Encode());
        restored = assembler.Accept(packet, [Id]);
        for (var index = 1; index < packet.PageCount; index++)
        {
            lua.DoString("bytes=A.VisualContext.NextPacket(false)"); var table = lua.Globals.Get("bytes").Table;
            var next = VisualContextPacket.Decode(Enumerable.Range(1, table.Length).Select(i => (byte)table.Get(i).Number).ToArray())!;
            restored = assembler.Accept(next, [Id]);
        }
        Assert.NotNull(restored); Assert.Null(restored.Telemetry); Assert.Null(restored.Map);
        Assert.Equal("Ironforge", restored.Sections["zone"].Data!["zone"]!.GetValue<string>());
        Assert.Equal(310, restored.Sections["zone"].Data!["minimapMapId"]!.GetValue<int>());
        Assert.Equal(1455, restored.Sections["zone"].Data!["mapId"]!.GetValue<int>());
        Assert.Null(restored.Sections["zone"].Data!["x"]); Assert.Null(restored.Sections["zone"].Data!["facing"]);
    }

    [Fact]
    public void BoundedCompressionRoundTripsUtf8RandomAndRepeatedDataAndRejectsInvalidCodes()
    {
        foreach (var value in new[] { "A", "ABABABAABABABA", string.Concat(Enumerable.Repeat("Quest complete — Testa é ⚒", 1000)) })
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            Assert.Equal(bytes, VisualContextCompression.Decode(VisualContextCompression.Encode(bytes)));
        }
        var random = new byte[60000]; new Random(42).NextBytes(random);
        Assert.Equal(random, VisualContextCompression.Decode(VisualContextCompression.Encode(random)));
        Assert.Throws<ProtocolException>(() => VisualContextCompression.Decode([1]));
        Assert.Throws<ProtocolException>(() => VisualContextCompression.Decode([255, 255]));
        Assert.Throws<ProtocolException>(() => VisualContextCompression.Decode([65, 0, 255, 255]));
    }

    [Fact]
    public void AssemblyRequiresEveryVerifiedPageAndUnambiguousIdentityAndDeduplicatesReplay()
    {
        var pages = Pages(Export()); Assert.True(pages.Count > 1);
        var assembler = new VisualContextAssembler(new Clock());
        Assert.Null(assembler.Accept(pages[0], [Id, Id]));
        Assert.Null(assembler.Accept(pages[0] with { EmittedAt = 996 }, [Id]));
        foreach (var packet in pages.Skip(1).Reverse()) Assert.Null(assembler.Accept(packet, [Id]));
        Assert.Equal(pages.Count - 1, assembler.ReceivedPages);
        var complete = assembler.Accept(pages[0], [Id]); Assert.NotNull(complete); Assert.Equal(Id, complete.CharacterId);
        Assert.Null(assembler.Accept(pages[0], [Id]));
        var damaged = pages[0].Encode(); damaged[100] ^= 1; Assert.Null(VisualContextPacket.Decode(damaged));
        assembler.Clear();
        foreach (var packet in pages) Assert.Null(assembler.Accept(packet with { TransferHash = packet.TransferHash + 1 }, [Id]));
        ObservationExport? recovered = null; foreach (var packet in pages) recovered = assembler.Accept(packet, [Id]);
        Assert.NotNull(recovered);
    }

    [Fact]
    public void DiscoveryRequiresACompleteFreshBaselineWithMatchingPlayerIdentityAndTimestamp()
    {
        var pages = Pages(Export());
        var assembler = new VisualContextAssembler(new Clock());
        foreach (var page in pages.Skip(1).Reverse()) Assert.Null(assembler.Accept(page, []));
        Assert.Equal(pages.Count - 1, assembler.ReceivedPages);
        var complete = assembler.Accept(pages[0], []);
        Assert.Equal(Id, complete?.CharacterId);
        // Importing the discovered identity must not permit the same transfer to replay.
        foreach (var page in pages) Assert.Null(assembler.Accept(page, [Id]));
        foreach (var mutate in new Func<VisualContextPacket, VisualContextPacket>[]
        {
            page => page with { CharacterHash = VisualLocationPacket.HashCharacter("Player-other") },
            page => page with { ObservedAt = 999 },
            page => page with { EmittedAt = 996 },
            page => page with { TransferHash = page.TransferHash + 1 },
            page => page with { IsDelta = true, BaseHash = 123 }
        })
        {
            assembler.Clear();
            foreach (var page in pages) Assert.Null(assembler.Accept(mutate(page), []));
        }
        assembler.Clear();
        foreach (var page in Pages(Export() with { CharacterId = ObservationEngine.GeneralChat }))
            Assert.Null(assembler.Accept(page, []));
    }

    private sealed class ContextCapture : IVisualLocationCapture
    {
        public int Calls;
        public VisualContextPacket? Page;
        public (System.Drawing.Bitmap?, string) Read(string directory)
        { Calls++; return (Page is null ? null : VisualContextStripCodec.RenderBinaryFixture(Page), "Generated context fixture only."); }
    }

    [Fact]
    public void ReceptionStatisticsShowCurrentPageAndDisplayRateAndExpireWithoutCapturing()
    {
        var clock = new Clock();
        var settings = new RuntimeSettings(new BridgeSettings { EnableVisualLocationCapture = true, EnableVisualContextImport = true });
        var pages = Pages(Export());
        var capture = new ContextCapture { Page = pages[4] with { UpdatesPerSecond = 2 } };
        using var receiver = new VisualLocationReceiver(settings, () => [Id], capture, clock);
        receiver.Tick();
        Assert.Equal($"FPS: 2 - Page: 5/{pages.Count}", receiver.ReadReception(Id).Display);
        Assert.Equal(new VisualReceptionStatistics(), receiver.ReadReception("Player-other"));
        capture.Page = pages[1] with { UpdatesPerSecond = 3 };
        receiver.Tick();
        Assert.Equal($"FPS: 3 - Page: 2/{pages.Count}", receiver.ReadReception(Id).Display);
        var calls = capture.Calls;
        clock.Seconds += 4;
        Assert.Equal("FPS: 0 - Page: --/--", receiver.ReadReception(Id).Display);
        Assert.Equal(calls, capture.Calls);
        clock.Seconds = 1000;
        settings.Current = settings.Current with { EnableVisualContextImport = false };
        Assert.Equal("FPS: 0 - Page: --/--", receiver.ReadReception(Id).Display);
        settings.Current = settings.Current with { EnableVisualContextImport = true, EnableVisualLocationCapture = false };
        receiver.Tick();
        Assert.Equal(new VisualReceptionStatistics(), receiver.ReadReception(Id));
        Assert.Equal(calls, capture.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NewlyLoggedInCharacterIsDiscoveredImportedAndSelectableWithoutDiskExport(bool existingCharacter)
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-discovery-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var store = new SqliteCharacterStore(directory); var provider = new NoProvider(); var clock = new Clock();
                var engine = new ObservationEngine(store, provider, clock);
                var settings = new RuntimeSettings(new BridgeSettings());
                using var worker = new BridgeWorker(settings, store, engine, NullLogger<BridgeWorker>.Instance);
                if (existingCharacter) worker.Characters["Player-other"] = new() { CharacterId = "Player-other" };
                using var view = new AdviceView(() => (null, "Fixture"), (_, _, _) => Task.FromResult("unused"),
                    states: () => worker.Characters.Values.ToList(), compact: true);
                VisualLocationReceiver? activeReceiver = null;
                using var shell = new MapForm(() => worker.Characters.Values.ToList(), directory,
                    existingCharacter ? "Player-other" : ObservationEngine.GeneralChat, companion: view,
                    readActiveCharacter: () => activeReceiver?.ActiveCharacterId);
                var capture = new ContextCapture(); var received = new List<ObservationExport>();
                using var receiver = new VisualLocationReceiver(settings, () => worker.Characters.Keys.ToArray(), capture, clock,
                    received.Add, worker.ObserveVisualBlocked);
                activeReceiver = receiver;
                var export = Export() with { Sections = ContextTests.Update().Sections };
                var pages = Pages(export); capture.Page = pages[0];
                receiver.Tick(); Assert.Equal(0, capture.Calls);
                settings.Current = settings.Current with { EnableVisualLocationCapture = true };
                foreach (var page in pages) { capture.Page = page; receiver.Tick(); }
                Assert.Empty(received);
                settings.Current = settings.Current with { EnableVisualContextImport = true, EnableVisualLocationCapture = false };
                var calls = capture.Calls; receiver.Tick(); Assert.Equal(calls, capture.Calls);
                settings.Current = settings.Current with { EnableVisualLocationCapture = true };
                foreach (var page in pages.SkipLast(1)) { capture.Page = page; receiver.Tick(); Assert.Null(receiver.ActiveCharacterId); }
                foreach (var page in pages) { capture.Page = page; receiver.Tick(); }
                var discovered = Assert.Single(received);
                Assert.Equal(Id, discovered.CharacterId); Assert.Null(receiver.Read(Id));
                Assert.Equal(Id, receiver.ActiveCharacterId);
                typeof(MapForm).GetMethod("RefreshVisualPosition", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(shell, null);
                Assert.Equal(existingCharacter ? "Player-other" : ObservationEngine.GeneralChat, view.SelectedCharacterId);
                worker.ImportVisualAsync(discovered, CancellationToken.None).GetAwaiter().GetResult();
                Assert.Equal(Id, worker.ImportedCharacter);
                Assert.True(worker.Characters.ContainsKey(Id));
                Assert.NotNull(store.LoadAsync(Id, CancellationToken.None).GetAwaiter().GetResult());
                typeof(MapForm).GetMethod("RefreshMap", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(shell, null);
                var selector = shell.MainMenuStrip!.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Single(item => item.Text == "Character")
                    .DropDownItems.OfType<System.Windows.Forms.ToolStripControlHost>().Single().Control as System.Windows.Forms.ComboBox;
                Assert.Equal(Id, (selector!.SelectedItem as CharacterChoice)?.Id);
                Assert.Equal(Id, view.SelectedCharacterId);
                Assert.True(receiver.ReceivingGameData(Id)); Assert.Equal(0, provider.Calls);
                settings.Current = settings.Current with { EnableVisualContextImport = false };
                Assert.Null(receiver.ActiveCharacterId);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(1)] [InlineData(1.5)] [InlineData(2)] [InlineData(2.5)] [InlineData(3)] [InlineData(5)]
    [InlineData(1.3333333)] [InlineData(1.75)] [InlineData(1.7777778)] [InlineData(2.1875)]
    public void DenseContextCellsDecodeAcrossDisplayScales(double size)
    {
        var packet = Pages(Export())[0];
        using var fixture = VisualContextStripCodec.RenderFixture(packet, size);
        var decoded = VisualContextStripCodec.Find(new VisualPixels(fixture));
        Assert.NotNull(decoded); Assert.Equal(packet.Encode(), decoded.Encode());
    }

    private sealed class NoProvider : IAdvisor
    {
        public int Calls;
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        { Calls++; throw new InvalidOperationException("No provider request is allowed while importing visual context."); }
    }
    [Fact]
    public async Task VisualImportsPreserveSavedMapAndNewestZoneAndOnlyQueueMajorEvents()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-context-" + Guid.NewGuid());
        try
        {
            var store = new SqliteCharacterStore(directory); var provider = new NoProvider(); var clock = new Clock();
            var engine = new ObservationEngine(store, provider, clock);
            var original = Export() with { Telemetry = new("available", 999, JsonNode.Parse("""{"mapId":1453,"zone":"Stormwind","x":0.2,"y":0.3}""")!.AsObject()) };
            var state = await engine.ImportAsync(original, CancellationToken.None);
            using var worker = new BridgeWorker(new RuntimeSettings(new BridgeSettings()), store, engine, NullLogger<BridgeWorker>.Instance);
            worker.Characters[Id] = state;
            var live = Export() with { ExportId = "new-visual", Events = [new(1, "quest_objectives_completed", "123", 1000, null, null)] };
            live.Sections["zone"] = new("available", 1000, new JsonObject { ["zone"] = "Ironforge", ["mapId"] = 1455 });
            await worker.ImportVisualAsync(live, CancellationToken.None);
            var imported = worker.Characters[Id]; Assert.Equal(state.Telemetry, imported.Telemetry);
            Assert.Equal("Ironforge", imported.Sections["zone"].Data!["zone"]!.GetValue<string>());
            Assert.Single(imported.PendingEvents); Assert.Equal(0, provider.Calls);
            await worker.ImportVisualAsync(live, CancellationToken.None); Assert.Single(worker.Characters[Id].PendingEvents);
            Assert.Null(worker.TakeLogin());
            var login = live with { ExportId = "login", ObservedAt = 1001, Events = [new(2, "session_loaded", "login", 1001)] };
            clock.Seconds = 1001;
            await worker.ImportVisualAsync(login, default);
            Assert.Equal(Id, worker.TakeLogin());
            Assert.Null(worker.TakeLogin());
            await worker.ImportVisualAsync(login with { ExportId = "repeated-login" }, default);
            Assert.Null(worker.TakeLogin());
            await worker.ImportVisualAsync(login with { ExportId = "logout", Events = [new(3, "session_ended", "logout_or_reload", 1001)] }, default);
            Assert.Null(worker.TakeLogin());
            Assert.Equal(0, provider.Calls);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
