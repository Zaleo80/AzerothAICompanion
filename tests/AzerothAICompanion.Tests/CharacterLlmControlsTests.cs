using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class CharacterLlmControlsTests
{
    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(10000);
    }

    private sealed class Store(params CharacterState[] states) : ICharacterStore
    {
        internal readonly Dictionary<string, CharacterState> States = states.ToDictionary(state => state.CharacterId);
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult(States.GetValueOrDefault(id));
        public Task SaveAsync(CharacterState state, CancellationToken token)
        { States[state.CharacterId] = state; return Task.CompletedTask; }
    }

    private sealed class Advisor : IAdvisor
    {
        internal readonly List<(CharacterState State, ContextUpdate Update, CancellationToken Token)> Calls = [];
        internal bool Hold;
        internal TaskCompletionSource? LateReply;
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Calls.Add((state, update, token));
            if (Hold && state.CharacterId == "alt") await Task.Delay(Timeout.Infinite, token);
            if (LateReply is not null) await LateReply.Task;
            return new("Fixture reply", [], "fake");
        }
    }

    private static CharacterState State(string id = "alt") => ContextMerger.Apply(null, ContextTests.Update() with { CharacterId = id }) with
    {
        ConversationSchemaVersion = 2,
        History = [new("session-1", new(1, "level_changed", "level", 9990), 9990)],
        PendingEvents = [new("session-1", new(1, "level_changed", "level", 9990), 9990)],
        FirstPendingAt = 9990, LastPendingAt = 9990,
        Advice = new(NextSteps: "1. Existing advice.", Navigation: "Existing directions."),
        PlayerNotes = [new("note", 9000, "My original goal")],
        AssessedAt = 9000,
        Telemetry = new("available", 9990, new() { ["mapId"] = 1455, ["x"] = .2, ["y"] = .3 })
    };

    [Fact]
    public async Task OptOutSurvivesRestartAndLocalImportsWithoutChangingOtherCharactersOrEvidence()
    {
        Assert.True(JsonSerializer.Deserialize<CharacterPreferences>("{}", Protocol.Json)!.LlmRequestsEnabled);
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-llm-controls-" + Guid.NewGuid());
        try
        {
            var store = new SqliteCharacterStore(directory); var advisor = new Advisor(); var original = State();
            await store.SaveAsync(original, default); await store.SaveAsync(State("main"), default);
            var engine = new ObservationEngine(store, advisor, new Clock());
            await engine.SavePreferencesAsync("alt", original.Preferences with { LlmRequestsEnabled = false }, default);
            engine = new(new SqliteCharacterStore(directory), advisor, new Clock());
            var restored = (await engine.ReadAsync("alt", default))!;
            Assert.False(restored.Preferences.LlmRequestsEnabled);
            Assert.True((await engine.ReadAsync("main", default))!.Preferences.LlmRequestsEnabled);
            Assert.Equal(original.AssessedAt, restored.AssessedAt); Assert.Equal(original.Advice, restored.Advice);
            Assert.Equal(original.PlayerNotes, restored.PlayerNotes); Assert.Equal(original.PendingEvents, restored.PendingEvents);
            Assert.Empty(restored.AutomaticAttempts); Assert.Empty(advisor.Calls);

            var imported = await engine.ImportAsync(new(2, "alt", original.SessionId, "new-export", 10000,
                original.Sections, [new(2, "equipment_changed", "equipment", 10000)], original.Telemetry, false), default);
            Assert.False(imported.Preferences.LlmRequestsEnabled);
            Assert.Equal(2, imported.PendingEvents.Count); Assert.Equal(10000, imported.ImportedAt);
            Assert.Equal(original.AssessedAt, imported.AssessedAt); Assert.NotNull(imported.Telemetry);
            Assert.False(ObservationEngine.AutomaticReady(imported, 10100, resumeInterrupted: true));

            await engine.SavePreferencesAsync("alt", imported.Preferences with { LlmRequestsEnabled = true }, default);
            var enabled = (await engine.ReadAsync("alt", default))!;
            Assert.True(ObservationEngine.AutomaticReady(enabled, 10100));
            Assert.Equal(imported.PendingEvents, enabled.PendingEvents); Assert.Empty(advisor.Calls);
            await engine.AskAsync("alt", "Hello", null, false, default, chat: true);
            Assert.Single(advisor.Calls);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData("chat")]
    [InlineData("assessment")]
    [InlineData("navigation")]
    [InlineData("automatic")]
    [InlineData("automatic-navigation")]
    [InlineData("setup")]
    public async Task EveryRequestTypeIsRejectedBeforeProviderNotesOrAttemptReservation(string kind)
    {
        var state = State() with { Preferences = new() { LlmRequestsEnabled = false } };
        var store = new Store(state); var advisor = new Advisor(); var engine = new ObservationEngine(store, advisor, new Clock());
        var before = JsonSerializer.Serialize(state, Protocol.Json);
        Assert.False(ObservationEngine.AutomaticReady(state, 10000, resumeInterrupted: true));
        Assert.Contains("AI requests disabled", PriorityScheduling.Status(state, 10000));
        var prepared = await engine.PrepareAutomaticRefreshAsync("alt", default, resumeInterrupted: true);
        Assert.Equal(before, JsonSerializer.Serialize(prepared, Protocol.Json));
        var error = await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync("alt",
            kind.Contains("navigation") ? NavigationRequests.Question : "Hello", kind == "setup" ? null : "Do not save this blocked note",
            kind.StartsWith("automatic"), default, chat: kind is "chat" or "setup",
            setup: kind == "setup" ? new(new() { LlmRequestsEnabled = true }) : null));
        Assert.Equal(ObservationEngine.LlmDisabledMessage, error.Message);
        Assert.Empty(advisor.Calls); Assert.Equal(before, JsonSerializer.Serialize(store.States["alt"], Protocol.Json));
        await engine.AskAsync("main", "Hello", null, false, default, chat: true);
        await engine.AskAsync(ObservationEngine.GeneralChat, "Hello", null, false, default, chat: true);
        Assert.Equal(new[] { "main", ObservationEngine.GeneralChat }, advisor.Calls.Select(call => call.State.CharacterId));
    }

    [Fact]
    public async Task WebSearchCheckUsesGeneralChatWithoutRequestingAnAssessment()
    {
        var advisor = new Advisor();
        var engine = new ObservationEngine(new Store(State()), advisor, new Clock());
        var reply = await AzerothAICompanion.Bridge.Program.CheckWebSearchAsync(engine, default);
        var call = Assert.Single(advisor.Calls);
        Assert.Equal(ObservationEngine.GeneralChat, call.State.CharacterId);
        Assert.Empty(call.State.Sections);
        Assert.Equal(RequestPurpose.Chat, call.Update.Purpose);
        Assert.False(reply.WebResearchPerformed);
    }

    [Fact]
    public async Task OptOutCancelsBothActiveLanesAndPreservesUncertaintyEventsAndOtherCharacters()
    {
        var original = State(); var store = new Store(original, State("main")); var advisor = new Advisor { Hold = true };
        var engine = new ObservationEngine(store, advisor, new Clock());
        var advice = engine.AskAsync("alt", "Assess", null, false, default);
        var chat = engine.AskAsync("alt", "Hello", null, false, default, chat: true);
        Assert.Equal(2, advisor.Calls.Count);
        var adviceBatch = store.States["alt"].UncertainBatchId; var chatBatch = store.States["alt"].ChatUncertainBatchId;
        await engine.SavePreferencesAsync("alt", original.Preferences with { LlmRequestsEnabled = false }, default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => advice.WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => chat.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.All(advisor.Calls, call => Assert.True(call.Token.IsCancellationRequested));
        var disabled = store.States["alt"];
        Assert.Equal(adviceBatch, disabled.UncertainBatchId); Assert.Equal(chatBatch, disabled.ChatUncertainBatchId);
        Assert.Equal(original.PendingEvents, disabled.PendingEvents); Assert.Equal(original.Advice, disabled.Advice);
        Assert.Equal(original.AssessedAt, disabled.AssessedAt);
        Assert.Empty(disabled.Conversation); Assert.Empty(disabled.BackgroundConversation); Assert.Empty(disabled.Receipts);
        Assert.False(ObservationEngine.AutomaticReady(disabled, 20000, resumeInterrupted: true));
        await engine.AskAsync("main", "Hello", null, false, default, chat: true);
        Assert.Equal(3, advisor.Calls.Count);
        await engine.RecoverAsync("alt", default);
        await Assert.ThrowsAsync<ProviderRejectedException>(() => engine.AskAsync("alt", "Hello", null, false, default, chat: true));
        Assert.Equal(3, advisor.Calls.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateReplyCannotApplyAfterOptOutEvenWhenProviderIgnoresCancellation(bool chat)
    {
        var original = State(); var store = new Store(original, State("main")); var advisor = new Advisor { LateReply = new() };
        var engine = new ObservationEngine(store, advisor, new Clock());
        var request = engine.AskAsync("alt", "Hello", null, false, default, chat: chat);
        var other = engine.AskAsync("main", "Hello", null, false, default, chat: true);
        Assert.Equal(2, advisor.Calls.Count);
        await engine.SavePreferencesAsync("alt", original.Preferences with { LlmRequestsEnabled = false }, default);
        Assert.True(advisor.Calls[0].Token.IsCancellationRequested); Assert.False(advisor.Calls[1].Token.IsCancellationRequested);
        advisor.LateReply.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        Assert.True((await other).Applied); Assert.Single(store.States["main"].Conversation);
        var current = store.States["alt"];
        Assert.Equal(original.Advice, current.Advice); Assert.Equal(original.PendingEvents, current.PendingEvents);
        Assert.Equal(original.AssessedAt, current.AssessedAt); Assert.Empty(current.Conversation); Assert.Empty(current.Receipts);
        Assert.NotNull(chat ? current.ChatUncertainBatchId : current.UncertainBatchId);
    }

    [Fact]
    public void PreferencesAndRequestControlsRespectSelectedCharacterWhileLocalSetupRemainsAvailable()
    {
        RunSta(() =>
        {
            var state = State(); var calls = 0;
            using (var preferences = new CharacterPreferencesDialog(state) { Opacity = 0, ShowInTaskbar = false })
            {
                preferences.Show();
                var enable = Children(preferences).OfType<CheckBox>().Single(box => box.Name == "LlmRequestsEnabled");
                Assert.True(enable.Checked); enable.Checked = false;
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    using var frame = new Bitmap(preferences.Width, preferences.Height);
                    preferences.DrawToBitmap(frame, new Rectangle(Point.Empty, preferences.Size));
                    frame.Save(Path.Combine(output, "character-llm-controls.png"));
                }
                Children(preferences).OfType<Button>().Single(button => button.Text == "Save").PerformClick();
                Assert.Equal(DialogResult.OK, preferences.DialogResult);
                Assert.False(preferences.Value.LlmRequestsEnabled); state = state with { Preferences = preferences.Value };
            }
            Task<string> Send(string id, string text, bool keep) { calls++; return Task.FromResult("reply"); }
            using var view = new AdviceView(() => (null, "Fixture"), Send, states: () => [state, State("main")], compact: true, sendChat: Send);
            using var host = new Form { Opacity = 0, ShowInTaskbar = false, Size = new(900, 750) };
            host.Controls.Add(view); host.Show(); view.SelectCharacter("alt");
            var input = Children(view).OfType<ChatComposerTextBox>().Single(); input.Text = "Keep this draft";
            var reload = Children(view).Single(control => control.Name == "ReloadAdvice");
            Assert.False(input.CanSend); Assert.False(reload.Enabled);
            Assert.DoesNotContain(Children(view), control => control.Name == "AdviceStatus");
            input.PressEnter();
            typeof(Control).GetMethod("OnKeyDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(input, [new KeyEventArgs(Keys.Enter)]);
            Assert.Equal(0, calls); Assert.Equal("Keep this draft", input.Text);
            view.SelectCharacter("main"); Assert.True(input.CanSend); Assert.True(reload.Enabled);
            view.SelectCharacter(ObservationEngine.GeneralChat); Assert.True(input.CanSend);
            view.SelectCharacter("alt"); Assert.Equal("Keep this draft", input.Text); Assert.False(input.CanSend);
            using var wizard = new CharacterOnboardingWizard(state, discuss: (_, _) => throw new InvalidOperationException("AI must stay disabled"));
            Assert.DoesNotContain(Children(wizard), control => control.Name == "OnboardingDiscuss");
            wizard.Opacity = 0; wizard.ShowInTaskbar = false; wizard.Show();
            var next = Children(wizard).OfType<Button>().Single(button => button.Name == "OnboardingNext");
            for (var i = 0; i < 5; i++) next.PerformClick();
            Assert.Equal(DialogResult.OK, wizard.DialogResult); Assert.False(wizard.Value.LlmRequestsEnabled);
        });
    }

    private static IEnumerable<Control> Children(Control root) => root.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Children(child)));

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Character controls did not finish."); Assert.Null(failure);
    }
}
