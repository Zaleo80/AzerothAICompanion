using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class AdviceUpdateTests
{
    [Fact]
    public void ChimeHasPcmHeadroomAndSmoothEndpoints()
    {
        using var wave = AdviceChime.Create();
        using var reader = new BinaryReader(wave);
        Assert.Equal("RIFF", new string(reader.ReadChars(4)));
        Assert.Equal(wave.Length - 8, reader.ReadInt32());
        wave.Position = 40;
        Assert.Equal(wave.Length - 44, reader.ReadInt32());
        var samples = Enumerable.Range(0, (int)(wave.Length - 44) / 2).Select(_ => (int)reader.ReadInt16()).ToArray();
        Assert.Equal(0, samples[0]);
        Assert.Equal(0, samples[^1]);
        // Six 40 ms windows separate the two attacks. Measure the trough just before the second.
        var peaks = samples.Chunk(1764).Select(chunk => chunk.Max(x => Math.Abs(x))).ToArray();
        Assert.InRange(peaks[0], 21000, 28000);
        Assert.True(peaks[5] < peaks[0] / 2);
        Assert.InRange(peaks[6], peaks[0] + 1, 29500);
        Assert.True(peaks.Skip(7).All(peak => peak < peaks[6]));
    }

    [Fact]
    public void PurpleGlowPulsesAndFadesTowardTheReadingArea()
    {
        using var image = new System.Drawing.Bitmap(300, 180);
        using var graphics = System.Drawing.Graphics.FromImage(image);
        System.Drawing.Color Sample(double progress, int inset)
        {
            graphics.Clear(System.Drawing.Color.Transparent);
            QuestBriefingPage.DrawGlow(graphics, image.Size, 54, progress);
            return image.GetPixel(inset, 90);
        }
        Assert.Equal(0, Sample(0, 3).A);
        foreach (var peak in new[] { 1d / 6, .5, 5d / 6 })
        {
            var rim = Sample(peak, 3);
            var purple = Sample(peak, 12);
            Assert.True(rim.A > purple.A && rim.G > purple.G);
            Assert.True(purple.B > purple.R && purple.R > purple.G);
            Assert.InRange(Sample(peak, 32).A, 25, purple.A - 1);
            Assert.Equal(0, Sample(peak, 54).A);
        }
        Assert.True(Sample(1d / 3, 3).A < Sample(.5, 3).A / 3);
        Assert.Equal(0, Sample(1, 3).A);
    }

    [Fact]
    public void PublishedAdviceFlashesOnceAndRespectsEachCharactersSavedMute()
    {
        RunSta(() =>
        {
            var directory = Directory.CreateTempSubdirectory("advice-sound-");
            try
            {
                var main = new CharacterState { CharacterId = "Player-main", LastAdviceBatchId = "saved", AssessedAt = 10 };
                var alt = new CharacterState { CharacterId = "Player-alt" };
                List<CharacterState> States() => [main, alt];
                using var view = new AdviceView(() => (null, "Fixture"), states: States, compact: true);
                var dings = 0;
                view.NewAdviceSound += () => dings++;
                using var shell = new MapForm(States, directory.FullName, main.CharacterId, companion: view)
                    { Opacity = 0, ShowInTaskbar = false };
                shell.Show();
                var sound = Children(view).OfType<WowSpeakerButton>().Single();
                var reload = Children(view).OfType<WowReloadButton>().Single(b => b.Name == "ReloadAdvice");
                var page = Assert.IsType<QuestBriefingPage>(sound.Parent!.Parent);
                Assert.Equal(4000, page.GlowDurationMilliseconds);
                Assert.True(sound.Right < reload.Left);
                Assert.False(page.Glowing);
                Assert.Equal(0, dings);
                using var foreground = new Form { Opacity = 0, ShowInTaskbar = false };
                foreground.Show();
                foreground.Activate();
                shell.Enabled = false;
                main = main with { LastAdviceBatchId = "new" };
                Assert.True(SpinWait.SpinUntil(() => { Application.DoEvents(); return page.Glowing; }, 5000));
                shell.Enabled = true;
                Assert.True(page.Glowing);
                Assert.Equal(1, dings);
                Assert.True(SpinWait.SpinUntil(() => { Application.DoEvents(); return !page.Glowing; }, 10000));
                view.SelectCharacter(main.CharacterId);
                Assert.False(page.Glowing);
                sound.PerformClick();
                Assert.True(new SqliteMapPreferencesStore(directory.FullName).Read(main.CharacterId)!.AdviceMuted);
                main = main with { LastAdviceBatchId = "muted" };
                view.SelectCharacter(main.CharacterId);
                Assert.True(page.Glowing);
                shell.SelectCharacter(alt.CharacterId);
                Assert.False(page.Glowing);
                Assert.False(sound.Muted);
                alt = alt with { LastAdviceBatchId = "first", AssessedAt = 20 };
                view.SelectCharacter(alt.CharacterId);
                Assert.Equal(2, dings);
                shell.SelectCharacter(main.CharacterId);
                Assert.True(sound.Muted);
                sound.PerformClick();
                view.SelectCharacter(main.CharacterId);
                Assert.False(page.Glowing);
                Assert.Equal(2, dings);
                Assert.False(new SqliteMapPreferencesStore(directory.FullName).Read(main.CharacterId)!.AdviceMuted);
            }
            finally
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                directory.Delete(true);
            }
        });
    }

    [Fact]
    public void ResizingBriefingInvalidatesTheEntireParchmentIncludingTheOldBorder()
    {
        RunSta(() =>
        {
            using var page = new QuestBriefingPage { Size = new(460, 315) };
            page.CreateControl();
            var invalidated = new List<System.Drawing.Rectangle>();
            page.Invalidated += (_, e) => invalidated.Add(e.InvalidRect);

            foreach (var size in new System.Drawing.Size[] { new(460, 566), new(520, 566), new(460, 315) })
            {
                invalidated.Clear();
                page.Size = size;
                Assert.Contains(page.ClientRectangle, invalidated);
            }
        });
    }

    private sealed class Clock : TimeProvider
    {
        public long Seconds { get; set; } = 10000;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }

    private sealed class Store(CharacterState initial) : ICharacterStore
    {
        public CharacterState State { get; private set; } = initial;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState state, CancellationToken token) { State = state; return Task.CompletedTask; }
    }

    private sealed class Advisor : IAdvisor
    {
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public TaskCompletionSource? Hold { get; set; }
        public async Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token)
        {
            Calls++;
            if (Hold is not null) await Hold.Task.WaitAsync(token);
            if (Fail) throw new HttpRequestException("Test interruption");
            return new Recommendation("Assessment complete.", [], "fake", true,
                Advice: new(Gear: "Keep the equipped belt.", NextSteps: "Visit the trainer."));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UpdateExplainsNewChangesDuringTheRequestAndPreventsDuplicateSubmissions(bool useReloadIcon)
    {
        RunSta(() =>
        {
            var store = CreateStore(false);
            var advisor = new Advisor { Hold = new() };
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            Receipt? receipt = null;
            using var view = new AdviceView(() => (receipt, "Fixture"), async (id, text, keep) =>
            {
                receipt = await engine.AskAsync(id, text, null, false, CancellationToken.None);
                return "reply";
            }, _ => new DesktopReply(1, "reply", receipt, null), () => [store.State], compact: true);
            using var form = new Form { Opacity = 0, ShowInTaskbar = false };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(store.State.CharacterId);
            using var menu = new ToolStripMenuItem("Assistant"); view.PopulateActions(menu);
            var update = menu.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Update advice");
            var reload = Children(view).OfType<Button>().Single(b => b.Name == "ReloadAdvice");
            var age = Children(view).OfType<Label>().Single(c => c.Name == "AdviceUpdateAge");
            void ClickUpdate() { if (useReloadIcon) reload.PerformClick(); else update.PerformClick(); }
            var dings = 0;
            view.NewAdviceSound += () => dings++;
            var page = Children(view).OfType<QuestBriefingPage>().Single();
            ClickUpdate();
            Assert.Equal(0, dings);
            Assert.False(page.Glowing);
            Assert.False(update.Enabled);
            Assert.False(reload.Enabled);
            Assert.Contains("Never", age.Text);
            reload.PerformClick(); update.PerformClick(); Assert.Equal(1, advisor.Calls);
            var current = store.State;
            store.SaveAsync(current with
            {
                Version = 3,
                Sections = new() { ["equipment"] = new("available", 3000, new JsonObject { ["itemId"] = 3 }) },
                PendingEvents = [.. current.PendingEvents, new("session", new(2, "equipment_changed", "belt", 3000))]
            }, CancellationToken.None).GetAwaiter().GetResult();

            advisor.Hold.SetResult();
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!update.Enabled && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(10); }
            Assert.True(update.Enabled);
            Assert.True(reload.Enabled);
            Assert.Contains("Just now", age.Text);
            Assert.Equal(1, dings);
            Assert.True(page.Glowing);
            var briefing = Children(view).OfType<RichTextBox>().Single(c => c.Name == "QuestBriefing");
            Assert.DoesNotContain("Update needed", briefing.Text);
            Assert.DoesNotContain(Children(view), control => control.Name == "AdviceStatus");
            Assert.Equal(2, Assert.Single(store.State.PendingEvents).Event.Sequence);

            ClickUpdate();
            Assert.Equal(2, advisor.Calls); Assert.Empty(store.State.PendingEvents);
            Assert.Equal(2, dings);
            Assert.DoesNotContain("Update needed", briefing.Text);
            Assert.DoesNotContain(Children(view), control => control.Name == "AdviceStatus");
            if (useReloadIcon && Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
            {
                Directory.CreateDirectory(preview);
                var footer = reload.Parent!;
                form.ClientSize = new System.Drawing.Size(500, 400); form.PerformLayout();
                using var frame = new System.Drawing.Bitmap(footer.Width, footer.Height);
                footer.DrawToBitmap(frame, new System.Drawing.Rectangle(System.Drawing.Point.Empty, footer.Size));
                frame.Save(Path.Combine(preview, "reload-advice-footer.png"));
            }
        });
    }

    [Fact]
    public void UpdateAgeTracksAutomaticAssessmentsAndElapsedTimeForTheSelectedCharacter()
    {
        RunSta(() =>
        {
            var clock = new Clock();
            var initial = CreateStore(false).State with { AssessedAt = 9880, FirstPendingAt = 9800, LastPendingAt = 9800 };
            var store = new Store(initial);
            var advisor = new Advisor();
            var engine = new ObservationEngine(store, advisor, clock);
            var other = new CharacterState { CharacterId = "other" };
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [store.State, other], compact: true, timeProvider: clock);
            using var form = new Form { Opacity = 0, ShowInTaskbar = false };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(initial.CharacterId);
            var age = Children(view).OfType<Label>().Single(c => c.Name == "AdviceUpdateAge");
            var reload = Children(view).OfType<Button>().Single(c => c.Name == "ReloadAdvice");
            Assert.False(reload.Enabled);
            Assert.Equal("Last update · 2m ago", age.Text);
            Assert.Equal(0, advisor.Calls);
            view.SelectCharacter(initial.CharacterId);
            Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);

            engine.AskAsync(initial.CharacterId, "Assess pending gameplay changes.", null, true, CancellationToken.None).GetAwaiter().GetResult();
            view.SelectCharacter(initial.CharacterId);
            Assert.Equal(1, advisor.Calls);
            Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
            Assert.Equal("Last update · Just now", age.Text);
            clock.Seconds += 3661;
            store.SaveAsync(store.State with { ImportedAt = clock.Seconds }, CancellationToken.None).GetAwaiter().GetResult();
            view.SelectCharacter(initial.CharacterId);
            Assert.Equal("Last update · 1h 1m ago", age.Text);
            Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
            Assert.Contains("Last advice update:", age.AccessibleDescription);

            view.SelectCharacter(other.CharacterId);
            Assert.Equal("Last update · Never", age.Text);
            view.SelectCharacter(initial.CharacterId);
            Assert.Equal("Last update · 1h 1m ago", age.Text);
            Assert.Equal(1, advisor.Calls);
        });
    }

    [Fact]
    public void AdviceRemainsAvailableThroughChatNavigationAndFailedRequests()
    {
        RunSta(() =>
        {
            var clock = new Clock(); var store = CreateStore(false); var advisor = new Advisor();
            var engine = new ObservationEngine(store, advisor, clock);
            var id = store.State.CharacterId;
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [store.State], compact: true);
            using var form = new Form { Opacity = 0, ShowInTaskbar = false };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(id); 
            var first = engine.AskAsync(id, "Update advice.", null, false, default).GetAwaiter().GetResult();
            view.SelectCharacter(id);
            Assert.Equal(first.BatchId, store.State.LastAdviceBatchId);
            Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
            view.SelectCharacter(id);
            Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);

            // A second assessment at the exact same time/context, with identical advice,
            // is still a new completed operation rather than a timer refresh.
            var second = engine.AskAsync(id, "Update advice again.", null, false, default).GetAwaiter().GetResult();
            Assert.Equal(first.GeneratedAt, second.GeneratedAt);
            Assert.Equal(first.Advice, second.Advice);
            view.SelectCharacter(id); Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
            engine.AskAsync(id, "A manual Chat question.", null, false, default, chat: true).GetAwaiter().GetResult();
            view.SelectCharacter(id); Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
            engine.AskAsync(id, NavigationRequests.Question, null, false, default).GetAwaiter().GetResult();
            view.SelectCharacter(id); Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
            Assert.Equal(second.BatchId, store.State.LastAdviceBatchId);
            advisor.Fail = true;
            Assert.Throws<HttpRequestException>(() => engine.AskAsync(id, "Update advice.", null, false, default).GetAwaiter().GetResult());
            view.SelectCharacter(id); Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
            Assert.Equal(second.BatchId, store.State.LastAdviceBatchId);

            // A newly opened view establishes its baseline from saved advice.
            using var reopened = new AdviceView(() => (null, "Fixture"), states: () => [store.State], compact: true);
            reopened.SelectCharacter(id); reopened.SelectCharacter(id);
            Assert.True(reopened.Controls.OfType<AdvicePanels>().Single().Visible);
        });
    }

    [Theory]
    [InlineData(0, 1000, "Never")]
    [InlineData(1000, 999, "Just now")]
    [InlineData(1000, 1004, "Just now")]
    [InlineData(1000, 1005, "5s ago")]
    [InlineData(1000, 1059, "59s ago")]
    [InlineData(1000, 1060, "1m ago")]
    [InlineData(1000, 4600, "1h ago")]
    [InlineData(1000, 87400, "1d ago")]
    [InlineData(1000, 6340, "1h 29m ago")]
    [InlineData(1000, 193720, "2d 5h 32m ago")]
    public void UpdateAgeFormatsElapsedTime(long assessedAt, long now, string expected)
        => Assert.Equal(expected, AdviceView.FormatAssessmentAge(assessedAt, now));

    [Theory]
    [InlineData("Player-1-1234", "Retail:Player-1-1234")]
    [InlineData("Retail:Player-1-1234", "Player-1-1234")]
    public void NewlyOnboardedCharacterTracksDisplayedLocalPlanUntilFirstAssessment(string id, string otherId)
    {
        RunSta(() =>
        {
            var clock = new Clock();
            var state = new CharacterState { CharacterId = id, Preferences = new() { NeedsOnboarding = false },
                Plan = new([new(1, "Delivery", "TurnIn", null, null, "Turn in Delivery", "", [])], 9000) };
            var other = new CharacterState { CharacterId = otherId };
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [state, other], compact: true, timeProvider: clock);
            using var form = new Form { Opacity = 0, ShowInTaskbar = false };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(id);
            var age = Children(view).OfType<Label>().Single(label => label.Name == "AdviceUpdateAge");
            var paper = Children(view).OfType<RichTextBox>().Single(box => box.Name == "QuestBriefing");
            Assert.Contains("Delivery", paper.Text);
            Assert.DoesNotContain("Confirm the destination before travelling.", paper.Text);
            Assert.Contains("☐ 1.", paper.Text);
            Assert.Equal("Last update · 16m ago", age.Text);
            clock.Seconds += 60;
            state = state with { ImportedAt = clock.Seconds, UncertainBatchId = "pending" };
            view.SelectCharacter(otherId);
            Assert.Equal("Last update · Never", age.Text);
            view.SelectCharacter(id);
            Assert.Equal("Last update · 17m ago", age.Text);
            state = state with { UncertainBatchId = null, AssessedAt = clock.Seconds, LastAdviceBatchId = "first",
                Advice = new(NextSteps: "1. **Visit the trainer**.", Quests: "- Visit the trainer",
                    Professions: "Visit the trainer.\nBring two tokens.", SessionOpening: "Visit the trainer.") };
            view.SelectCharacter(id);
            Assert.Equal(2, paper.Text.Split("Visit the trainer").Length);
            Assert.DoesNotContain("Quests", paper.Text);
            Assert.Contains("Bring two tokens.", paper.Text);
            state = state with { Advice = new(NextSteps: "[clear]"), LastAdviceBatchId = "second" };
            view.SelectCharacter(id);
            Assert.DoesNotContain("Delivery", paper.Text);
            Assert.Equal("Last update · Just now", age.Text);
            state = CharacterGuidance.Reset(state);
            view.SelectCharacter(id);
            Assert.Equal("Last update · Never", age.Text);
        });
    }

    [Fact]
    public void AdviceAgeStartsAtPublicationAndKeepsThePreviousResultDuringProcessingAndFailure()
    {
        RunSta(() =>
        {
            var clock = new Clock();
            var state = CreateStore(false).State with { AssessedAt = 9800, LastAdviceBatchId = "previous" };
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [state], compact: true, timeProvider: clock);
            using var form = new Form { Opacity = 0, ShowInTaskbar = false };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(state.CharacterId);
            var age = Children(view).OfType<Label>().Single(label => label.Name == "AdviceUpdateAge");
            var paper = Children(view).OfType<RichTextBox>().Single(box => box.Name == "QuestBriefing");
            Assert.Equal("Last update · 3m ago", age.Text);
            clock.Seconds += 120;
            state = state with { UncertainBatchId = "processing", UncertainWorkKind = AdviceWorkKind.Advice };
            view.SelectCharacter(state.CharacterId);
            Assert.Contains("Old next step.", paper.Text); Assert.Equal("Last update · 5m ago", age.Text);

            // The result was captured earlier; only now can this view publish it.
            state = state with { UncertainBatchId = null, AssessedAt = clock.Seconds,
                LastAdviceBatchId = "replacement", Advice = new(NextSteps: "Visit the trainer.") };
            clock.Seconds += 45;
            view.SelectCharacter(state.CharacterId);
            Assert.Contains("Visit the trainer.", paper.Text); Assert.DoesNotContain("Old next step.", paper.Text);
            Assert.Equal("Last update · Just now", age.Text);
            clock.Seconds += 60;
            state = state with { UncertainBatchId = "failed", ImportedAt = clock.Seconds };
            view.SelectCharacter(state.CharacterId);
            Assert.Equal("Last update · 1m ago", age.Text); Assert.Contains("Visit the trainer.", paper.Text);
            Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);

            // A distinct completed assessment still publishes even if its prose/time is identical.
            state = state with { UncertainBatchId = null, LastAdviceBatchId = "replacement-again" };
            view.SelectCharacter(state.CharacterId);
            Assert.Equal("Last update · Just now", age.Text);
        });
    }

    [Fact]
    public void NavigationUpdatesNeverRestoreTheRetiredTab()
    {
        RunSta(() =>
        {
            var state=CreateStore(false).State;
            using var view=new AdviceView(()=>(null,"Fixture"),states:()=>[state],compact:true);
            view.SelectCharacter(state.CharacterId);
            var plan=new NavigationPresentation(NavigationRoute.Empty("Fixture"),[],"Old directions",[]);
            foreach(var next in new[]{plan,plan with{Retained=true},plan with{Text="Replacement",Complete=true}})
            {
                view.SetNavigation(state.CharacterId,next);
                Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
                Assert.DoesNotContain(Children(view).OfType<TabPage>(),tab=>tab.Text=="Navigation");
                Assert.DoesNotContain(Children(view),control=>control.Name=="NavigationInstructions");
            }
        });
    }


    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ExplicitUpdateRetriesWithoutRecoveryDialog(bool uncertain, bool useIcon)
    {
        RunSta(() =>
        {
            var store = CreateStore(uncertain);
            var advisor = new Advisor();
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            Receipt? receipt = null;
            var reviews = 0;
            using var view = new AdviceView(() => (receipt, "Fixture"), async (id, text, keep) =>
            {
                receipt = await engine.AskAsync(id, text, null, false, CancellationToken.None);
                return "reply";
            }, _ => new DesktopReply(1, "reply", receipt, null), () => [store.State], recover: _ => { reviews++; return Task.CompletedTask; }, compact: true);
            using var form = new Form { Opacity = 0, ShowInTaskbar = false };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(store.State.CharacterId);
            using var menu = new ToolStripMenuItem("Assistant"); view.PopulateActions(menu);
            var update = menu.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Update advice");
            var briefing = Children(view).OfType<RichTextBox>().Single(c => c.Name == "QuestBriefing");
            Assert.DoesNotContain("review recovery", briefing.Text);
            Assert.DoesNotContain("Update advice", briefing.Text);

            if (useIcon) Children(view).OfType<Button>().Single(b => b.Name == "ReloadAdvice").PerformClick();
            else update.PerformClick();
            Application.DoEvents();

            Assert.Equal(0, reviews);
            if (uncertain) Assert.Contains(store.State.InterruptedRequests, attempt => attempt.BatchId == "interrupted");
            Assert.Equal(1, advisor.Calls);
            Assert.Null(store.State.UncertainBatchId);
            Assert.Empty(store.State.PendingEvents);
            Assert.DoesNotContain("Update needed", briefing.Text);
            Assert.Contains("Visit the trainer", briefing.Text);
            Assert.DoesNotContain(Children(view), control => control.Name == "AdviceStatus");
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AdviceErrorsLeaveNoStatusRowWhenResizing(bool rejectedPlan)
    {
        RunSta(() =>
        {
            var state = CreateStore(false).State;
            var calls = 0;
            using var view = new AdviceView(() => (null, "Fixture"),
                (_, _, _) => { calls++; if (rejectedPlan) throw new RecommendationRejectedException("batch", "Invalid plan");
                    throw new ProviderRejectedException("Waiting for validated context"); },
                states: () => [state], compact: true);
            using var form = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(830, 700) };
            form.Controls.Add(view);
            form.Show();
            view.SelectCharacter(state.CharacterId);
            var reload = Children(view).OfType<Button>().Single(c => c.Name == "ReloadAdvice");
            var page = Children(view).OfType<QuestBriefingPage>().Single();
            reload.PerformClick();
            Children(view).Single(c => c.Name == "WhyThisPlan").Visible = true;
            foreach (var width in new[] { 830, 480, 340, 830 })
            {
                form.ClientSize = new(width, 700);
                Application.DoEvents();
                Assert.DoesNotContain(Children(view), control => control.Name == "AdviceStatus");
                Assert.DoesNotContain(Children(page), control => control.Text.Contains("Waiting for validated context") || control.Text.Contains("Invalid plan"));
                Assert.Equal(1, calls);
            }
        });
    }

    [Fact]
    public void FailedMenuUpdateKeepsPendingChangesAndNextClickCanRecoverAndRetry()
    {
        RunSta(() =>
        {
            var store = CreateStore(false);
            var advisor = new Advisor { Fail = true };
            var engine = new ObservationEngine(store, advisor, TimeProvider.System);
            Receipt? receipt = null;
            var reviews = 0;
            using var view = new AdviceView(() => (receipt, "Fixture"), async (id, text, keep) =>
            {
                receipt = await engine.AskAsync(id, text, null, false, CancellationToken.None);
                return "reply";
            }, _ => new DesktopReply(1, "reply", receipt, null), () => [store.State], recover: async id =>
            {
                reviews++;
                await engine.RecoverAsync(id, CancellationToken.None);
            }, compact: true);
            using var form = new Form { Opacity = 0, ShowInTaskbar = false };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(store.State.CharacterId);
            using var menu = new ToolStripMenuItem("Assistant"); view.PopulateActions(menu);
            var update = menu.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Update advice");
            update.PerformClick(); Application.DoEvents();
            Assert.Equal(1, advisor.Calls); Assert.Equal(0, reviews);
            Assert.Single(store.State.PendingEvents); Assert.NotNull(store.State.UncertainBatchId);
            var briefing = Children(view).OfType<RichTextBox>().Single(c => c.Name == "QuestBriefing");
            Assert.DoesNotContain("review recovery", briefing.Text);

            advisor.Fail = false;
            update.PerformClick(); Application.DoEvents();
            Assert.Equal(2, advisor.Calls); Assert.Equal(0, reviews);
            Assert.Null(store.State.UncertainBatchId); Assert.Empty(store.State.PendingEvents);
            Assert.DoesNotContain("Update needed", briefing.Text);
        });
    }

    [Fact]
    public void ExplicitTravelFactResearchAndAdviceCanRunTogetherAndRejectDuplicates()
    {
        RunSta(() =>
        {
            var state=CreateStore(false).State;var completion=new TaskCompletionSource<string>();var sent=new List<string>();
            using var view=new AdviceView(()=>(null,"Fixture"),(id,question,keep)=>{sent.Add(question);return completion.Task;},
                _=>new DesktopReply(1,"reply",null,null),()=>[state],compact:true);
            using var host=new Form{Opacity=0,ShowInTaskbar=false};host.Controls.Add(view);host.Show();view.SelectCharacter(state.CharacterId);
            var research=NavigationUiTestActions.Research(view);var reload=Children(view).OfType<Button>().Single(b=>b.Name=="ReloadAdvice");
            Assert.Empty(sent);research.PerformClick();Assert.Equal(NavigationRequests.Question,Assert.Single(sent));
            Assert.True(reload.Enabled);
            Assert.False(research.Enabled);
            research.PerformClick();
            Assert.Single(sent);
            reload.PerformClick();
            Assert.Equal(new[] { NavigationRequests.Question, ConversationHistory.UpdateAdviceQuestion }, sent);
            Assert.False(reload.Enabled);
            Assert.False(research.Enabled);
            completion.SetResult("reply");var deadline=DateTime.UtcNow.AddSeconds(5);
            while(!reload.Enabled&&DateTime.UtcNow<deadline){Application.DoEvents();Thread.Sleep(10);}
            Assert.True(reload.Enabled);Assert.DoesNotContain(Children(view).OfType<TabPage>(),tab=>tab.Text=="Navigation");
        });
    }


    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ChatEnterWorksAlongsideAdviceOrNavigationAndShowsItsOwnReply(bool navigation, bool chatFirst)
    {
        RunSta(() =>
        {
            var state = CreateStore(false).State;
            var workDone = new TaskCompletionSource<string>(); var chatDone = new TaskCompletionSource<string>();
            var replies = new Dictionary<string, DesktopReply>();
            var workCalls = 0; var chatCalls = 0;
            using var view = new AdviceView(() => (null, "Fixture"), (id, text, keep) =>
            {
                workCalls++; return workDone.Task;
            }, id => replies.Remove(id, out var reply) ? reply : null, () => [state], compact: true,
                sendChat: async (id, text, keep) =>
                {
                    chatCalls++;
                    var reply = await chatDone.Task;
                    state = state with { Conversation = [new(text, "This is the Chat answer.")] };
                    replies[reply] = new(1, reply, new(1, id, "session", "chat", 2, 3000, "This is the Chat answer.", []), null);
                    return reply;
                }, readModel: () => "fixture-model");
            using var form = new Form { Opacity = 0, ShowInTaskbar = false, Size = new System.Drawing.Size(600, 800) };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(state.CharacterId);
            view.SetNavigation(state.CharacterId, new(NavigationRoute.Empty("Research needed"), [], "Research needed", []));
            var reload = Children(view).OfType<Button>().Single(button => button.Name == "ReloadAdvice");
            var research = NavigationUiTestActions.Research(view);
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            var chatLog = Children(view).OfType<ChatLogText>().Single();
            var chatStatus = Children(view).Single(control => control.Name == "ChatStatus");
            void StartWork() { if(navigation)research.PerformClick();else reload.PerformClick(); }
            void StartChat()
            {
                input.Text = "Show the trainer."; Assert.True(input.CanSend); input.PressEnter();
                Assert.Empty(input.Text); Assert.True(chatStatus.Visible);
                Assert.True(chatLog.PointToScreen(new(0, chatLog.Height)).Y <= chatStatus.PointToScreen(System.Drawing.Point.Empty).Y);
                Assert.True(chatStatus.PointToScreen(new(0, chatStatus.Height)).Y <= input.PointToScreen(System.Drawing.Point.Empty).Y);
                Assert.Contains("Show the trainer.", chatLog.Text);
                var playerStart = chatLog.Text.LastIndexOf('\n') + 1;
                Assert.Contains("Show the trainer.", chatLog.Text[playerStart..]);
                chatLog.Select(playerStart, chatLog.TextLength - playerStart);
                Assert.Equal(ChatSurface.PlayerMessage.ToArgb(), chatLog.SelectionColor.ToArgb());
            }
            if (chatFirst) { StartChat(); Assert.True(reload.Enabled); StartWork(); }
            else { StartWork(); StartChat(); }
            Assert.Equal(1, workCalls); Assert.Equal(1, chatCalls);
            Assert.False(input.CanSend); Assert.Equal(navigation, reload.Enabled); Assert.Equal(!navigation, research.Enabled);
            input.Text = "A draft for my next question.";
            input.PressEnter(); Assert.Equal(1, chatCalls);
            chatDone.SetResult("chat-reply");
            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (!input.CanSend && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(10); }
            Assert.True(input.CanSend); Assert.Equal(navigation, reload.Enabled); Assert.Equal(!navigation, research.Enabled);
            Assert.False(chatStatus.Visible);
            Assert.Equal("A draft for my next question.", input.Text);
            const string response = "[fixture-model]: This is the Chat answer.";
            Assert.Contains(response, chatLog.Text);
            chatLog.Select(chatLog.Text.IndexOf(response, StringComparison.Ordinal), response.Length);
            Assert.Equal(ChatSurface.ModelMessage.ToArgb(), chatLog.SelectionColor.ToArgb());
            Assert.Equal("Old next step.", state.Advice.NextSteps);
            replies["work-reply"] = new(1, "work-reply", null, null);
            workDone.SetResult("work-reply");
            deadline = DateTime.UtcNow.AddSeconds(5);
            while ((!reload.Enabled || !research.Enabled) && DateTime.UtcNow < deadline) { Application.DoEvents(); Thread.Sleep(10); }
            Assert.True(reload.Enabled); Assert.True(research.Enabled); Assert.True(input.CanSend);
        });
    }

    [Fact]
    public void OnlyTheCurrentProgressionActionShowsItsMissingApproach()
    {
        RunSta(() =>
        {
            var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var state=AdviceTravelContinuityTests.Trip(true,(84,"Training court",.812,.66),(84,"Tower entrance",.495,.8674),
                (2339,"Enchanting tutor",.518,.485));
            var itinerary=new ProgressionItinerary([
                new("prepare",1,"Prepare equipment.",[],true,[],[],"",[],RequiresDestination:false),
                ..state.AdviceMapPins.Select((p,i)=>new ItineraryAction($"visit-{i}",i+2,$"Visit {p.Name}.",[],true,[p.Id],[],"",[]))
            ]);
            state=ResearchFixture.Ground(state with {AssessedAt=now, Research=[],
                Advice=new(NextSteps:itinerary.Text,Itinerary:itinerary)},now);
            var original=state.Advice.NextSteps;
            var plan=LocalNavigationPlanner.Build(state,new(84,"City",new(.70943,.72592),null,now,[],""),now);
            var check=Assert.Single(TravelStepChecks.Checks(state,plan,now));
            Assert.Equal(4,plan.FloorChangeBeforeStep);
            Assert.Equal((3, state.AdviceMapPins[1].Id), TravelStepChecks.MapTarget(state, plan, now));
            Assert.Null(TravelStepChecks.MapTarget(state, plan with { Retained = true }, now));
            Assert.Null(TravelStepChecks.MapTarget(state, plan with { RouteDestinationKey = "other" }, now));
            var door = TravelStepChecks.ApproachLeg(plan, state.AdviceMapPins[1].Id);
            Assert.NotNull(door);
            Assert.Equal(2, door.AdviceStep);
            var preview = MapApproach.Project(state.AdviceMapPins[1], door, new MapHierarchy([]), true, true);
            Assert.NotNull(preview);
            Assert.Equal(door.Edge.ShapePoints[^1], preview.Tail[0]);
            Assert.Null(TravelStepChecks.ApproachLeg(plan, state.AdviceMapPins[2].Id));
            Assert.Null(TravelStepChecks.ApproachLeg(plan with { Retained = true }, state.AdviceMapPins[1].Id));
            Assert.Equal(3,check.Key);
            Assert.Contains("floor",check.Value);
            using var panels=new AdvicePanels();
            var paper=Children(panels).OfType<RichTextBox>().Single(box=>box.Name=="QuestBriefing");
            panels.Display(state.Advice,[],state:state,navigationPlan:plan);
            Assert.Contains("Tower entrance",Assert.Single(paper.Lines,line=>line.Contains(check.Value)));
            Assert.Equal(4,panels.StepQuestionActions.Count);
            panels.Display(state.Advice,[],state:state,navigationPlan:plan with {Retained=true});
            Assert.DoesNotContain(check.Value,paper.Text);
            Assert.Empty(TravelStepChecks.Checks(state,plan with {DirectionsCurrent=false},now));
            Assert.Empty(TravelStepChecks.Checks(state,plan with {RouteDestinationKey="other"},now));
            Assert.Empty(TravelStepChecks.Checks(state with {CharacterId="other"},plan,now));
            Assert.Empty(TravelStepChecks.Checks(state with {NavigationOptions=new(Enabled:false)},plan,now));
            Assert.Empty(TravelStepChecks.Checks(state with {Research=[]},plan,now));
            Assert.Empty(TravelStepChecks.Checks(state with {Sections=RetailTests.State(false).Sections},plan,now));
            Assert.Equal(original,state.Advice.NextSteps);
            Assert.Empty(state.NextStepChecks);
        });
    }

    [Fact]
    public void FocusReminderResetsLocallyAndParchmentSelectionRequestsNewAdvice()
    {
        RunSta(() =>
        {
            var state = CreateStore(false).State with
            {
                Activity = new("PvE — Dungeons", "fixture", 1000),
                History = [new("session", new(2, "dungeon_completed", "run", 2000))]
            };
            var sent = new List<string>();
            using var view = new AdviceView(() => (null, "Fixture"), (_, text, _) =>
            {
                sent.Add(text);
                return Task.FromResult("reply");
            }, _ => null, () => [state], compact: true);
            using var shell = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(960, 720) };
            shell.Controls.Add(view);
            shell.Show();
            view.SelectCharacter(state.CharacterId);
            view.FocusReset += selected =>
            {
                Assert.Equal(state.CharacterId, selected.CharacterId);
                state = state with { Activity = null };
            };
            var panels = Children(view).OfType<AdvicePanels>().Single();
            var reminder = Children(panels).OfType<Button>().Single(b => b.Name == "SessionFocusReminder");
            Assert.True(reminder.Visible);
            Assert.Contains("Dungeons", reminder.Text);
            Assert.Empty(panels.ActivityActions);
            reminder.PerformClick();
            Assert.True(panels.FocusMenu.Visible);
            Assert.NotNull(state.Activity);
            var reset = Assert.Single(panels.FocusMenu.Items.OfType<ToolStripMenuItem>());
            Assert.Equal("Reset focus", reset.Text);
            reset.PerformClick();
            Assert.Null(state.Activity);
            Assert.False(reminder.Visible);
            var text = Children(panels).OfType<RichTextBox>().Single(b => b.Name == "QuestBriefing");
            void Click(string title)
            {
                var row = panels.ActivityActions.Single(a => a.Title == title);
                Assert.True(panels.ActivateStepInformation(text.GetPositionFromCharIndex(row.Start + 1)), title);
            }
            Click("Gameplay domains");
            Click("More…");
            Click("Professions & Tradeskills");
            Click("Back");
            Click("Professions & Tradeskills");
            Assert.Empty(sent);
            Assert.Contains("Old next step.", text.Text);
            Click("Gathering");
            Assert.Equal(SessionActivity.Request(state, "Professions & Tradeskills — Gathering"), Assert.Single(sent));
            Assert.Empty(shell.Dialogs());
        });
    }

    private static Store CreateStore(bool uncertain) => new(new CharacterState
    {
        CharacterId = "fixture", SessionId = "session", Version = 2, AssessedVersion = 1,
        UncertainBatchId = uncertain ? "interrupted" : null,
        Sections = new() { ["equipment"] = new("available", 2000, new JsonObject { ["itemId"] = 2 }) },
        AssessedSections = new() { ["equipment"] = new("available", 1000, new JsonObject { ["itemId"] = 1 }) },
        PendingEvents = [new("session", new(1, "equipment_changed", "belt", 2000))],
        Advice = new(Gear: "Old belt advice.", NextSteps: "Old next step.")
    });

    private static IEnumerable<Control> Children(Control root) => root.Controls.Cast<Control>()
        .SelectMany(c => new[] { c }.Concat(Children(c)));

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        Assert.Null(failure);
    }
}
