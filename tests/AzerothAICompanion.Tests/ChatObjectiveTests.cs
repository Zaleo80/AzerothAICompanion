using System.Drawing;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ChatObjectiveTests
{
    private static ChatObjectiveContext Objective(string id) => new(id, 1, "Search for **Fixture Item** near the objective.",
        NavigationNetworks.Fingerprint("original advice"), 1000, [new(42, "Objective")]);

    [Fact]
    public async Task SubscriptionReceivesTheExactObjectiveAndCurrentLocationAsSeparateChatContext()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update()) with
        {
            Telemetry = new("available", 1000, new() { ["mapId"] = 1453, ["zone"] = "Fixture zone", ["x"] = .23, ["y"] = .45 })
        };
        var objective = Objective(state.CharacterId);
        var rpc = new ChatGptAdvisorTests.FakeRpc();
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture");
        var request = ContextTests.Update() with { Purpose = RequestPurpose.Chat, Question = "Where else can I find it?",
            ChatObjective = objective, ChatLocation = ChatLocationContext.From(state, null, 1000) };
        await advisor.RecommendAsync(state, request, default);
        var body = rpc.Calls.Last(call => call.Method == "turn/start").Parameters;
        var input = JsonNode.Parse(body["input"]![0]!["text"]!.GetValue<string>())!;
        Assert.Equal(objective.Text, input["selectedObjective"]!["text"]!.GetValue<string>());
        Assert.Equal(42, input["selectedObjective"]!["questRequirements"]![0]!["questId"]!.GetValue<int>());
        Assert.Equal(objective.AdviceFingerprint, input["selectedObjective"]!["adviceFingerprint"]!.GetValue<string>());
        Assert.Equal("Where else can I find it?", input["question"]!.GetValue<string>());
        Assert.Equal(1453, input["currentLocation"]!["mapId"]!.GetValue<int>());
        Assert.Equal(.23, input["currentLocation"]!["x"]!.GetValue<double>());
        await advisor.RecommendAsync(state, request with { Purpose = RequestPurpose.Assessment }, default);
        body = rpc.Calls.Last(call => call.Method == "turn/start").Parameters;
        Assert.DoesNotContain("\"selectedObjective\":{", body.ToJsonString().Replace("\\\"", "\""));
    }

    [Fact]
    public async Task ManualHistoryRetainsObjectiveIdentityWithoutPersistingVisualLocationOrChangingThePlan()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-objective-" + Guid.NewGuid());
        try
        {
            var store = new SqliteCharacterStore(directory);
            var state = ContextMerger.Apply(null, ContextTests.Update()) with { Advice = new(NextSteps: "1. Newer advice."),
                PendingEvents = [new("session", new(1, "level_changed", "level", 1000))] };
            state = NextStepChecklist.Refresh(state, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            await store.SaveAsync(state, default);
            state = (await store.LoadAsync(state.CharacterId, default))!;
            var calls = new List<ContextUpdate>();
            var engine = new ObservationEngine(store, new Advisor((context, request) =>
            {
                calls.Add(request);
                if (calls.Count == 2) Assert.Equal(Objective(state.CharacterId).Text, Assert.Single(ConversationHistory.ManualProviderContext(context)).ChatObjective!.Text);
                return new("Researched help", [], "fake", Advice: new(NextSteps: "Must not replace advice."));
            }), TimeProvider.System);
            var objective = Objective(state.CharacterId);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var visual = new VisualLocationPacket(VisualLocationPacket.HashCharacter(state.CharacterId), 1453, .61789123, .42, 0, now, 1);
            await engine.AskAsync(state.CharacterId, "Where is the item?", null, false, default, chat: true, location: visual, objective: objective);
            var sent = Assert.Single(calls);
            Assert.Equal(.61789123, sent.ChatLocation!.X);
            Assert.Equal(objective.Text, sent.ChatObjective!.Text);
            Assert.NotSame(objective.QuestRequirements, sent.ChatObjective.QuestRequirements);
            var saved = (await new SqliteCharacterStore(directory).LoadAsync(state.CharacterId, default))!;
            Assert.Equal(state.Advice, saved.Advice); Assert.Equal(state.PendingEvents, saved.PendingEvents);
            Assert.Equal(JsonSerializer.Serialize(state.NextStepChecks, Protocol.Json), JsonSerializer.Serialize(saved.NextStepChecks, Protocol.Json));
            Assert.Empty(saved.BackgroundConversation); Assert.Empty(saved.PlayerNotes);
            Assert.Empty(saved.AutomaticAttempts);
            var turn = Assert.Single(saved.Conversation);
            Assert.Equal("Where is the item?", turn.Question); Assert.Equal(objective.Text, turn.ChatObjective!.Text);
            Assert.DoesNotContain("0.61789123", JsonSerializer.Serialize(saved, Protocol.Json));
            await engine.AskAsync(state.CharacterId, "Is there another location?", null, false, default, chat: true);
            Assert.Null(calls[1].ChatObjective);
            await Assert.ThrowsAsync<ProtocolException>(() => engine.AskAsync(state.CharacterId, "Review", null, false, default, objective: objective));
            await Assert.ThrowsAsync<ProtocolException>(() => engine.AskAsync(state.CharacterId, "Help", null, false, default, chat: true,
                objective: objective with { CharacterId = "other" }));
            Assert.Equal(2, calls.Count);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MapStarSendsOnlyTheSelectedStopAndPreservesTheAdviceQuestionAndDraft(bool retail)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "map-help-" + Guid.NewGuid());
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var map = retail ? 84 : 1431;
                var state = AdviceTravelContinuityTests.Trip(retail, (map, "Merchant", .51, .49), (map, "Fixture Item", .51, .49));
                state = ResearchFixture.Ground(state with { AssessedAt = now, Research = [],
                    Telemetry = new("available", now, new() { ["mapId"] = map, ["x"] = .34, ["y"] = .5 }) }, now);
                var other = RetailTests.State(!retail);
                var sent = new List<(string Id, string Question, bool Note, int Images, ChatObjectiveContext? Objective)>();
                using var view = new AdviceView(() => (null, "Fixture"), states: () => [state, other], compact: true,
                    sendChatRequest: (id, text, keep, images, step) =>
                    {
                        sent.Add((id, text, keep, images.Count, step));
                        return sent.Count == 1 ? Task.FromException<string>(new ProtocolException("Fixture failure")) : Task.FromResult("reply");
                    });
                using var form = new MapForm(() => [state, other], directory, state.CharacterId, companion: view)
                    { ShowInTaskbar = false, Opacity = 0, ClientSize = new(1360, 900) };
                form.Show(); Application.DoEvents();
                var canvas = form.Canvas;
                using var frame = new Bitmap(canvas.Width, canvas.Height);
                const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
                ((System.Windows.Forms.Timer)typeof(MapForm).GetField("timer", fields)!.GetValue(form)!).Stop();
                void Display(NavigationPresentation plan)
                {
                    typeof(MapForm).GetField("navigation", fields)!.SetValue(form, plan);
                    typeof(MapForm).GetMethod("RefreshPoints", fields)!.Invoke(form, null);
                    canvas.DrawToBitmap(frame, canvas.ClientRectangle);
                }
                var visits = LocalNavigationPlanner.Destinations(state, now);
                var solved = new NavigationPresentation(new([], 80, 0, 2, 2, "Fixture", Conditional: true), [], "", [],
                    Complete: true, DirectionsCurrent: true, LocalDirections: true, RouteDestinationKey: MainAdvice.DestinationKey(state));
                Display(solved);
                Assert.Empty(canvas.StopButtons);
                Assert.Equal(2, canvas.Points.Count(p => p.AdviceAvailability.HasValue));
                var partial = TravelStepChecks.Attach(state, solved with
                {
                    Complete = false, UnresolvedApproach = true, Route = solved.Route with { CompletedStops = 1 }
                }, visits, PlayerMapSnapshot.From(state, now), visits[1]);
                Display(partial with { Retained = true });
                Assert.Empty(canvas.StopButtons);
                Display(partial);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    frame.Save(Path.Combine(output, $"map-stop-{map}.png"), System.Drawing.Imaging.ImageFormat.Png);
                }
                var panels = Children(view).OfType<AdvicePanels>().Single();
                var composer = Children(view).OfType<ChatComposerTextBox>().Single();
                var label = Children(view).OfType<Label>().Single(item => item.Name == "ChatObjectiveLabel");
                var attachments = Children(view).OfType<ChatImageAttachments>().Single();
                using var image = new Bitmap(8, 8);
                attachments.AddImage(image);
                composer.Text = "/keep Unsent draft";
                Assert.Equal(2, panels.StepQuestionActions.Count);
                panels.StepQuestionActions[0].Invoke();
                Assert.Contains("Merchant", label.Text);
                var (target, box) = Assert.Single(canvas.StopButtons);
                Assert.Equal(2, target.Step);
                var point = new Point(box.Left + box.Width / 2, box.Top + box.Height / 2);
                void Mouse(string method, int dx = 0) => typeof(MapCanvas).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(canvas, [new MouseEventArgs(MouseButtons.Left, 1, point.X + dx, point.Y, 0)]);
                Mouse("OnMouseMove"); Mouse("OnMouseDown"); Mouse("OnMouseUp", 12);
                Mouse("OnMouseDown"); Display(solved); Mouse("OnMouseUp");
                Assert.Empty(canvas.StopButtons);
                Assert.Empty(sent);
                Display(partial);
                Mouse("OnMouseDown"); Mouse("OnMouseUp"); Application.DoEvents();
                var first = Assert.Single(sent);
                Assert.Equal(state.CharacterId, first.Id);
                Assert.Contains("Fixture Item", first.Question); Assert.DoesNotContain("Merchant", first.Question);
                Assert.DoesNotContain("Unsent draft", first.Question);
                Assert.False(first.Note); Assert.Equal(0, first.Images);
                Assert.Equal(2, first.Objective!.Number);
                Assert.Contains("Fixture Item", first.Objective.Text);
                Assert.Contains("Merchant", label.Text);
                Assert.Equal("Unsent draft", composer.Text); Assert.True(composer.KeepNote);
                Assert.Single(attachments.Snapshot());
                Mouse("OnMouseDown"); Mouse("OnMouseUp"); Application.DoEvents();
                Assert.Equal(2, sent.Count);
                Mouse("OnMouseDown"); Mouse("OnMouseUp"); Assert.Equal(2, sent.Count);
                Assert.Equal("Unsent draft", composer.Text); Assert.True(composer.KeepNote);
                Assert.Single(attachments.Snapshot()); Assert.Contains("Merchant", label.Text);
                Assert.Null(target.Resolve(other, now));
                Assert.Null(target.Resolve(state with { AssessedAt = now + 1 }, now));
                Assert.Null(target.Resolve(state with { Research = [] }, now));
                Assert.Null(target.Resolve(state with { Preferences = state.Preferences with { LlmRequestsEnabled = false } }, now));
                Assert.Null(target.Resolve(state with { Sections = [] }, now));
                Assert.Null(target.Resolve(state with { Sections = other.Sections }, now));
                Assert.Empty(state.NextStepChecks); Assert.Empty(state.AutomaticAttempts);
            }
            catch (Exception error) { failure = error; }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(60))); Assert.Null(failure);
    }

    [Fact]
    public void AiIconOpensTheCorrectObjectiveWithoutSendingAndPreservesDraftsContextAndRetry()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var state = ContextMerger.Apply(null, ContextTests.Update()) with { Advice = new(NextSteps: "1. Search for Fixture Item.\n2. Visit the onward town.") };
                var other = state with { CharacterId = "other" };
                var sent = new List<(string Id, string Question, ChatObjectiveContext? Objective)>();
                var fail = true;
                using var view = new AdviceView(() => (null, "Fixture"), states: () => [state, other], compact: true,
                    sendChatRequest: (id, text, keep, images, objective) =>
                    {
                        sent.Add((id, text, objective));
                        return fail ? Task.FromException<string>(new ProtocolException("Fixture failure")) : Task.FromResult("reply");
                    });
                using var form = new Form { ClientSize = new(480, 750), ShowInTaskbar = false, Opacity = 0 };
                form.Controls.Add(view); form.Show(); view.SelectCharacter(state.CharacterId); Application.DoEvents();
                var panels = Children(view).OfType<AdvicePanels>().Single();
                var text = Children(panels).OfType<RichTextBox>().Single();
                var composer = Children(view).OfType<ChatComposerTextBox>().Single();
                var label = Children(view).OfType<Label>().Single(item => item.Name == "ChatObjectiveLabel");
                var remove = Children(view).OfType<Button>().Single(button => button.Name == "RemoveChatObjective");
                composer.Text = "I cannot find the item. Where should I look?";
                Assert.Equal(2, panels.StepQuestionActions.Count);
                var ai = panels.StepQuestionActions[0];
                text.Select(ai.Start, 0); text.ScrollToCaret(); Application.DoEvents();
                var point = text.GetPositionFromCharIndex(ai.Start); point.Offset(2, 3);
                Assert.True(panels.ActivateStepInformation(point));
                Assert.Empty(sent); Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
                Assert.Contains("Search for Fixture Item", label.Text);
                Assert.Equal("I cannot find the item. Where should I look?", composer.Text);
                view.SelectCharacter(other.CharacterId); Assert.False(label.Visible); Assert.Empty(composer.Text);
                view.SelectCharacter(state.CharacterId); Assert.Contains("Fixture Item", label.Text);
                Assert.Equal("I cannot find the item. Where should I look?", composer.Text);
                remove.PerformClick(); Assert.False(label.Visible);
                ai = panels.StepQuestionActions[0]; text.Select(ai.Start, 0);
                typeof(Control).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(text, [new KeyEventArgs(Keys.Enter)]);
                Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
                state = state with { Advice = new(NextSteps: "1. A replacement action."), AssessedAt = state.AssessedAt + 1 };
                view.SelectCharacter(state.CharacterId);
                composer.PressEnter(); Application.DoEvents();
                Assert.Single(sent); Assert.Contains("Search for Fixture Item", sent[0].Objective!.Text);
                Assert.Equal("I cannot find the item. Where should I look?", sent[0].Question);
                Assert.Empty(composer.Text);
                composer.PressKey(Keys.Up);
                Assert.Equal(sent[0].Question, composer.Text); Assert.True(label.Visible);
                fail = false; composer.PressEnter(); Application.DoEvents();
                Assert.Equal(2, sent.Count); Assert.Equal(sent[0].Objective, sent[1].Objective);
                Assert.Empty(composer.Text); Assert.False(label.Visible);
                Assert.Empty(state.NextStepChecks); Assert.Empty(state.History);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    using var preview = new Bitmap(form.Width, form.Height); form.DrawToBitmap(preview, new Rectangle(Point.Empty, form.Size));
                    preview.Save(Path.Combine(output, "next-step-ai.png"));
                    panels.StepQuestionActions[0].Invoke(); Application.DoEvents();
                    using var chat = new Bitmap(form.Width, form.Height); form.DrawToBitmap(chat, new Rectangle(Point.Empty, form.Size));
                    chat.Save(Path.Combine(output, "objective-chat.png"));
                }
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(30))); Assert.Null(failure);
    }

    private static IEnumerable<Control> Children(Control root) => root.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(Children(child)));
    private sealed class Advisor(Func<CharacterState, ContextUpdate, Recommendation> answer) : IAdvisor
    { public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token) => Task.FromResult(answer(state, update)); }
}
