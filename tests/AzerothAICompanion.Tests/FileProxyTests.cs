using System.Text.Json;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using Microsoft.Extensions.Logging.Abstractions;
namespace AzerothAICompanion.Tests;
public sealed class FileProxyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequestsReachProviderDespiteLegacySharingOptOut(bool characterContext)
    {
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-sharing-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "Settings.json");
            await File.WriteAllTextAsync(path, """{"allowContextSharing":false,"automaticAdvice":false}""");
            var settings = BridgeSettings.Load(path) with { StateDirectory = root };
            var store = new SqliteCharacterStore(root);
            var advisor = new Advisor();
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            using var worker = new BridgeWorker(new RuntimeSettings(settings), store, engine, NullLogger<BridgeWorker>.Instance);
            var id = ObservationEngine.GeneralChat;
            if (characterContext)
            {
                var update = ContextTests.Update();
                id = update.CharacterId;
                await engine.ImportAsync(new ObservationExport(2, id, update.SessionId, "sharing-test",
                    update.ObservedAt, update.Sections, [], null, false), CancellationToken.None);
            }
            var receipt = await worker.AskAsync(id, "What should I do next?", null, false, CancellationToken.None);
            Assert.Equal("test", receipt.Text);
            Assert.Equal(1, advisor.Calls);
            Assert.Equal(characterContext, advisor.HadCharacterContext);
            Assert.True(settings.AutomaticAdvice);
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneWayTransportImportsWithoutCallingAiOrWritingGameFiles(bool discover)
    {
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-proxy-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        var game = Path.Combine(root, "_forever_");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, ".flavor.info"), "Product Flavor!STRING:0\nwowf\n");
        File.WriteAllText(Path.Combine(game, "Wow.exe"), "");
        var other = Path.Combine(root, "other", "_forever_");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, ".flavor.info"), "wowfake");
        File.WriteAllText(Path.Combine(other, "Wow.exe"), "");
        Assert.Equal(game, Assert.Single(BundledAssets.FindGames([other, root, game])));
        var folder = Path.Combine(game, "WTF", "Account", "test", "SavedVariables");
        var path = Path.Combine(folder, "AzerothAICompanion.lua");
        var inbox = Path.Combine(root, "BridgeInbox.lua");
        await File.WriteAllTextAsync(inbox, "-- must remain unchanged");
        var settings = new BridgeSettings { GameDirectory = game, SavedVariablesPath = discover ? "" : path, StateDirectory = Path.Combine(root, "state") };
        var store = new SqliteCharacterStore(settings.StateDirectory);
        var advisor = new Advisor();
        var engine = new ObservationEngine(store, advisor, TimeProvider.System);
        using var worker = new BridgeWorker(new RuntimeSettings(settings), store, engine, NullLogger<BridgeWorker>.Instance);
        try
        {
            var update = ContextTests.Update();
            var json = JsonSerializer.Serialize(update, Protocol.Json);
            var file = "AzerothAICompanionExport = \"" + json.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"\n";
            await worker.ImportOnceAsync(default);
            Assert.Empty(worker.Characters);
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(path, file);
            await worker.ImportOnceAsync(CancellationToken.None);
            await worker.ImportOnceAsync(CancellationToken.None);
            Assert.Single(worker.Characters);
            Assert.Equal(update.CharacterId, worker.ImportedCharacter);
            Assert.Null(worker.TakeLogin());
            Assert.Equal(0, advisor.Calls);
            Assert.Equal(file, await File.ReadAllTextAsync(path));
            Assert.Equal("-- must remain unchanged", await File.ReadAllTextAsync(inbox));
            var state = await store.LoadAsync(update.CharacterId, CancellationToken.None);
            Assert.Equal(1, state!.Version);
            Assert.Empty(state.Receipts);
            await worker.AskAsync(update.CharacterId, "Explain the observed context.", null, false, CancellationToken.None);
            Assert.Equal(1, advisor.Calls);
            Assert.Equal(file, await File.ReadAllTextAsync(path));
            Assert.Equal("-- must remain unchanged", await File.ReadAllTextAsync(inbox));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(folder)));
            Assert.Equal(inbox, Assert.Single(Directory.GetFiles(root)));
        }
        finally { Directory.Delete(root, true); }
    }
    [Fact]
    public async Task ExtraCharacterRequiresExplicitRegistrationAndDone()
    {
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-add-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        try
        {
            var file = Path.Combine(root,"AzerothAICompanion.lua");
            var settings = new RuntimeSettings(new BridgeSettings { SavedVariablesPath=file, StateDirectory=root });
            var store = new SqliteCharacterStore(root);
            var advisor = new Advisor();
            var engine = new ObservationEngine(store,advisor,TimeProvider.System);
            var first = new CharacterState { CharacterId="Player-first", Preferences=new() { Playstyle=new(Goals:"Explore") } };
            await store.SaveAsync(first,default);
            await store.SaveAsync(new() { CharacterId="Player-unfinished" },default);
            using var worker = new BridgeWorker(settings,store,engine,NullLogger<BridgeWorker>.Instance);
            await worker.LoadProfilesAsync(default);
            Assert.Equal(first.CharacterId, Assert.Single(worker.Characters).Key);
            Assert.False(worker.AllowDiscovery);
            var alt = ContextTests.Update() with { CharacterId="Player-alt" };
            var json = JsonSerializer.Serialize(alt,Protocol.Json);
            await File.WriteAllTextAsync(file,"AzerothAICompanionExport = " + JsonSerializer.Serialize(json,
                new JsonSerializerOptions { Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            await worker.ImportOnceAsync(default);
            await worker.ImportVisualAsync(ObservationProtocol.Read(json),default);
            Assert.Null(await store.LoadAsync(alt.CharacterId,default));
            Assert.Empty(worker.SavedContexts);
            Assert.Null(worker.ImportedCharacter);
            using (var add=worker.BeginRegistration())
            {
                await worker.ImportOnceAsync(default);
                Assert.Contains(alt.CharacterId,worker.ReceptionIds());
                Assert.NotNull(await add.PrepareAsync(alt.CharacterId));
                Assert.Single(worker.Characters);
            }
            Assert.False(worker.AllowDiscovery);
            Assert.Null(await store.LoadAsync(alt.CharacterId,default));
            using (var add=worker.BeginRegistration())
            {
                await worker.ImportVisualAsync(ObservationProtocol.Read(json),default);
                Assert.NotNull(await add.PrepareAsync(alt.CharacterId));
                await add.SaveAsync(new() { IsBankAlt=true, Playstyle=new() });
            }
            Assert.True(worker.Characters[alt.CharacterId].Preferences.IsBankAlt);
            Assert.Equal(0,advisor.Calls);
            using var restarted=new BridgeWorker(settings,store,new(store,advisor,TimeProvider.System),NullLogger<BridgeWorker>.Instance);
            await restarted.LoadProfilesAsync(default);
            Assert.Equal(2,restarted.Characters.Count);
            Assert.False(restarted.Characters.ContainsKey("Player-unfinished"));
        }
        finally { Directory.Delete(root,true); }
    }

    private sealed class Advisor : IAdvisor
    {
        public int Calls { get; private set; }
        public bool HadCharacterContext { get; private set; }
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Calls++; HadCharacterContext = state.Sections.Count > 0;
            return Task.FromResult(new Recommendation("test", [], "fake"));
        }
    }
}
