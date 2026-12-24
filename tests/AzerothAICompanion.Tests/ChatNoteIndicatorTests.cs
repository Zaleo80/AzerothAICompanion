using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class ChatNoteIndicatorTests
{
    [Fact]
    public void PendingChatsAllowRenameCreateAndSwitchWithoutMovingDraftsOrMessages()
    {
        RunSta(() =>
        {
            var store = new Store(ContextMerger.Apply(null, ContextTests.Update()));
            var advisor = new Advisor { Hold = new TaskCompletionSource() };
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            async Task<string> Send(string id, string text, bool keep) =>
                (await engine.AskAsync(id, text, null, false, default, chat: true)).BatchId;
            using var view = new AdviceView(() => (null, "Fixture"), sendChat: Send, states: () => [store.State],
                compact: true, changeWindow: (id, command) => engine.ChangeChatWindowAsync(id, command, default));
            using var host = Host(view);
            view.SelectCharacter(store.State.CharacterId);
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            var log = Children(view).OfType<ChatLogText>().Single();
            var header = Children(view).OfType<ChatHeader>().Single();
            void Enter(string text) { input.Text = text; input.PressEnter(); }
            Enter("First question");
            Assert.False(input.CanSend);
            Enter("/rename Original");
            Assert.Equal("Original", store.State.ChatWindows[0].Name);
            Enter("/create Separate");
            Assert.True(input.CanSend);
            Assert.DoesNotContain("First question", log.Text);
            Enter("Second question");
            Assert.Equal(2, advisor.Calls);
            input.Text = "Second draft";
            typeof(ChatHeader).GetMethod("OnMouseDown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(header, [new MouseEventArgs(MouseButtons.Left, 1, 20, 10, 0)]);
            Assert.Equal("main", store.State.ActiveChatWindow);
            Assert.False(input.CanSend);
            Assert.Empty(input.Text);
            Assert.Contains("First question", log.Text);
            Assert.DoesNotContain("Second question", log.Text);
            input.Text = "First draft";
            advisor.Hold.SetResult();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while ((store.State.Conversation.Count == 0 || store.State.ChatWindows[1].History?.Turns.Count != 1) &&
                DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(10); }
            Application.DoEvents();
            Assert.Equal("First draft", input.Text);
            Assert.Equal("First question", Assert.Single(store.State.Conversation).Question);
            Assert.Equal("Second question", Assert.Single(store.State.ChatWindows[1].History!.Turns).Question);
        });
    }

    [Fact]
    public void RepeatedPollsDoNotRewriteUnchangedChatWithNamedReferencesOrDisturbSelection()
    {
        RunSta(() =>
        {
            var state=ContextMerger.Apply(null,ContextTests.Update()) with
            {
                Conversation=[new("Where is the objective?","Search for [Fixture Quest](https://www.wowhead.com/forever/quest=42).",Purpose:RequestPurpose.Chat)]
            };
            using var view=new AdviceView(()=> (null,"Fixture"),states:()=>[state],compact:true);
            using var host=Host(view);view.SelectCharacter(state.CharacterId);
            var log=Children(view).OfType<ChatLogText>().Single();
            Assert.Contains("Fixture Quest",log.Text);
            log.Select(3,5);var text=log.Text;var changes=0;log.TextChanged+=(_,_)=>changes++;
            for(var i=0;i<5;i++)
            {
                state=state with {Telemetry=new("available",1001+i,new(){["mapId"]=1433,["x"]=.2+i*.001,["y"]=.3})};
                view.SelectCharacter(state.CharacterId);
            }
            Assert.Equal(0,changes);Assert.Equal(text,log.Text);
            Assert.Equal(3,log.SelectionStart);Assert.Equal(5,log.SelectionLength);
            state=state with {Conversation=[..state.Conversation,new("And then?","A genuinely new reply.",Purpose:RequestPurpose.Chat)]};
            view.SelectCharacter(state.CharacterId);
            Assert.True(changes>0);Assert.Contains("A genuinely new reply.",log.Text);
        });
    }
    private sealed class Advisor : IAdvisor
    {
        public TaskCompletionSource? Hold;
        public int Calls;
        public CharacterState? LastRequest;
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            LastRequest = state;
            Calls++;
            if (Hold is not null) await Hold.Task.WaitAsync(token);
            return new("Your preference is retained.", [], "fake");
        }
    }

    private sealed class Store(CharacterState state, bool failSave = false) : ICharacterStore
    {
        public CharacterState State = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState value, CancellationToken token)
        {
            if (failSave) throw new IOException("Fixture local save failure.");
            State = value; return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task OnlyTheCheckedTurnLinksToItsPersistentNoteAndTheBadgeSurvivesRestart()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-note-indicator-" + Guid.NewGuid());
        try
        {
            var store = new SqliteCharacterStore(directory);
            var engine = new ObservationEngine(store, new Advisor(), TimeProvider.System);
            const string id = "Player-note-test", text = "Focus on trading and storage.";
            await engine.AskAsync(id, text, null, false, default, chat: true);
            await engine.AskAsync(id, text, text, false, default, chat: true);
            await engine.AskAsync(id, text, null, false, default, chat: true);
            var restarted = (await new SqliteCharacterStore(directory).LoadAsync(id, default))!;
            var note = Assert.Single(restarted.PlayerNotes);
            Assert.Null(restarted.Conversation[0].PlayerNoteId);
            Assert.Equal(note.Id, restarted.Conversation[1].PlayerNoteId);
            Assert.Null(restarted.Conversation[2].PlayerNoteId);
            RunSta(() =>
            {
                using var view = new AdviceView(() => (null, "Fixture"), states: () => [restarted], compact: true);
                using var form = Host(view);
                view.SelectCharacter(id);
                var log = Children(view).OfType<ChatLogText>().Single();
                Assert.Equal(1, log.Text.Split(AdviceView.SavedNoteIndicator).Length - 1);
                Assert.Contains(text + "  " + AdviceView.SavedNoteIndicator, log.Text);
                log.Select(log.Text.IndexOf(AdviceView.SavedNoteIndicator, StringComparison.Ordinal), AdviceView.SavedNoteIndicator.Length);
                Assert.Equal(WowTheme.Gold.ToArgb(), log.SelectionColor.ToArgb());
                Assert.Contains("persistent notes", log.AccessibleDescription);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    log.Select(log.TextLength, 0);
                    using var frame = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(frame, new Rectangle(Point.Empty, form.Size));
                    frame.Save(Path.Combine(output, "chat-saved-note.png"));
                }
            });
            await engine.ChangeChatWindowAsync(id, new(ChatWindowAction.Clear, ChatWindow.Default.Id), default);
            var cleared = (await new SqliteCharacterStore(directory).LoadAsync(id, default))!;
            Assert.True(cleared.ChatHistoryCleared);
            Assert.Empty(ConversationHistory.ManualProviderContext(cleared));
            Assert.DoesNotContain(cleared.Receipts.Values, r => r.Receipt.Purpose == RequestPurpose.Chat);
            Assert.Equal(note, Assert.Single(cleared.PlayerNotes));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void LegacyNoteLinksMigrateOnceWithoutGuessingBetweenDuplicateMessagesOrNotes()
    {
        var state = new CharacterState
        {
            CharacterId = "Player-legacy", ConversationSchemaVersion = 1,
            Conversation = [new("Unique note", "Reply"), new("Repeated question", "First reply"), new("Repeated question", "Second reply"),
                new("Repeated note", "Reply"), new("Ordinary message", "Reply")],
            PlayerNotes = [new("unique", 1000, "Unique note"), new("question", 1000, "Repeated question"),
                new("first", 1000, "Repeated note"), new("second", 1001, "Repeated note")]
        };
        var migrated = ConversationHistory.Separate(state);
        Assert.Equal("unique", migrated.Conversation[0].PlayerNoteId);
        Assert.All(migrated.Conversation.Skip(1), turn => Assert.Null(turn.PlayerNoteId));
        Assert.Equal(state.PlayerNotes, migrated.PlayerNotes);
        var withLaterUncheckedMessage = migrated with { Conversation = [.. migrated.Conversation, new("Unique note", "Later unchecked reply")] };
        var restarted = ConversationHistory.Separate(JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(withLaterUncheckedMessage, Protocol.Json), Protocol.Json)!);
        Assert.Null(restarted.Conversation[^1].PlayerNoteId);
        Assert.Equal("unique", restarted.Conversation[0].PlayerNoteId);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void SendButtonConfirmsLocalPersistenceIndependentlyOfProviderSuccessAndNeverMarksAFailedSave(bool failSave, bool failProvider)
    {
        RunSta(() =>
        {
            const string id = "Player-button";
            var store = new Store(new() { CharacterId = id, SessionId = "fixture" }, failSave);
            var advisor = new Advisor { Hold = new TaskCompletionSource() };
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            async Task<string> Send(string character, string question, bool keep)
            {
                await engine.AskAsync(character, question, keep ? question : null, false, default, chat: true);
                return "reply";
            }
            using var view = new AdviceView(() => (null, "Fixture"), Send, states: () => [store.State], compact: true, sendChat: Send);
            using var form = Host(view);
            view.SelectCharacter(id);
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            var log = Children(view).OfType<ChatLogText>().Single();
            input.Text = "/KeEp Remember my focus."; input.PressEnter();
            view.SelectCharacter(id);
            if (failSave)
            {
                Assert.DoesNotContain(AdviceView.SavedNoteIndicator, log.Text);
                Assert.Empty(store.State.PlayerNotes); Assert.Equal(0, advisor.Calls);
                Assert.Empty(input.Text);
                input.PressKey(Keys.Up);
                Assert.True(input.KeepNote);
            }
            else
            {
                Assert.Contains(AdviceView.SavedNoteIndicator, log.Text);
                Assert.Single(store.State.PlayerNotes); Assert.Empty(store.State.Conversation);
                Assert.False(input.KeepNote); Assert.False(input.CanSend);
                if (failProvider) advisor.Hold.SetException(new IOException("Fixture provider interruption."));
                else advisor.Hold.SetResult();
                var deadline = DateTime.UtcNow.AddSeconds(5);
                while ((failProvider ? !input.CanSend : store.State.Conversation.Count == 0) && DateTime.UtcNow < deadline)
                { Application.DoEvents(); Thread.Sleep(10); }
                if (failProvider)
                {
                    Assert.Empty(store.State.Conversation); Assert.NotNull(store.State.ChatUncertainBatchId);
                    Assert.Empty(input.Text);
                    input.PressKey(Keys.Up);
                    Assert.True(input.KeepNote); Assert.True(input.CanSend);
                }
                else Assert.Single(store.State.Conversation);
                view.SelectCharacter(id);
                Assert.Contains(AdviceView.SavedNoteIndicator, log.Text);
            }
        });
    }

    [Theory]
    [InlineData("/UpDaTe")]
    [InlineData("/ADVICE")]
    [InlineData("/nAv")]
    [InlineData("/Navigation")]
    [InlineData("/Recover")]
    [InlineData("/RECOVERY")]
    [InlineData("/s /help")]
    [InlineData("/Say /nav")]
    [InlineData("/Keep Save this")]
    public void SlashCommandsUseTheSelectedCharacterAndOnlyTheIntendedAction(string command)
    {
        RunSta(() =>
        {
            var state = ContextMerger.Apply(null, ContextTests.Update());
            var calls = new List<(string, string, bool)>();
            Task<string> Record(string id, string text, bool keep)
            {
                calls.Add((id, text, keep));
                return Task.FromResult("fixture");
            }
            using var view = new AdviceView(() => (null, "Fixture"), Record, states: () => [state],
                recover: id => Record(id, "recover", false), compact: true, readModel: () => "gpt-6.1-terra",
                sendChat: (id, text, keep) => Record(id, "chat " + text, keep));
            using var host = Host(view);
            view.SelectCharacter(state.CharacterId);
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            var prefix = Children(view).Single(c => c.Name == "ChatChannel");
            var log = Children(view).OfType<ChatLogText>().Single();
            Assert.Equal("Tell gpt-6.1-terra:", prefix.Text);
            Assert.Equal(ChatSurface.PlayerMessage, input.ForeColor);
            if (command == "/Keep Save this" && Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
            {
                Directory.CreateDirectory(output);
                host.Size = new(466, 1150);
                Application.DoEvents();
                input.Focus();
                var panel = Children(view).Single(c => c.Name == "ChatPanel");
                panel.PerformLayout();
                Assert.Equal(panel.ClientSize.Height, input.Parent!.Parent!.Bottom);
                using var frame = new Bitmap(panel.Width, panel.Height);
                panel.DrawToBitmap(frame, new Rectangle(Point.Empty, frame.Size));
                frame.Save(Path.Combine(output, "chat-commands.png"));
            }
            foreach (var help in new[] { "/H", "/HeLp" })
            {
                input.Text = help;
                input.PressEnter();
                Assert.Contains("ChatGPT help", log.Text);
                log.Select(log.Text.IndexOf("ChatGPT help", StringComparison.Ordinal), 1);
                Assert.Equal(Color.Yellow.ToArgb(), log.SelectionColor.ToArgb());
                Assert.Empty(calls);
            }
            input.Text = "/kEEp";
            Assert.Equal("Keep note:", prefix.Text);
            Assert.Equal(ChatSurface.Note, input.ForeColor);
            input.Text = command;
            input.PressEnter();
            var expected = command.ToLowerInvariant() switch
            {
                "/update" or "/advice" => ConversationHistory.UpdateAdviceQuestion,
                "/nav" or "/navigation" => NavigationRequests.Question,
                "/recover" or "/recovery" => "recover",
                _ => "chat " + command.Split(' ', 2)[1]
            };
            Assert.Equal((state.CharacterId, expected, command.StartsWith("/Keep", StringComparison.Ordinal)), Assert.Single(calls));
            Assert.Equal("Tell gpt-6.1-terra:", prefix.Text);
            Assert.Empty(input.Text);
            if (calls[0].Item3)
            {
                log.Select(log.Text.IndexOf("Save this", StringComparison.Ordinal), 1);
                Assert.Equal(ChatSurface.Note.ToArgb(), log.SelectionColor.ToArgb());
            }
        });
    }

    [Theory]
    [InlineData("/ClEaR")]
    [InlineData("/CLS")]
    [InlineData("/New")]
    public void ClearingChatSuppressesIntroUntilHelpIsRequested(string command)
    {
        RunSta(() =>
        {
            var state = ContextMerger.Apply(null, ContextTests.Update()) with
            {
                Conversation = [new("Old question", "Old answer", Purpose: RequestPurpose.Chat)],
                BackgroundConversation = [new("Plan", "Background", Purpose: RequestPurpose.Assessment)]
            };
            var store = new Store(state);
            var engine = new ObservationEngine(store, new Advisor(), TimeProvider.System);
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [store.State],
                compact: true, changeWindow: (id, command) => engine.ChangeChatWindowAsync(id, command, default));
            using var host = Host(view);
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            var log = Children(view).OfType<ChatLogText>().Single();
            Assert.StartsWith("ChatGPT help", log.Text);
            view.SelectCharacter(state.CharacterId);
            Assert.StartsWith("ChatGPT help", log.Text);
            Assert.Contains("Old answer", log.Text);
            input.Text = command;
            input.PressEnter();
            Assert.Empty(log.Text);
            Assert.Single(store.State.BackgroundConversation);
            view.SelectCharacter(ObservationEngine.GeneralChat);
            view.SelectCharacter(state.CharacterId);
            Assert.Empty(log.Text);
            input.Text = "/help";
            input.PressEnter();
            Assert.StartsWith("ChatGPT help", log.Text);
            Assert.DoesNotContain("Old answer", log.Text);
        });
    }

    [Fact]
    public async Task WindowsPersistAndShareNotesWithoutSendingOtherConversations()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-windows-" + Guid.NewGuid());
        try
        {
            var store = new SqliteCharacterStore(directory);
            var advisor = new Advisor();
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            var state = ContextMerger.Apply(null, ContextTests.Update());
            var id = state.CharacterId;
            await store.SaveAsync(state, default);
            await engine.AskAsync(id, "Shared note", "Shared note", false, default, chat: true);
            await engine.AskAsync(id, "Private first question", null, false, default, chat: true);
            var second = await engine.ChangeChatWindowAsync(id, new(ChatWindowAction.Create, "main"), default);
            Assert.Empty(second.Conversation);
            await engine.AskAsync(id, "Private second question", null, false, default, chat: true);
            var request = advisor.LastRequest!;
            Assert.Equal(id, request.CharacterId);
            Assert.Equal(state.SessionId, request.SessionId);
            Assert.Empty(ConversationHistory.ManualProviderContext(request));
            Assert.Equal("Shared note", Assert.Single(request.PlayerNotes).Text);
            Assert.DoesNotContain("Private first question", JsonSerializer.Serialize(request, Protocol.Json));
            var restarted = new ObservationEngine(new SqliteCharacterStore(directory), advisor, TimeProvider.System);
            var first = await restarted.ChangeChatWindowAsync(id, new(ChatWindowAction.Select, "main"), default);
            Assert.Equal("Private first question", first.Conversation.Last().Question);
            await restarted.AskAsync(id, "Follow up", null, false, default, chat: true);
            Assert.DoesNotContain("Private second question", JsonSerializer.Serialize(advisor.LastRequest, Protocol.Json));
            await restarted.ChangeChatWindowAsync(id, new(ChatWindowAction.Clear, "main"), default);
            var restored = await restarted.ChangeChatWindowAsync(id, new(ChatWindowAction.Select, second.ActiveChatWindow), default);
            Assert.Equal("Private second question", Assert.Single(restored.Conversation).Question);
            Assert.Single(restored.PlayerNotes);
            for (int i = 3; i <= 4; i++)
                Assert.Equal(i, (await restarted.ChangeChatWindowAsync(id, new(ChatWindowAction.Create, "main"), default)).ChatWindows.Count);
            await Assert.ThrowsAsync<ProtocolException>(() => restarted.ChangeChatWindowAsync(id, new(ChatWindowAction.Create, "main"), default));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void PrefixAppearsForTextHoverOrFocusWithoutMovingTheDraft()
    {
        RunSta(() =>
        {
            using var view = new AdviceView(() => (null, "Fixture"), compact: true, readModel: () => "fixture-model");
            using var host = Host(view);
            host.Left = SystemInformation.VirtualScreen.Right + 100;
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            var prefix = Children(view).Single(c => c.Name == "ChatChannel");
            var log = Children(view).OfType<ChatLogText>().Single();
            void Mouse(Control part, string method) => typeof(Control).GetMethod(method,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(part, [EventArgs.Empty]);
            log.Focus();
            Mouse(input, "OnMouseLeave");
            Assert.False(prefix.Visible);
            var bounds = input.Bounds;
            Mouse(input, "OnMouseEnter");
            Assert.True(prefix.Visible);
            Assert.Equal("Tell fixture-model:", prefix.Text);
            Assert.Equal(bounds, input.Bounds);
            Mouse(prefix, "OnMouseLeave");
            Assert.False(prefix.Visible);
            input.Focus();
            input.Text = "/keep Unfinished note";
            Mouse(input, "OnMouseLeave");
            Assert.True(prefix.Visible);
            Assert.Equal("Keep note:", prefix.Text);
            log.Focus();
            Assert.True(prefix.Visible);
            Assert.Equal("Unfinished note", input.Text);
            Assert.True(input.KeepNote);
            input.Clear();
            Assert.False(prefix.Visible);
            input.Text = " ";
            Assert.True(prefix.Visible);
            input.Clear();
            Mouse(input.Parent!, "OnMouseEnter");
            Assert.True(prefix.Visible);
        });
    }

    [Fact]
    public void EscapeClearsOnlyFocusedInputAndReturnsFocusToChat()
    {
        RunSta(() =>
        {
            using var view = new AdviceView(() => (null, "Fixture"), compact: true);
            using var host = Host(view);
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            var log = Children(view).OfType<ChatLogText>().Single();
            bool Escape()
            {
                var key = Message.Create(input.Handle, 0x100, (IntPtr)Keys.Escape, IntPtr.Zero);
                return input.PreProcessMessage(ref key);
            }
            input.Focus();
            input.Text = "/keep First\r\nSecond";
            Assert.True(Escape());
            Assert.Empty(input.Text);
            Assert.Null(input.Channel);
            Assert.True(log.Focused);
            input.Focus();
            Assert.True(Escape());
            Assert.True(log.Focused);
            input.Text = "Preserve draft";
            Assert.False(Escape());
            Assert.Equal("Preserve draft", input.Text);
        });
    }

    [Fact]
    public void ArrowsCyclePlayerInputAndDraftWithoutRunningCommandsOrCrossingTabs()
    {
        RunSta(() =>
        {
            var store = new Store(ContextMerger.Apply(null, ContextTests.Update()) with
            {
                Conversation = [new("/clear", "A model reply", Purpose: RequestPurpose.Chat)]
            });
            var advisor = new Advisor();
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [store.State],
                compact: true, changeWindow: (id, command) => engine.ChangeChatWindowAsync(id, command, default));
            using var host = Host(view);
            view.SelectCharacter(store.State.CharacterId);
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            input.Text = "/HeLp";
            input.PressEnter();
            input.Text = "/create Trips";
            input.PressEnter();
            input.PressKey(Keys.Up, false);
            Assert.Empty(input.Text);
            input.Text = "/close";
            input.PressEnter();
            input.Text = "Unsent draft";
            input.PressKey(Keys.Shift | Keys.Up, false);
            input.PressKey(Keys.Up);
            Assert.Equal("/create Trips", input.Text);
            Assert.Equal(input.TextLength, input.SelectionStart);
            input.PressKey(Keys.Up);
            Assert.Equal("/HeLp", input.Text);
            input.PressKey(Keys.Up);
            Assert.Equal("/clear", input.Text);
            Assert.Equal("/say", input.Channel);
            input.PressKey(Keys.Up);
            Assert.Equal("Unsent draft", input.Text);
            Assert.Null(input.Channel);
            input.PressKey(Keys.Up);
            input.PressKey(Keys.Down);
            Assert.Equal("Unsent draft", input.Text);
            Assert.Single(store.State.ChatWindows);
            Assert.Single(store.State.Conversation);
            Assert.Equal(0, advisor.Calls);
            input.Text = "/cls";
            input.PressEnter();
            input.PressKey(Keys.Up, false);
            Assert.Empty(input.Text);
        });
    }

    [Fact]
    public void RecallRestoresNoteModeAndMultilineDraftWithoutResending()
    {
        RunSta(() =>
        {
            var calls = 0;
            using var view = new AdviceView(() => (null, "Fixture"), compact: true,
                sendChat: (_, _, _) => { calls++; return Task.FromResult("reply"); });
            using var host = Host(view);
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            input.Text = "/KEEP My focus";
            input.PressEnter();
            input.Text = "Line one\r\nLine two";
            input.PressKey(Keys.Up);
            Assert.Equal("My focus", input.Text);
            Assert.True(input.KeepNote);
            input.PressKey(Keys.Down);
            Assert.Equal("Line one\r\nLine two", input.Text);
            Assert.False(input.KeepNote);
            Assert.Equal(1, calls);
        });
    }

    [Fact]
    public void CreateNamesAndSelectsANewWindowInOneLocalAction()
    {
        RunSta(() =>
        {
            var store = new Store(ContextMerger.Apply(null, ContextTests.Update()) with
            {
                Conversation = [new("Original question", "Original answer", Purpose: RequestPurpose.Chat)]
            });
            var advisor = new Advisor();
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [store.State],
                compact: true, changeWindow: (id, command) => engine.ChangeChatWindowAsync(id, command, default));
            using var host = Host(view);
            view.SelectCharacter(store.State.CharacterId);
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            var log = Children(view).OfType<ChatLogText>().Single();
            Assert.Contains("/create <name>", log.Text);
            foreach (var invalid in new[] { "/create", "/create   ", "/create " + new string('x', 41) })
            {
                input.Text = invalid;
                input.PressEnter();
                Assert.Single(store.State.ChatWindows);
                Assert.Equal(invalid, input.Text);
            }
            input.Text = "/CrEaTe  Travel Plans  ";
            input.PressEnter();
            Assert.Equal(2, store.State.ChatWindows.Count);
            var created = store.State.ChatWindows.Last();
            Assert.Equal("Travel Plans", created.Name);
            Assert.Equal(created.Id, store.State.ActiveChatWindow);
            Assert.Empty(input.Text);
            Assert.Empty(store.State.Conversation);
            Assert.DoesNotContain("Original answer", log.Text);
            input.Text = "/close";
            input.PressEnter();
            Assert.Contains("Original answer", log.Text);
            Assert.Empty(input.Text);
            Assert.Equal(0, advisor.Calls);
        });
    }

    [Theory]
    [InlineData("/EXIT")]
    [InlineData("/cLoSe")]
    public void TabMenuCreatesSeparateDraftsAndCommandsRenameAndProtectTheLastWindow(string close)
    {
        RunSta(() =>
        {
            var store = new Store(ContextMerger.Apply(null, ContextTests.Update()));
            var engine = new ObservationEngine(store, new Advisor(), TimeProvider.System);
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [store.State],
                compact: true, changeWindow: (id, command) => engine.ChangeChatWindowAsync(id, command, default));
            using var host = Host(view);
            view.SelectCharacter(store.State.CharacterId);
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            var header = Children(view).OfType<ChatHeader>().Single();
            void Click(MouseButtons button, int x) => typeof(ChatHeader)
                .GetMethod("OnMouseDown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(header, [new MouseEventArgs(button, 1, x, 10, 0)]);
            input.Text = close;
            input.PressEnter();
            Assert.Single(store.State.ChatWindows);
            Assert.Contains("at least one", Children(view).OfType<ChatLogText>().Single().Text);
            input.Text = "/keep First draft";
            Click(MouseButtons.Right, 20);
            var menu = (ContextMenuStrip)typeof(ChatHeader).GetField("menu",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(header)!;
            Assert.DoesNotContain(menu.Items.Cast<ToolStripItem>(), item => item.Text == "Close Window");
            menu.Items.Cast<ToolStripItem>().Single(item => item.Text == "Create New Window").PerformClick();
            Assert.Equal(2, store.State.ChatWindows.Count);
            Assert.Empty(input.Text);
            Assert.False(input.KeepNote);
            input.Text = "/ReNaMe Other window";
            input.PressEnter();
            Assert.Equal("Other window", store.State.ChatWindows.Last().Name);
            if (close == "/EXIT" && Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
            {
                Directory.CreateDirectory(output);
                host.Size = new(492, 1150);
                Application.DoEvents();
                var panel = Children(view).Single(c => c.Name == "ChatPanel");
                panel.PerformLayout();
                foreach (var name in new[] { "Travel", "Gear" })
                {
                    Click(MouseButtons.Right, 20);
                    menu.Items.Cast<ToolStripItem>().Single(item => item.Text == "Create New Window").PerformClick();
                    input.Text = "/rename " + name;
                    input.PressEnter();
                }
                Assert.Equal(4, store.State.ChatWindows.Count);
                input.Text = "/keep I prefer short trips.";
                using var frame = new Bitmap(panel.Width, panel.Height);
                panel.DrawToBitmap(frame, new Rectangle(Point.Empty, frame.Size));
                frame.Save(Path.Combine(output, "chat-tabs.png"));
                for (int i = 0; i < 2; i++)
                {
                    input.Text = "";
                    typeof(Control).GetMethod("OnKeyDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                        .Invoke(input, [new KeyEventArgs(Keys.Back)]);
                    input.Text = "/close";
                    input.PressEnter();
                }
                Assert.Equal(2, store.State.ChatWindows.Count);
                Assert.Equal("Other window", store.State.ChatWindows.Last().Name);
            }
            Click(MouseButtons.Left, 20);
            Assert.Equal("First draft", input.Text);
            Assert.True(input.KeepNote);
            Click(MouseButtons.Left, 115);
            Assert.Empty(input.Text);
            input.Text = close;
            input.PressEnter();
            Assert.Equal("First draft", input.Text);
            Assert.Single(store.State.ChatWindows);
            Click(MouseButtons.Right, 20);
            menu.Items.Cast<ToolStripItem>().Single(item => item.Text == "Create New Window").PerformClick();
            Click(MouseButtons.Right, 115);

            menu.Items.Cast<ToolStripItem>().Single(item => item.Text == "Close Window").PerformClick();
            Assert.Single(store.State.ChatWindows);
        });
    }

    private static Form Host(AdviceView view)
    {
        var form = new Form { Opacity = 0, ShowInTaskbar = false, Size = new(680, 650) };
        form.Controls.Add(view); form.Show(); return form;
    }
    private static IEnumerable<Control> Children(Control root) => root.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Children(child)));
    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Saved-note UI check did not finish."); Assert.Null(failure);
    }
}
