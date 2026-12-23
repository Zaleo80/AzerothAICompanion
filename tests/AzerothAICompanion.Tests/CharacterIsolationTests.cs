using System.Drawing;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Tests;

public sealed class CharacterIsolationTests
{
    private static CharacterState State(string id) => new()
    {
        CharacterId = id, SessionId = id + ":session", Sections = new()
        {
            ["client"] = new("available", 1000, new() { ["flavor"] = "Forever", ["version"] = "fixture", ["build"] = "71139" }),
            ["character"] = new("available", 1000, new() { ["fullName"] = id, ["level"] = 20 }),
            ["quests"] = new("available", 1000, new() { ["active"] = new JsonArray() })
        },
        Telemetry = new("available", 1000, new() { ["mapId"] = 1426, ["x"] = .2, ["y"] = .3 })
    };
    private static MapPoi Pin(string name) => new("same-marker-id", 1426, name, "Quest", .3, .7, "AI research · fixture",
        "https://example.org/quest/1", "Character-specific preparation for " + name, QuestId: 1, QuestStart: true,
        QuestPhase: "Pickup", NextStep: true);
    private static Recommendation Answer(MapPoi pin) => new("Advice for " + pin.Name, [new("Source", pin.SourceUrl!)], "fake",
        WebResearchPerformed: true, Advice: new(NextSteps: "- Visit " + pin.Name), MapPins: [pin]);
    private static string DirectoryPath() => Path.Combine(Path.GetTempPath(), "AzerothAICompanion-isolation-" + Guid.NewGuid());

    [Fact]
    public void SameBuildAndMarkerIdNeverShareResearchOrOverwriteAnotherCharactersEntry()
    {
        var directory = DirectoryPath();
        try
        {
            var cache = new SqliteKnowledgeStore(directory);
            var alt = State("Player-alt"); var main = State("Player-main");
            Assert.Empty(cache.Read(main, 1000)); // Initialize both cache schemas.
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = Path.Combine(directory, "AzerothAICompanion.db"), Pooling = false }.ToString()))
            {
                db.Open(); using var command = db.CreateCommand();
                command.CommandText = "INSERT INTO research_locations(client,subject,data,expires) VALUES($client,'legacy',$data,2000)";
                command.Parameters.AddWithValue("$client", SqliteKnowledgeStore.ClientKey(alt));
                command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(new ResearchKnowledge(
                    SqliteKnowledgeStore.ClientKey(alt)!, 1000, 2000, Pin("Unowned legacy pickup")), Protocol.Json));
                command.ExecuteNonQuery();
            }
            Assert.Empty(cache.Read(main, 1001)); Assert.Empty(cache.Read(alt, 1001));
            cache.Record(alt, Answer(Pin("Alt pickup")), 1000);
            Assert.Empty(cache.Read(main, 1001));
            cache.Record(main, Answer(Pin("Main pickup")), 1010);
            cache = new(directory);
            Assert.Equal("Alt pickup", Assert.Single(cache.Read(alt, 1011)).Location.Name);
            Assert.Equal("Main pickup", Assert.Single(cache.Read(main, 1011)).Location.Name);
            Assert.All(cache.Read(main, 1011), entry => Assert.Equal(main.CharacterId, entry.OwnerCharacterId));
            Assert.Empty(cache.Read(alt with { CharacterId = "Player-third" }, 1011));
            cache.Record(main, Answer(Pin("Updated main pickup")), 1020);
            Assert.Equal("Alt pickup", Assert.Single(cache.Read(alt, 1021)).Location.Name);
            Assert.Empty(cache.Read(main, 1020 + 7 * 86400));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task LegacyPollutedStateRecoversOnlyOwnCitedPinsWithoutRenewingOrRemovingOtherProfileData()
    {
        var directory = DirectoryPath();
        try
        {
            var state = State("Player-main"); var own = Pin("Own pickup"); var foreign = Pin("Alt pickup") with { Id = "alt" };
            var key = SqliteKnowledgeStore.ClientKey(state)!;
            var receipt = new Receipt(1, state.CharacterId, state.SessionId, "own", 1, 1010, "Own advice",
                [new("Source", own.SourceUrl!)], true, MapPins: [own]);
            state = state with
            {
                Research = [new(key, 1000, 2000, own), new(key, 1000, 2000, foreign)],
                Receipts = new() { ["own"] = new("", receipt), ["foreign"] = new("", receipt with
                    { CharacterId = "Player-alt", MapPins = [foreign] }) },
                PlayerNotes = [new("goal", 900, "My own goals")],
                Conversation = [new("My question", "My answer", Purpose: RequestPurpose.Chat)],
                AutomaticAttempts = [900], UncertainBatchId = "pending", AssessedAt = 950,
                Preferences = new() { GroupMode = "Solo" }
            };
            var store = new SqliteCharacterStore(directory);
            // Write the pre-fix state directly: normal saves now enforce character ownership.
            await store.CharacterIdsAsync(default);
            using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = Path.Combine(directory, "AzerothAICompanion.db"), Pooling = false }.ToString()))
            {
                db.Open(); using var command = db.CreateCommand();
                command.CommandText = "INSERT INTO characters(id,state) VALUES($id,$state)";
                command.Parameters.AddWithValue("$id", state.CharacterId);
                command.Parameters.AddWithValue("$state", JsonSerializer.Serialize(state, Protocol.Json));
                command.ExecuteNonQuery();
            }
            var restored = (await store.LoadAsync(state.CharacterId, default))!;
            var reference = Assert.Single(restored.Research);
            Assert.Equal(own, reference.Location); Assert.Equal(state.CharacterId, reference.OwnerCharacterId);
            Assert.Equal(1000, reference.ResearchedAt); Assert.Equal(2000, reference.ExpiresAt);
            Assert.Equal(own, Assert.Single(ResearchMapPins.Resolve(restored, 1100)));
            Assert.Equal(state.PlayerNotes, restored.PlayerNotes); Assert.Equal(state.Conversation, restored.Conversation);
            Assert.Equal(state.AutomaticAttempts, restored.AutomaticAttempts); Assert.Equal("pending", restored.UncertainBatchId);
            Assert.Equal(950, restored.AssessedAt); Assert.Equal("Solo", restored.Preferences.GroupMode);
            var cache = new SqliteKnowledgeStore(directory);
            Assert.Single(cache.Read(restored, 1100));
            Assert.Empty(cache.Read(state with { CharacterId = "Player-third" }, 1100));
            await store.SaveAsync(restored, default);
            Assert.Single((await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId, default))!.Research);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private sealed class Advisor : IAdvisor
    {
        public List<CharacterState> Captured { get; } = [];
        public TaskCompletionSource<Recommendation>? Pending { get; set; }
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Captured.Add(state);
            return Pending?.Task ?? Task.FromResult(Answer(Pin(state.CharacterId)));
        }
    }
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(1100);
    }

    [Fact]
    public async Task InFlightAltAnswerAndRestartKeepGoalsAdviceResearchAndEventsInTheirOwnProfiles()
    {
        var directory = DirectoryPath();
        try
        {
            var store = new SqliteCharacterStore(directory); var clock = new Clock(); var advisor = new Advisor();
            var cache = new SqliteKnowledgeStore(directory);
            var engine = new ObservationEngine(store, new ResearchCachingAdvisor(advisor, cache, clock), clock, cache);
            foreach (var id in new[] { "Player-alt", "Player-main" })
            {
                var state = State(id);
                await engine.ImportAsync(new(2, id, state.SessionId, "same-export-id", 1000, state.Sections,
                    [new(1, "quest_accepted", "1", 1000)], state.Telemetry, false), default);
            }
            advisor.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var pending = advisor.Pending;
            var altRequest = engine.AskAsync("Player-alt", "Assess alt", "Alt goals", false, default);
            Assert.Single(advisor.Captured);
            advisor.Pending = null;
            await engine.AskAsync("Player-main", "Assess main", "Main goals", false, default);
            pending.SetResult(Answer(Pin("Player-alt")));
            await altRequest;
            engine = new(store, new ResearchCachingAdvisor(advisor, cache, clock), clock, cache);
            foreach (var id in new[] { "Player-alt", "Player-main" })
            {
                var state = (await engine.ReadAsync(id, default))!;
                Assert.Contains(id, state.Advice.NextSteps);
                Assert.Equal(id, Assert.Single(ResearchMapPins.Resolve(state, 1100)).Name);
                Assert.Equal(id == "Player-alt" ? "Alt goals" : "Main goals", Assert.Single(state.PlayerNotes).Text);
                Assert.Empty(state.PendingEvents); Assert.Null(state.UncertainBatchId);
                Assert.Equal(id, Assert.Single(state.Research).OwnerCharacterId);
            }
            Assert.All(advisor.Captured, state => Assert.Empty(state.Research));
            await engine.AskAsync("Player-main", "Assess again", null, false, default);
            Assert.Equal("Player-main", Assert.Single(advisor.Captured[^1].Research).Location.Name);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private static IEnumerable<Control> Descendants(Control parent) => parent.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Descendants(child)));

    [Fact]
    public void SwitchingCharactersClearsPoiTooltipDetailsAndRestoresOnlyThatCharactersChatDraft()
    {
        var directory = DirectoryPath(); Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var alt = ResearchFixture.Ground(State("Player-alt") with { AdviceMapPins = [Pin("Alt pickup")] },now);
                var main = ResearchFixture.Ground(State("Player-main") with { AdviceMapPins = [Pin("Main pickup")] },now);
                var completion = new TaskCompletionSource<string>(); string? sentCharacter = null;
                using var view = new AdviceView(() => (null, "Fixture"), (id, _, _) =>
                    { sentCharacter = id; return completion.Task; },
                    states: () => [alt, main], compact: true);
                using var shell = new MapForm(() => [alt, main], directory, alt.CharacterId, companion: view)
                    { Size = new(1100, 750), Opacity = 0, ShowInTaskbar = false };
                shell.Show(); Application.DoEvents();
                var input = Descendants(view).OfType<ChatComposerTextBox>().Single();
                input.Text = "/KeEp Alt draft and goals";
                var canvas = Descendants(shell).OfType<MapCanvas>().Single();
                Assert.Contains(canvas.Points, pin => pin.Name == "Alt pickup");
                var pin = alt.AdviceMapPins[0];
                var position = canvas.View.Project(new(pin.X, pin.Y), canvas.Width, canvas.Height);
                foreach (var method in new[] { "OnMouseDown", "OnMouseUp" })
                    typeof(MapCanvas).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(canvas, [new MouseEventArgs(MouseButtons.Left, 1, (int)position.X, (int)position.Y, 0)]);
                var details = Descendants(shell.PoiWindow()).OfType<SelectedPoiView>().Single();
                Assert.True(details.Visible);
                typeof(MapCanvas).GetField("hoverId", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(canvas, "same-marker-id");
                shell.SelectCharacter(main.CharacterId); Application.DoEvents();
                Assert.Empty(input.Text); Assert.False(input.KeepNote);
                Assert.DoesNotContain(canvas.Points, pin => pin.Name == "Alt pickup");
                Assert.Contains(canvas.Points, pin => pin.Name == "Main pickup");
                Assert.False(details.Visible);
                Assert.DoesNotContain("Alt pickup", Descendants(details).OfType<RichTextBox>().Single().Text);
                Assert.Null(typeof(MapCanvas).GetField("hoverId", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas));
                input.Text = "Main draft";
                shell.SelectCharacter(alt.CharacterId); Application.DoEvents();
                Assert.Equal("Alt draft and goals", input.Text); Assert.True(input.KeepNote);
                shell.SelectCharacter(main.CharacterId); Application.DoEvents();
                Assert.Equal("Main draft", input.Text); Assert.False(input.KeepNote);
                shell.SelectCharacter(alt.CharacterId); Application.DoEvents();
                input.PressEnter();
                Assert.Equal(alt.CharacterId, sentCharacter);
                shell.SelectCharacter(main.CharacterId); Application.DoEvents();
                completion.SetResult("alt-reply");
                var selector = (ComboBox)typeof(AdviceView).GetField("characters", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;
                Assert.True(SpinWait.SpinUntil(() => { Application.DoEvents(); return selector.Enabled; }, TimeSpan.FromSeconds(5)));
                Assert.Equal("Main draft", input.Text); Assert.False(input.KeepNote);
                Assert.DoesNotContain("Alt draft and goals", Descendants(view).OfType<RichTextBox>().Single(box => box.Name == "GeneralChat").Text);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
