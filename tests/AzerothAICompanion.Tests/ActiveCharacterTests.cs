using System.Drawing;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ActiveCharacterTests
{
    private const string First = "Player-first", Second = "Player-second";
    private sealed class Clock : TimeProvider
    {
        public long Seconds = 1000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }
    private sealed class Capture(Func<Bitmap?> frame) : IVisualLocationCapture
    {
        public int Calls;
        public int Discoveries;
        public IReadOnlyList<VisibleGame> Windows = [];
        public IReadOnlyList<VisibleGame> VisibleGames() { Discoveries++; return Windows; }
        public (Bitmap?, string) Read(string directory) { Calls++; return (frame(), "Generated fixture only."); }
    }

    [Fact]
    public void VisibleGameSwitchesTheReceiverAndAccountWithoutReusingCharacterEvidence()
    {
        var root = Directory.CreateTempSubdirectory("companion-products-");
        try
        {
            string Install(string folder, string product)
            {
                var game = root.CreateSubdirectory(folder);
                File.WriteAllText(Path.Combine(game.FullName, ".flavor.info"), "Product Flavor!STRING:0\n" + product);
                File.WriteAllText(Path.Combine(game.FullName, "Wow.exe"), "");
                var addon = game.CreateSubdirectory("Interface/AddOns/AzerothAICompanion_Collector");
                File.WriteAllText(Path.Combine(addon.FullName, "AzerothAICompanion_Collector.toc"), "");
                return game.FullName;
            }
            var forever = Install("_forever_", "wowf");
            var retail = Install("_retail_", "wow");
            var unsupported = Install("_ptr_", "wowt");
            var settings = new RuntimeSettings(new BridgeSettings().WithGame(retail, "retail account")
                .WithGame(forever, "forever account"));
            var clock = new Clock();
            const string raw = "Player-101-AAABBBCC";
            const string other = "Retail:" + raw;
            var id = raw;
            var capture = new Capture(() => VisualStripCodec.RenderBinaryFixture(new VisualLocationPacket(
                VisualLocationPacket.HashCharacter(id), 87, .3, .4, null, clock.Seconds, 1)));
            using var receiver = new VisualLocationReceiver(settings, () => [raw, other], capture, clock);
            capture.Windows = [new(retail, true)];
            receiver.Tick();
            Assert.Equal(0, capture.Discoveries);
            Assert.Equal(forever, settings.Current.GameDirectory);
            settings.Current = settings.Current with { EnableVisualLocationCapture = true };
            capture.Windows = [new(forever, false), new(retail, false)];
            receiver.Tick();
            Assert.Equal(raw, receiver.ActiveCharacterId);
            capture.Windows = [new(retail, false)];
            clock.Seconds++;
            receiver.Tick();
            Assert.Equal(retail, settings.Current.GameDirectory);
            Assert.Equal("retail account", settings.Current.SavedVariablesPath);
            Assert.Null(receiver.Read(raw));
            Assert.Null(receiver.ActiveCharacterId);
            id = other;
            receiver.Tick();
            Assert.Equal(other, receiver.ActiveCharacterId);
            capture.Windows = [new(unsupported, true)];
            clock.Seconds++;
            receiver.Tick();
            Assert.Equal(retail, settings.Current.GameDirectory);
            capture.Windows = [new(retail, false), new(forever, true)];
            id = raw;
            clock.Seconds++;
            receiver.Tick();
            Assert.Equal(raw, receiver.ActiveCharacterId);
            Assert.Equal("forever account", settings.Current.SavedVariablesPath);
            Assert.Null(receiver.Read(other));
            var stale = settings.Current;
            settings.Current = stale with { Model = "edited" };
            settings.FollowVisibleGame(stale, [new(retail, true)]);
            Assert.Equal("edited", settings.Current.Model);
            Assert.Equal(forever, settings.Current.GameDirectory);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void IdentityRequiresFreshUnambiguousValidatedFramesAndRespectsCaptureConsent()
    {
        var clock = new Clock();
        var settings = new RuntimeSettings(new());
        var packet = new VisualLocationPacket(VisualLocationPacket.HashCharacter(First), 1432, .2, .3, null, 1000, 1);
        string[] known = [First, Second];
        var capture = new Capture(() => VisualStripCodec.RenderBinaryFixture(packet));
        using var receiver = new VisualLocationReceiver(settings, () => known, capture, clock);
        receiver.Tick(); Assert.Null(receiver.ActiveCharacterId); Assert.Equal(0, capture.Calls);
        settings.Current = settings.Current with { EnableVisualLocationCapture = true };
        receiver.Tick(); Assert.Equal(First, receiver.ActiveCharacterId);
        // A character switch wins immediately, even while the old position is still fresh.
        packet = packet with { CharacterHash = VisualLocationPacket.HashCharacter(Second) };
        receiver.Tick(); Assert.Equal(Second, receiver.ActiveCharacterId); Assert.NotNull(receiver.Read(First));
        clock.Seconds = 1004; receiver.Tick(); Assert.Null(receiver.ActiveCharacterId);
        packet = packet with { ObservedAt = 1004, Sequence = 2 };
        known = [Second, Second]; receiver.Tick(); Assert.Null(receiver.ActiveCharacterId);
        known = [First]; receiver.Tick(); Assert.Null(receiver.ActiveCharacterId);
        known = [First, Second]; receiver.Tick(); Assert.Equal(Second, receiver.ActiveCharacterId);
        settings.Current = settings.Current with { EnableVisualLocationCapture = false };
        Assert.Null(receiver.ActiveCharacterId);
        var calls = capture.Calls; receiver.Tick(); Assert.Equal(calls, capture.Calls);
        settings.Current = settings.Current with { EnableVisualLocationCapture = true };
        packet = packet with { ObservedAt = 1000 }; receiver.Tick(); Assert.Null(receiver.ActiveCharacterId);
    }

    [Fact]
    public void SwitchingCharactersSynchronizesMapChatAndPreferencesWithoutSendingRequests()
    {
        RunSta(directory =>
        {
            CharacterState State(string id, string name, int mapId) => new()
            {
                CharacterId = id,
                Sections = new() { ["identity"] = new("available", 1000, new JsonObject { ["name"] = name }) },
                Telemetry = new("available", 1000, new JsonObject { ["mapId"] = mapId, ["x"] = .2, ["y"] = .3 }),
                Preferences = new() { SoloRole = id == First ? "Tank" : "Healer" },
                Conversation = [new("Question for " + name, "Answer for " + name, Purpose: RequestPurpose.Chat)]
            };
            var states = new List<CharacterState> { State(First, "First", 1432), State(Second, "Second", 1455) };
            var store = new SqliteMapPreferencesStore(directory);
            store.Save(First, new(new() { ["Landmark"] = false }, new()));
            store.Save(Second, new(new(), new()));
            var clock = new Clock();
            var settings = new RuntimeSettings(new() { EnableVisualLocationCapture = true });
            var packet = new VisualLocationPacket(VisualLocationPacket.HashCharacter(Second), 1455, .2, .3, null, 1000, 1);
            var capture = new Capture(() => VisualStripCodec.RenderBinaryFixture(packet));
            using var receiver = new VisualLocationReceiver(settings, () => states.Select(s => s.CharacterId).ToArray(), capture, clock);
            var sends = 0;
            using var view = new AdviceView(() => (null, "Fixture"), (_, _, _) => { sends++; throw new InvalidOperationException("No request expected."); },
                states: () => states, compact: true);
            using var form = new MapForm(() => states, directory, First, companion: view, readActiveCharacter: () => receiver.ActiveCharacterId);
            Assert.Equal(First, view.SelectedCharacterId); Assert.DoesNotContain(form.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().SelectMany(item => item.DropDownItems.Cast<ToolStripItem>()), item => item.Text == "Coordinate grid");
            receiver.Tick(); Refresh(form);
            Assert.Equal(Second, view.SelectedCharacterId); Assert.False(form.IsDisposed);
            Assert.Equal(Second, Selected(form));
            Assert.Equal(1455, MapId(form));
            Assert.Contains("Answer for Second", Chat(view)); Assert.DoesNotContain("Answer for First", Chat(view));
            packet = packet with { CharacterHash = VisualLocationPacket.HashCharacter(First), MapId = 1432 };
            receiver.Tick(); Refresh(form);
            Assert.Equal(First, view.SelectedCharacterId); Assert.DoesNotContain(form.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().SelectMany(item => item.DropDownItems.Cast<ToolStripItem>()), item => item.Text == "Coordinate grid"); Assert.Equal(First, Selected(form));
            Assert.Equal(1432, MapId(form));
            Assert.Contains("Answer for First", Chat(view)); Assert.DoesNotContain("Answer for Second", Chat(view));
            Assert.False(store.Read(First)!.Categories["Landmark"]);
            Assert.Equal("Tank", states[0].Preferences.SoloRole);
            Assert.Single(states[0].Conversation); Assert.Single(states[1].Conversation);
            // Stale data never picks whichever saved profile was imported or assessed most recently.
            clock.Seconds = 1004; receiver.Tick(); Refresh(form); Assert.Equal(First, Selected(form));
            // An explicit choice can be browsed until the observed character changes again.
            form.SelectCharacter(Second); clock.Seconds = 1005;
            packet = packet with { ObservedAt = 1005, Sequence = 2 }; receiver.Tick(); Refresh(form);
            Assert.Equal(Second, Selected(form)); Assert.Equal(0, sends);
        });
    }

    [Fact]
    public void ImportedLoginRestoresProfileEvenAfterTheVisualSignalExpiresAndOnlyOnce()
    {
        RunSta(directory =>
        {
            string? active = Second, login = null;
            var states = new List<CharacterState> { new() { CharacterId = First }, new() { CharacterId = Second } };
            var store = new SqliteMapPreferencesStore(directory);
            store.Save(Second, new(new() { ["Landmark"] = false }, new()));
            using var view = new AdviceView(() => (null, "Fixture"), states: () => states, compact: true);
            using var form = new MapForm(() => states, directory, First, companion: view, readActiveCharacter: () => active,
                takeLogin: () => Interlocked.Exchange(ref login, null));
            Assert.Equal(Second, Selected(form));
            form.SelectCharacter(First);
            active = null;
            login = Second;
            Refresh(form);
            Assert.Equal(Second, Selected(form));
            Assert.Equal(Second, view.SelectedCharacterId);
            form.SelectCharacter(First);
            Assert.False(store.Read(Second)!.Categories["Landmark"]);
            active = Second;
            Refresh(form);
            Assert.Equal(First, Selected(form));
            login = Second;
            active = First;
            Refresh(form);
            Assert.Equal(First, Selected(form));
        });
    }

    [Fact]
    public void DiscoveryWaitsForImportAndManualBrowsingLastsUntilTheNextObservedSwitch()
    {
        RunSta(directory =>
        {
            string? active = Second;
            var states = new List<CharacterState> { new() { CharacterId = First } };
            using var view = new AdviceView(() => (null, "Fixture"), states: () => states, compact: true);
            using var form = new MapForm(() => states, directory, First, companion: view, readActiveCharacter: () => active);
            Assert.Equal(First, Selected(form));
            states.Add(new() { CharacterId = Second }); Refresh(form);
            Assert.Equal(Second, Selected(form)); Assert.Equal(Second, view.SelectedCharacterId);
            form.SelectCharacter(First); Refresh(form); Assert.Equal(First, Selected(form));
            active = null; Refresh(form); Assert.Equal(First, Selected(form));
            active = First; Refresh(form);
            active = Second; Refresh(form); Assert.Equal(Second, Selected(form));
            using var restarted = new MapForm(() => states, directory, First, readActiveCharacter: () => active);
            Assert.Equal(Second, Selected(restarted));
        });
    }

    [Fact]
    public void OpenCharacterMenuDefersAutomaticSelectorChangesWhileRefreshingAdvice()
    {
        RunSta(directory =>
        {
            List<CharacterState> states = [new() { CharacterId = First }];
            string? login = null;
            using var form = new MapForm(() => states, directory, First, useLocalRouting: false,
                takeLogin: () => Interlocked.Exchange(ref login, null)) { Opacity = 0, ShowInTaskbar = false };
            form.Show();
            var menu = form.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Character");
            var selector = (ComboBox)menu.DropDownItems.OfType<ToolStripControlHost>().Single().Control;
            var refresh = typeof(MapForm).GetMethod("RefreshMap", BindingFlags.Instance | BindingFlags.NonPublic)!;
            menu.ShowDropDown();
            Assert.True(menu.DropDown.Visible);
            states.Add(new() { CharacterId = Second });
            login = Second;
            refresh.Invoke(form, null);
            Assert.Single(selector.Items);
            Assert.Equal(First, Selected(form));
            Assert.Equal(Second, login);
            menu.HideDropDown();
            refresh.Invoke(form, null);
            Assert.Equal(2, selector.Items.Count);
            Assert.Equal(Second, Selected(form));
            Assert.Null(login);
        });
    }

    [Fact]
    public void OfflineSelectorRestoresArtworkFromTheSelectedCharactersCatalogue()
    {
        RunSta(directory =>
        {
            const string retail = "Retail:Player-1-ABC";
            List<CharacterState> states = [new() { CharacterId = retail }, new() { CharacterId = First }];
            var shared = MapCatalog.WorldMaps.First(m => RetailAtlas.For(null).World.Any(r => r.Id == m.Id));
            var store = new SqliteMapPreferencesStore(directory);
            foreach (var state in states) store.Save(state.CharacterId, new(new(), new(), false, shared.Id));
            using var form = new MapForm(() => states, directory, retail, useLocalRouting: false)
                { Opacity = 0, ShowInTaskbar = false };
            form.Show();
            var selector = (ComboBox)form.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Character")
                .DropDownItems.OfType<ToolStripControlHost>().Single().Control;
            var canvas = (MapCanvas)typeof(MapForm).GetField("canvas", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
            foreach (var id in new[] { First, retail, First })
            {
                selector.SelectedItem = selector.Items.Cast<CharacterChoice>().Single(c => c.Id == id);
                Assert.Equal(shared.Id, MapId(form));
                Assert.Equal(id == retail, canvas.RetailTargets);
                Assert.NotNull(canvas.Art);
            }
        });
    }

    [Fact]
    public void OfflineCharacterSwitchRejectsMismatchedArtworkAndCanSwitchBack()
    {
        RunSta(directory =>
        {
            List<CharacterState> states = [new() { CharacterId = First }, new() { CharacterId = Second }];
            var store = new SqliteMapPreferencesStore(directory);
            store.Save(First, new(new(), new(), false, 1432));
            store.Save(Second, new(new(), new(), false, 1433));
            using var form = new MapForm(() => states, directory, First, useLocalRouting: false);
            var maps = (ComboBox)typeof(MapForm).GetField("maps", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
            var canvas = (MapCanvas)typeof(MapForm).GetField("canvas", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
            var target = maps.Items.Cast<MapDefinition>().Single(m => m.Id == 1433);
            var invalid = target with { ArtSha256 = new string('0', 64) };
            Assert.Throws<InvalidDataException>(() => MapCatalog.Image(invalid));
            maps.Items[maps.Items.IndexOf(target)] = invalid;
            Assert.NotNull(canvas.Art);
            form.SelectCharacter(Second);
            Assert.Equal(Second, Selected(form));
            Assert.Equal(1433, MapId(form));
            Assert.Null(canvas.Art);
            form.SelectCharacter(First);
            Assert.Equal(1432, MapId(form));
            Assert.NotNull(canvas.Art);
        });
    }

    private static void Refresh(MapForm form) => typeof(MapForm).GetMethod("RefreshVisualPosition", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
    private static string? Selected(MapForm form) => (form.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "Character")
        .DropDownItems.OfType<ToolStripControlHost>().Single().Control as ComboBox)?.SelectedItem is CharacterChoice choice ? choice.Id : null;
    private static int? MapId(MapForm form) => ((ComboBox)typeof(MapForm).GetField("maps", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!).SelectedItem is MapDefinition map ? map.Id : null;
    private static string Chat(AdviceView view) => ((Control)typeof(AdviceView).GetField("advice", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!).Text;
    [Fact]
    public void EmptyCacheCanOpenAndSwitchProductsWithoutLoadingTheOtherAtlas()
    {
        using var isolated = new GameFilesTests.IsolatedCache();
        RunSta(directory =>
        {
            const string retail = "Retail:Player-1-ABC";
            List<CharacterState> states = [new() { CharacterId = retail }, new() { CharacterId = First }];
            using var form = new MapForm(() => states, directory, retail);
            Assert.Empty(MapCatalog.For(states[0]));
            form.SelectCharacter(First);
            Assert.Empty(MapCatalog.For(states[1]));
            Assert.False(LocalTerrain.Available(states[1]));
            form.SelectCharacter(retail);
            Assert.Empty(GameDataReferenceCatalog.Capture(states[0], directory));
        });
    }

    private static void RunSta(Action<string> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-active-character-" + Guid.NewGuid());
        Exception? failure = null;
        var thread = new Thread(() => { try { action(directory); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
