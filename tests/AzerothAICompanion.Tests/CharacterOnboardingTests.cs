using System.Drawing;
using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class CharacterOnboardingTests
{
    private static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Descendants(child)));
    private static T Find<T>(Control root, string name) where T : Control => Descendants(root).OfType<T>().Single(c => c.Name == name);
    private static void InWindow(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
                action();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(45)), "The onboarding window did not finish."); Assert.Null(failure);
    }
    private static Receipt Result(CharacterSetupContext setup) => new(1, "one", "session", "draft", 1, 1000, "Goals analysed.", [],
        SetupDraft: setup.Draft with { GoalPreferences = GoalSuggestions.Reconcile(setup.Draft.GoalPreferences,
        [new("goal:journey", "Enjoy the journey", "Enjoy the journey", "Goal", "character", "ExplicitStatement", "Enjoy the journey", "", false),
         new("goal:prepare", "Prepare for later adventures", "Prepare gradually", "Goal", "character", "Suggested", "", "Supports your journey", true)]) });
    private static void Preview(Form wizard, string name)
    {
        if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_ONBOARDING_PREVIEW") is not { } directory) return;
        Directory.CreateDirectory(directory); wizard.PerformLayout();
        using var bitmap = new Bitmap(wizard.Width, wizard.Height);
        wizard.DrawToBitmap(bitmap, new(Point.Empty, wizard.Size)); bitmap.Save(Path.Combine(directory, name + ".png"));
    }
    [Fact]
    public void EmbeddedDialogsStayInsideTheShellAndRestoreThePreviousPage()
    {
        InWindow(() =>
        {
            using var shell = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(1040, 720) };
            var home = new Button { Text = "Home" };
            shell.Controls.Add(home);
            shell.Show();
            using var guide = new InstallationWizard(new(), _ => { }, () => null, games: []);
            WowTheme.Apply(shell);
            var setup = guide.ShowInsideAsync(shell);
            var shade = Assert.Single(shell.Controls.OfType<DialogShade>());
            Assert.True(shade.Visible);
            Assert.Equal(shell.ClientRectangle, shade.Bounds);
            Assert.Same(shade, shell.Controls[1]);
            Assert.Equal(WowTheme.Gold, Find<Button>(guide, "SetupAlternate").BackColor);
            Assert.False(home.Enabled);
            Assert.IsType<DialogCard>(shell.Controls[0]);
            Find<Button>(guide, "SetupAlternate").PerformClick();
            var picker = Assert.Single(shell.Dialogs().OfType<GamePathDialog>());
            Assert.False(guide.Enabled);
            Assert.Same(shade, Assert.Single(shell.Controls.OfType<DialogShade>()));
            Assert.Same(shade, shell.Controls[1]);
            Assert.Same(shell, picker.TopLevelControl);
            Assert.Empty(shell.OwnedForms);
            shell.ClientSize = new(620, 420);
            Assert.Equal(shell.ClientRectangle, shade.Bounds);
            Assert.All(shell.Controls.OfType<DialogCard>(), c => Assert.True(shell.ClientRectangle.Contains(c.Bounds)));
            picker.CancelButton!.PerformClick();
            PumpUntil(() => guide.Enabled);
            shell.ClientSize = new(1040, 720);
            Assert.Single(shell.Dialogs());
            Assert.False(home.Enabled);
            Assert.True(guide.Visible);
            Find<Button>(guide, "SetupLater").PerformClick();
            PumpUntil(() => setup.IsCompleted);
            Assert.Equal(DialogResult.Cancel, setup.GetAwaiter().GetResult());
            Assert.True(shade.IsDisposed);
            Assert.Empty(shell.Controls.OfType<DialogShade>());
            Assert.True(home.Enabled);
            using var advanced = new AdvancedCharacterSettingsDialog(["Objectives"]);
            var choice = advanced.ShowInsideAsync(shell);
            Descendants(advanced).OfType<Button>().Single(b => b.Text == "Objectives").PerformClick();
            PumpUntil(() => choice.IsCompleted);
            Assert.Equal(DialogResult.OK, choice.GetAwaiter().GetResult());
            var confirm = EmbeddedDialogs.NotifyAsync(shell, "Proceed?", "Confirm", MessageBoxButtons.YesNo);
            Assert.Null(confirm.Exception);
            var question = Assert.Single(shell.Dialogs());
            Descendants(question).OfType<Button>().Single(b => b.Text == "Yes").PerformClick();
            PumpUntil(() => confirm.IsCompleted);
            Assert.Equal(DialogResult.Yes, confirm.GetAwaiter().GetResult());
            using var about = new AboutForm();
            var completion = about.ShowInsideAsync(shell);
            var escape = Message.Create(about.Handle, 0x0100, (IntPtr)Keys.Escape, IntPtr.Zero);
            Assert.True(about.PreProcessMessage(ref escape));
            PumpUntil(() => completion.IsCompleted);
            Assert.Equal(DialogResult.Cancel, completion.GetAwaiter().GetResult());
            using var focus = new SessionFocusDialog(null);
            var edit = focus.ShowInsideAsync(shell);
            Find<Button>(shell, "DismissDialog").PerformClick();
            PumpUntil(() => edit.IsCompleted);
            Assert.Equal(DialogResult.Cancel, edit.GetAwaiter().GetResult());
            Assert.Empty(shell.Dialogs());
            Assert.True(home.Enabled);
        });
    }

    [Fact]
    public void BankAltListIncludesLocalCharactersWithoutImportingProfiles()
    {
        InWindow(() =>
        {
            var temp = Directory.CreateTempSubdirectory("bank-alt-");
            try
            {
                var game = temp.FullName;
                void Character(string account, string realm, string name)
                {
                    var path = Directory.CreateDirectory(Path.Combine(game, "WTF", "Account", account, realm, name));
                    File.WriteAllText(Path.Combine(path.FullName, "AddOns.txt"), "");
                }
                Character("one", "93", "My-Hero");
                Character("one", "93", "Bank-Alt");
                Character("two", "94", "Other-Hero");
                Character("two", "SavedVariables", "Ignore-Me");
                Assert.Empty(CharacterChoice.LocalNames(game));
                File.WriteAllText(Path.Combine(game, ".flavor.info"), "wowf");
                var state = new CharacterState { CharacterId = "current" };
                state.Sections["character"] = new("available", 1000, new() { ["fullName"] = "My Hero" });
                using var wizard = new CharacterOnboardingWizard(state, null,
                    characters: [new("alt", "Bank Alt"), new("more", "Third Hero")], gameDirectory: game);
                var list = Find<ComboBox>(wizard, "BankAltName");
                Assert.Equal(new[] { "Bank Alt", "Other Hero", "Third Hero" }, list.Items.Cast<string>());
                Assert.Equal("", list.Text);
                Assert.Null(state.Preferences.BankAlt);
            }
            finally { temp.Delete(true); }
        });
    }

    [Fact]
    public void ModalCardsBlockWorkspaceInputWithoutRecoloringRichText()
    {
        InWindow(() =>
        {
            using var shell = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(1040, 720) };
            var workspace = new SplitContainer { Dock = DockStyle.Fill };
            var chat = new ChatLogText { BackColor = Color.Black, ForeColor = Color.Yellow, Text = "Chat", ReadOnly = true };
            var advice = new QuestBriefingText { BackColor = Color.Wheat, Text = "Advice", ReadOnly = true };
            workspace.Panel1.Controls.Add(chat);
            workspace.Panel2.Controls.Add(advice);
            shell.Controls.Add(workspace);
            shell.Show();
            var changes = 0;
            chat.EnabledChanged += (_, _) => changes++;
            advice.EnabledChanged += (_, _) => changes++;
            using var outer = new AboutForm();
            var first = outer.ShowInsideAsync(shell);
            using var inner = new SessionFocusDialog(null);
            var second = inner.ShowInsideAsync(outer);
            Assert.False(DialogCard.IsWindowEnabled(workspace.Handle));
            Assert.True(DialogCard.IsWindowEnabled(chat.Handle));
            Assert.True(DialogCard.IsWindowEnabled(advice.Handle));
            inner.Close();
            PumpUntil(() => second.IsCompleted);
            Assert.False(DialogCard.IsWindowEnabled(workspace.Handle));
            outer.Close();
            PumpUntil(() => first.IsCompleted);
            Assert.True(DialogCard.IsWindowEnabled(workspace.Handle));
            Assert.Equal(0, changes);
        });
    }

    private static void PumpUntil(Func<bool> ready)
    {
        var until = DateTime.UtcNow.AddSeconds(5);
        while (!ready() && DateTime.UtcNow < until) { Application.DoEvents(); Thread.Sleep(10); }
        Assert.True(ready());
    }

    [Fact]
    public void BankRoleSkipsAdventureGoalsAndSavesOnlyOnDone()
    {
        InWindow(() =>
        {
            CharacterPreferences? saved = null;
            var state = new CharacterState { CharacterId="stock" };
            var requests = 0;
            using var wizard = new CharacterOnboardingWizard(state, value => { saved=value; return Task.CompletedTask; },
                (_, setup) => { requests++; return Task.FromResult(Result(setup)); })
                { Opacity=0, ShowInTaskbar=false };
            wizard.Show();
            Find<CheckBox>(wizard,"IsBankAlt").Checked=true;
            Assert.False(Find<CheckBox>(wizard,"HasBankAlt").Enabled);
            var next=Find<Button>(wizard,"OnboardingNext");
            next.PerformClick();
            Assert.Contains("Balance",Find<Label>(wizard,"OnboardingHeading").Text);
            Assert.Equal([5000,5000], Find<GoalBalanceEditor>(wizard,"GoalBalanceEditor").Profile.Goals.Select(g=>g.Weight));
            next.PerformClick();
            Assert.Contains("Your companion",Find<Label>(wizard,"OnboardingHeading").Text);
            next.PerformClick();
            var checklist = Find<TextBox>(wizard,"OnboardingReview").Text;
            foreach (var instruction in new[] { "bank at a banker", "recipe list", "Flight Map at a flight master", "/ai update" })
                Assert.Contains(instruction,checklist);
            Assert.Null(saved);
            next.PerformClick();
            Assert.True(saved?.IsBankAlt);
            Assert.False(saved!.BankAlt!.HasBankAlt);
            Assert.True(saved.GoalPreferences.RelativeBalance);
            Assert.Equal(CharacterOnboardingWizard.BankDescription, saved.Playstyle!.Goals);
            Assert.Equal(0,requests);
            var profile = saved.GoalPreferences with { Goals = [saved.GoalPreferences.Goals[0] with { Weight=6000, Locked=true },
                saved.GoalPreferences.Goals[1] with { Weight=4000 }] };
            using var reopened = new CharacterOnboardingWizard(state with { Preferences = saved with {
                Playstyle = new(Goals:"Keep crafting supplies."), GoalPreferences = profile } },
                discuss: (_, setup) => { requests++; return Task.FromResult(Result(setup)); })
                { Opacity=0, ShowInTaskbar=false };
            reopened.Show();
            Assert.Equal("Keep crafting supplies.",Find<TextBox>(reopened,"Goals").Text);
            Find<Button>(reopened,"OnboardingNext").PerformClick();
            Assert.Equal(profile.Goals,Find<GoalBalanceEditor>(reopened,"GoalBalanceEditor").Profile.Goals);
            Assert.Equal(0,requests);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LinkedBankAltUsesOnlyMatchingCharacterAndEdition(bool retail)
    {
        InWindow(() =>
        {
            var state = RetailTests.State(retail);
            state.Sections["character"].Data!["realm"] = "One";
            var sender = CharacterChoice.From(state with { CharacterId = (retail ? "Retail:" : "") + "Player-main",
                Preferences = new() { BankAlt = new(true, "aster") } }) with { Label = "Sender" };
            foreach (var choice in new[] { sender, sender with { Realm = "Two" }, sender with { Id = RetailTests.State(!retail).CharacterId },
                sender with { BankRecipient = null }, sender with { Id = state.CharacterId } })
            {
                using var wizard = new CharacterOnboardingWizard(state, characters: [choice]) { Opacity = 0, ShowInTaskbar = false };
                wizard.Show();
                var linked = choice == sender;
                Assert.Equal(!linked, Find<CheckBox>(wizard,"IsBankAlt").Visible);
                Assert.Equal(!linked, Find<CheckBox>(wizard,"HasBankAlt").Visible);
                Assert.Equal(!linked, Find<ComboBox>(wizard,"BankAltName").Visible);
                Assert.Equal(linked, Find<CheckBox>(wizard,"IsBankAlt").Checked);
                Assert.False(state.Preferences.IsBankAlt);
            }
        });
    }

    [Fact]
    public void SixStepsAnalyseAutomaticallyAndSaveOnlyTheCharacterProfileOnDone()
    {
        InWindow(() =>
        {
            var state = new CharacterState { CharacterId = "one", Preferences = new(GroupRole: "Healer") { NeedsOnboarding = true } };
            var calls = 0; var saves = 0; CharacterPreferences? saved = null;
            var completion = new TaskCompletionSource<Receipt>(); CharacterSetupContext? captured = null;
            using var wizard = new CharacterOnboardingWizard(state, value => { saved = value; saves++; return Task.CompletedTask; },
                (_, setup) => { calls++; captured = setup; return completion.Task; },
                [new("one", "Self"), new("two", "Quartermaster"), new(ObservationEngine.GeneralChat, "General chat")])
                { Opacity = 0, ShowInTaskbar = false };
            wizard.Show();
            Assert.Equal(new[] { "Describe", "Analyse", "Your goals", "Balance", "Your companion", "Done" }, CharacterOnboardingWizard.Stages);
            Assert.Single(Descendants(wizard).OfType<TextBox>(), box => box.Multiline && !box.ReadOnly);
            Assert.Empty(Descendants(wizard).OfType<TabControl>());
            Assert.Equal(0, calls); Assert.Equal(0, saves);
            Assert.Equal(CompanionMode.Proactive, Find<ComboBox>(wizard, "CompanionMode").SelectedItem);
            Assert.Equal(PreferenceAdaptation.AutomaticUnlocked, Find<ComboBox>(wizard, "AdaptationMode").SelectedItem);
            var bank = Find<ComboBox>(wizard, "BankAltName");
            Assert.False(bank.Enabled);
            Assert.Equal("Quartermaster", Assert.Single(bank.Items.Cast<string>()));
            Find<CheckBox>(wizard, "HasBankAlt").Checked = true;
            Find<Button>(wizard, "OnboardingNext").PerformClick();
            Assert.Equal(0, calls);
            bank.SelectedIndex = 0;
            Find<TextBox>(wizard, "Goals").Text = "Enjoy the journey"; Preview(wizard, "1-describe");
            var next = Find<Button>(wizard, "OnboardingNext"); next.PerformClick();
            Assert.Equal(1, calls); Assert.NotNull(captured);
            Assert.Equal("Enjoy the journey", captured.Draft.Playstyle!.Goals);
            Assert.Contains("02  Analyse", Find<Label>(wizard, "OnboardingHeading").Text);
            Assert.True(Find<ChatProcessingSpinner>(wizard, "GoalAnalysisSpinner").Visible); Assert.False(next.Enabled); Preview(wizard, "2-analyse");
            completion.SetResult(Result(captured with { Draft = captured.Draft with { SoloRole = "Damage" } })); PumpUntil(() => next.Enabled);
            Assert.Contains("03  Your goals", Find<Label>(wizard, "OnboardingHeading").Text);
            var list = Find<ListBox>(wizard, "OnboardingGoals"); Assert.Equal(2, list.Items.Count);
            Assert.All(list.Items.Cast<GoalSuggestion>(), item => { Assert.Equal("Selected", item.Status); Assert.Equal("character", item.Scope); });
            Assert.DoesNotContain(Descendants(wizard), control => control.Name is "BalanceProfileScope" or "ConfirmGoalSelection" or "IdentifyGoals" or "SuggestComplementaryGoals");
            list.SelectedIndex = 1; Find<Button>(wizard, "RemoveGoal").PerformClick(); Assert.Single(list.Items);
            Find<TextBox>(wizard, "NewGoalTitle").Text = "Learn with friends"; Find<Button>(wizard, "AddGoal").PerformClick(); Assert.Equal(2, list.Items.Count); Preview(wizard, "3-goals");
            var goalType = Find<ComboBox>(wizard, "GoalType");
            Assert.Equal(GoalTypes.Values, goalType.Items.Cast<string>().ToArray());
            goalType.SelectedItem = "Habit";
            typeof(ComboBox).GetMethod("OnSelectionChangeCommitted", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(goalType, [EventArgs.Empty]);
            Assert.Equal("Habit", ((GoalSuggestion)list.SelectedItem!).GoalType);
            var avoid = Find<Button>(wizard, "AddAvoidance");
            var domain = Find<TextBox>(wizard, "AvoidanceElement");
            Assert.False(avoid.Enabled);
            domain.Text = "Long queues while playing alone";
            avoid.PerformClick();
            Assert.Contains("Prefer to avoid", list.GetItemText(list.SelectedItem));
            Assert.False(Find<ComboBox>(wizard, "GoalTiming").Enabled);
            Assert.False(goalType.Enabled);
            Find<Button>(wizard, "RemoveGoal").PerformClick();
            Assert.Equal(2, list.Items.Count);
            domain.Text = "Long queues while playing alone";
            avoid.PerformClick();
            Find<Button>(wizard, "OnboardingBack").PerformClick(); next.PerformClick(); Assert.Equal(1, calls);
            next.PerformClick(); Assert.Contains("04  Balance", Find<Label>(wizard, "OnboardingHeading").Text);
            Assert.Empty(Descendants(wizard).OfType<NumericUpDown>());
            var editor = Descendants(wizard).OfType<GoalBalanceEditor>().Single();
            var slider = Descendants(editor).OfType<GoalImportanceSlider>().First();
            typeof(Control).GetMethod("OnKeyDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(slider, [new KeyEventArgs(Keys.End)]);
            Assert.Equal(10000, editor.Profile.Goals.Sum(goal => goal.Weight));
            var active = editor.Profile.Goals.Where(goal => !goal.Rejected).ToList();
            Assert.True(active.Min(goal => goal.Weight) > 0); Assert.True(active.Max(goal => goal.Weight) <= 2 * active.Min(goal => goal.Weight));
            Assert.Same(slider, Descendants(editor).OfType<GoalImportanceSlider>().First()); Preview(wizard, "4-balance");
            next.PerformClick(); Assert.Contains("05  Your companion", Find<Label>(wizard, "OnboardingHeading").Text); Preview(wizard, "5-companion");
            next.PerformClick(); Assert.Contains("06  Done", Find<Label>(wizard, "OnboardingHeading").Text);
            var review = Find<TextBox>(wizard, "OnboardingReview").Text;
            Assert.Contains("Prefer to avoid (optional tips only)", review);
            Assert.Contains("Habit · Learn with friends", review);
            Assert.Contains(FirstCharacterTips.CharacterChecklist, review);
            Assert.Contains("Bank alt: Quartermaster", review);
            Assert.Contains("Preferred solo role: Damage", review);
            Assert.Contains("Preferred group role: Healer", review);
            Assert.Null(state.Preferences.BankAlt);
            Assert.Contains("Enjoy the journey", review); Assert.Contains("Learn with friends", review); Assert.Contains("Proactive", review); Assert.Contains("Automatic", review);
            Assert.Equal(0, saves); Assert.Null(state.Preferences.Playstyle); Preview(wizard, "6-done"); next.PerformClick();
            Assert.Equal(1, saves); Assert.Equal(DialogResult.OK, wizard.DialogResult);
            Assert.Equal("character", saved!.GoalPreferences.Scope); Assert.Equal(10000, saved.GoalPreferences.Goals.Sum(goal => goal.Weight));
            Assert.Equal("Long queues while playing alone", Assert.Single(GoalSuggestions.Avoided(saved.GoalPreferences)));
            Assert.Equal("Habit", saved.GoalPreferences.Goals.Single(g => g.Title == "Learn with friends").GoalType);
            Assert.DoesNotContain(saved.GoalPreferences.Goals, g => g.Title == "Long queues while playing alone");
            Assert.True(saved.GoalPreferences.StructuredSelectionConfirmed); Assert.Equal("Enjoy the journey", saved.Playstyle!.Goals);
            Assert.True(saved.Playstyle.UnifiedDescription); Assert.Equal("Healer", saved.GroupRole);
            Assert.Equal("Damage", saved.SoloRole);
            Assert.Equal(new BankAltPreference(true, "Quartermaster"), saved.BankAlt);
            using var reopened = new CharacterOnboardingWizard(state with { Preferences = saved });
            Assert.Contains(Find<ListBox>(reopened, "OnboardingGoals").Items.Cast<GoalSuggestion>(), s => s.Kind == "Avoidance" && s.Title == "Long queues while playing alone");
            Assert.Equal("Quartermaster", Find<ComboBox>(reopened, "BankAltName").Text);
            Assert.Empty(state.Conversation); Assert.Null(state.Preferences.Playstyle);
        });
    }

    [Fact]
    public void ReanalysisReplacesEquivalentExistingRowsAndKeepsTheirCombinedBalancePrivateUntilDone()
    {
        InWindow(() =>
        {
            var profile = new GoalPreferenceProfile { StructuredSelectionConfirmed = true, InitialGoalsTextHash = NavigationNetworks.Fingerprint("My description"),
                Goals = [new("first", "The first wording", 3500), new("alias", "The same outcome in other words", 2500), new("other", "A different ambition", 4000)] };
            var state = new CharacterState { CharacterId = "one", Preferences = new() { GoalPreferences = profile,
                Playstyle = new(Goals: "My description") { UnifiedDescription = true } } };
            var calls = 0; var saves = 0;
            using var wizard = new CharacterOnboardingWizard(state, _ => { saves++; return Task.CompletedTask; }, (_, setup) =>
            {
                calls++;
                var proposals = new List<GoalSuggestion>
                {
                    new("first", "One intended outcome", "Combined intention", "Goal", "character", "Suggested", "", "Equivalent outcomes", true) { EquivalentIds = ["first", "alias"] },
                    new("other", "A different ambition", "Separate intended outcome", "Goal", "character", "Suggested", "", "Different outcome", true) { EquivalentIds = ["other"] }
                };
                return Task.FromResult(new Receipt(1, "one", "session", "draft", 1, 1000, "Reconciled", [],
                    SetupDraft: setup.Draft with { GoalPreferences = GoalSuggestions.Reconcile(setup.Draft.GoalPreferences, proposals) }));
            }) { Opacity = 0, ShowInTaskbar = false };
            wizard.Show(); Assert.Equal(0, calls); Find<Button>(wizard, "OnboardingNext").PerformClick(); Assert.Equal(1, calls);
            var list = Find<ListBox>(wizard, "OnboardingGoals"); Assert.Equal(2, list.Items.Count);
            Assert.Equal(new[] { "One intended outcome", "A different ambition" }, list.Items.Cast<GoalSuggestion>().Select(item => item.Title));
            Find<Button>(wizard, "OnboardingNext").PerformClick();
            Assert.Equal(new[] { 6000, 4000 }, Descendants(wizard).OfType<GoalBalanceEditor>().Single().Profile.Goals.Select(goal => goal.Weight));
            Assert.Equal(0, saves); Assert.Equal(3, state.Preferences.GoalPreferences.Goals.Count);
            Find<Button>(wizard, "OnboardingLater").PerformClick(); Assert.Equal(0, saves);
        });
    }

    [Fact]
    public void InterestsOnlyDraftCanBeEditedLocallyAndSavedWithoutAllocatingGoalWeights()
    {
        InWindow(() =>
        {
            const string text = "I enjoy dungeons and would rather avoid raids";
            var state = RetailTests.State();
            CharacterPreferences? saved = null;
            int calls = 0;
            using var wizard = new CharacterOnboardingWizard(state, p => { saved = p; return Task.CompletedTask; }, (_, setup) =>
            {
                calls++;
                var profile = GameplayInterests.Merge(GoalSuggestions.Reconcile(setup.Draft.GoalPreferences, []),
                    [new("G04", 2, "I enjoy dungeons") { ElementId = "Dungeons" },
                        new("G04", -1, "would rather avoid raids") { ElementId = "Raids" }], text);
                return Task.FromResult(new Receipt(1, state.CharacterId, state.SessionId, "draft", 1, 1000, "Interests", [],
                    SetupDraft: setup.Draft with { GoalPreferences = profile }));
            }) { Opacity = 0, ShowInTaskbar = false };
            wizard.Show();
            Find<TextBox>(wizard, "Goals").Text = text;
            var next = Find<Button>(wizard, "OnboardingNext");
            next.PerformClick();
            var entries = Find<ComboBox>(wizard, "GameplayInterests");
            Assert.True(entries.Visible);
            Assert.Equal(2, entries.Items.Count);
            Assert.Empty(Find<ListBox>(wizard, "OnboardingGoals").Items);
            Find<ComboBox>(wizard, "InterestLevel").SelectedIndex = 2;
            Find<TextBox>(wizard, "InterestCondition").Text = "with friends";
            entries.SelectedIndex = 1;
            Find<Button>(wizard, "RemoveInterest").PerformClick();
            Assert.Single(entries.Items.Cast<string>());
            Assert.Contains("with friends", entries.Text);
            Find<Button>(wizard, "OnboardingBack").PerformClick();
            next.PerformClick();
            Assert.Equal(1, calls);
            next.PerformClick();
            next.PerformClick();
            next.PerformClick();
            Assert.Null(saved);
            Assert.Contains("Favourite · with friends", Find<TextBox>(wizard, "OnboardingReview").Text);
            next.PerformClick();
            Assert.Equal(1, calls);
            Assert.Empty(saved!.GoalPreferences.Goals);
            Assert.Equal(3, Assert.Single(saved.GoalPreferences.Interests, i => !i.Removed).Weight);
            Assert.Equal(text, saved.Playstyle!.Goals);
            using var reopened = new CharacterOnboardingWizard(state with { Preferences = saved }, discuss:
                (_, _) => throw new InvalidOperationException("Unchanged wording must not cause reanalysis."))
                { Opacity = 0, ShowInTaskbar = false };
            reopened.Show();
            Find<Button>(reopened, "OnboardingNext").PerformClick();
            Assert.Contains("with friends", Find<ComboBox>(reopened, "GameplayInterests").Text);
            Find<Button>(reopened, "RemoveInterest").PerformClick();
            Assert.False(Find<GameplayInterestEditor>(reopened, "InterestEditor").Visible);
            Find<Button>(reopened, "OnboardingLater").PerformClick();
            Assert.Equal(3, Assert.Single(saved.GoalPreferences.Interests, i => !i.Removed).Weight);
        });
    }

    [Fact]
    public void AnalysisFailureDoesNotRetryOrSaveAndCancelIgnoresLateResults()
    {
        InWindow(() =>
        {
            var calls = 0; var saves = 0;
            var completion = new TaskCompletionSource<Receipt>(); CharacterSetupContext? setup = null;
            using var wizard = new CharacterOnboardingWizard(new() { CharacterId = "one" }, _ => { saves++; return Task.CompletedTask; },
                (_, value) => { calls++; setup = value; return calls == 1 ? Task.FromException<Receipt>(new InvalidOperationException("Analysis unavailable")) : completion.Task; })
                { Opacity = 0, ShowInTaskbar = false };
            wizard.Show(); Find<TextBox>(wizard, "Goals").Text = "Enjoy the journey";
            Find<Button>(wizard, "OnboardingNext").PerformClick();
            Assert.Equal(1, calls); Assert.Equal(0, saves); Assert.Contains("Analysis unavailable", Find<Label>(wizard, "OnboardingNotice").Text);
            Assert.True(Find<Button>(wizard, "RetryGoalAnalysis").Visible); Assert.True(Find<Button>(wizard, "ContinueGoalsManually").Visible);
            Application.DoEvents(); Assert.Equal(1, calls);
            Find<Button>(wizard, "RetryGoalAnalysis").PerformClick(); Assert.Equal(2, calls);
            Find<Button>(wizard, "OnboardingLater").PerformClick(); completion.SetResult(Result(setup!)); Application.DoEvents(); Assert.Equal(0, saves);
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EarlierReviewWithMissingRolesUsesExistingDescriptionOnceAndDiscardsStaleRoles(bool retail)
    {
        InWindow(() =>
        {
            const string description = "Enjoy the journey, deal damage solo and heal groups";
            var profile = new GoalPreferenceProfile { GoalReviewVersion = 1, StructuredSelectionConfirmed = true,
                InitialGoalsTextHash = NavigationNetworks.Fingerprint(description) };
            var state = RetailTests.State(retail) with { Preferences = new() { GoalPreferences = profile,
                Playstyle = new(Goals: description) { UnifiedDescription = true } } };
            var calls = 0;
            CharacterPreferences? saved = null;
            using var wizard = new CharacterOnboardingWizard(state, value => { saved = value; return Task.CompletedTask; },
                (_, setup) =>
                {
                    calls++;
                    return Task.FromResult(Result(setup with { Draft = setup.Draft with { SoloRole = "Damage", GroupRole = "Healer" } }));
                }) { Opacity = 0, ShowInTaskbar = false };
            wizard.Show();
            var next = Find<Button>(wizard, "OnboardingNext");
            next.PerformClick();
            Assert.Equal(1, calls);
            Find<Button>(wizard, "OnboardingBack").PerformClick();
            Find<TextBox>(wizard, "Goals").Clear();
            for (var i = 0; i < 5; i++) next.PerformClick();
            Assert.Equal(1, calls);
            Assert.Equal("Unspecified", saved!.SoloRole);
            Assert.Equal("Unspecified", saved.GroupRole);
        });
    }

    [Fact]
    public void ExistingAdjustedWeightsModesAndLegacyProseSurviveReopeningWithoutAnalysis()
    {
        InWindow(() =>
        {
            var description = "Enjoy the journey";
            var profile = new GoalPreferenceProfile { GoalReviewVersion = GoalSuggestions.ReviewVersion, StructuredSelectionConfirmed = true, InitialGoalsTextHash = NavigationNetworks.Fingerprint(description),
                Goals = [new("goal:one", "First goal", 6000), new("goal:two", "Second goal", 4000)],
                Companion = CompanionMode.Minimal, CompanionOverride = true, Adaptation = PreferenceAdaptation.Suggest, AdaptationOverride = true };
            profile = profile with { Suggestions = GoalSuggestions.Current(profile) };
            var state = new CharacterState { CharacterId = "one", Preferences = new() { GoalPreferences = profile,
                Playstyle = new(Goals: description) { UnifiedDescription = true } } };
            CharacterPreferences? saved = null;
            using var wizard = new CharacterOnboardingWizard(state, value => { saved = value; return Task.CompletedTask; },
                (_, _) => throw new InvalidOperationException("Unchanged profiles must not request analysis")) { Opacity = 0, ShowInTaskbar = false };
            wizard.Show(); var next = Find<Button>(wizard, "OnboardingNext");
            for (var i = 0; i < 5; i++) next.PerformClick();
            Assert.Equal(new[] { 6000, 4000 }, saved!.GoalPreferences.Goals.Select(goal => goal.Weight));
            Assert.Equal(CompanionMode.Minimal, saved.GoalPreferences.Companion); Assert.Equal(PreferenceAdaptation.Suggest, saved.GoalPreferences.Adaptation);
            var legacy = new CharacterPlaystyle(new string('e', 4000), new string('p', 4000), new string('s', 4000), new string('g', 4000), Goals: new string('w', 4000));
            state = state with { Preferences = state.Preferences with { Playstyle = legacy } };
            using var old = new CharacterOnboardingWizard(state) { Opacity = 0, ShowInTaskbar = false }; old.Show();
            var text = Find<TextBox>(old, "Goals").Text;
            Assert.Equal(legacy.Describe(), text); Assert.Contains(new string('e', 4000), text); Assert.Contains(new string('w', 4000), text);
            new CharacterPlaystyle(Goals: text) { UnifiedDescription = true }.Validate();
            Find<Button>(old, "OnboardingLater").PerformClick(); Assert.Equal(legacy, state.Preferences.Playstyle);
        });
    }

    [Fact]
    public void DescriptionExampleIsEditableOptionalAndNeverSavedOnCancel()
    {
        InWindow(() =>
        {
            var state = new CharacterState { CharacterId = "example" }; var saved = false;
            using var wizard = new CharacterOnboardingWizard(state, _ => { saved = true; return Task.CompletedTask; }) { Opacity = 0, ShowInTaskbar = false };
            wizard.Show(); var text = Find<TextBox>(wizard, "Goals"); Assert.Empty(text.Text);
            Assert.Contains("eventually become a Holy raid healer", Find<Label>(wizard, "GoalsExample").Text);
            Find<Button>(wizard, "UseDescriptionExample").PerformClick(); Assert.Equal(CharacterOnboardingWizard.DescriptionExample, text.Text);
            text.Text = "My own edited ideal experience.";
            Find<Button>(wizard, "OnboardingLater").PerformClick(); Assert.False(saved); Assert.Null(state.Preferences.Playstyle);
        });
    }

    [Fact]
    public void FirstCharacterWaitsForConnectionDialogThenOpensDescribeOnce()
    {
        InWindow(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "first-character-" + Guid.NewGuid());
            try
            {
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, ".flavor.info"), "wowf");
                var states = new List<CharacterState>();
                string? active = null;
                using var map = new MapForm(() => states, directory, ObservationEngine.GeneralChat,
                    saveCharacterPreferences: (_, _) => throw new InvalidOperationException("No save before Done"),
                    readActiveCharacter: () => active)
                    { Opacity = 0, ShowInTaskbar = false };
                map.Show();
                using var connection = new WowSettingsDialog(new() { GameDirectory = directory }, [])
                    { Opacity = 0, ShowInTaskbar = false };
                var shown = 0;
                var deferred = true;
                var heading = "";
                var description = "";
                using var dismiss = new System.Windows.Forms.Timer { Interval = 20 };
                dismiss.Tick += (_, _) =>
                {
                    if (map.Dialogs().OfType<CharacterOnboardingWizard>().FirstOrDefault() is not { } wizard) return;
                    try
                    {
                        shown++;
                        deferred &= !connection.Visible;
                        heading = Find<Label>(wizard, "OnboardingHeading").Text;
                        description = Find<TextBox>(wizard, "Goals").Text;
                    }
                    finally { wizard.Close(); }
                };
                dismiss.Start();
                var detected = false;
                var bothPaths = false;
                connection.Shown += (_, _) =>
                {
                    try
                    {
                        detected = Find<Button>(connection, "ForeverInstall").Enabled;
                        Preview(connection, "connection");
                        Assert.IsType<DialogCard>(map.Controls[0]);
                        Assert.Same(map, connection.TopLevelControl);
                        Assert.Empty(map.OwnedForms);
                        bothPaths = Find<TextBox>(connection, "ForeverFolder").Visible && Find<TextBox>(connection, "RetailFolder").Visible;
                        states.Add(new() { CharacterId = "first" });
                        active = "first";
                        map.SelectCharacter("first");
                        deferred &= !map.Dialogs().OfType<CharacterOnboardingWizard>().Any();
                    }
                    finally { connection.Close(); }
                };
                var setup = connection.ShowInsideAsync(map);
                PumpUntil(() => setup.IsCompleted);
                map.SelectCharacter("first");
                PumpUntil(() => shown > 0);
                map.SelectCharacter("first");
                Application.DoEvents();
                Assert.True(detected && bothPaths && deferred);
                Assert.Contains("Describe", heading);
                Assert.Empty(description);
                Assert.Equal(1, shown);
            }
            finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        });
    }

    [Fact]
    public void OnlyFreshMatchingActiveCharacterCanStartOnboardingEvenAfterDeferredSwitch()
    {
        InWindow(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "registration-" + Guid.NewGuid());
            try
            {
                var existing = new CharacterState { CharacterId = "first", Preferences = new() { Playstyle = new(Goals: "Explore") } };
                var registered = new CharacterState { CharacterId = "second" };
                registered.Sections["character"] = new("available", 1000, new() { ["fullName"] = "Second Adventurer" });
                var states = new List<CharacterState> { existing };
                string? active = null;
                var titles = new List<string>();
                var saves = 0;
                using var form = new MapForm(() => states, directory, existing.CharacterId,
                    saveCharacterPreferences: (_, _) => { saves++; return Task.CompletedTask; },
                    readActiveCharacter: () => active)
                    { Opacity = 0, ShowInTaskbar = false };
                using var dismiss = new System.Windows.Forms.Timer { Interval = 20 };
                dismiss.Tick += (_, _) =>
                {
                    if (form.Dialogs().OfType<CharacterOnboardingWizard>().FirstOrDefault() is not { } wizard) return;
                    titles.Add(wizard.Text);
                    Find<Button>(wizard, "OnboardingLater").PerformClick();
                };
                dismiss.Start();
                form.Show();
                states.Add(registered);
                // The last saved character is new, but the currently logged-in character is set up.
                form.SelectCharacter(registered.CharacterId);
                Application.DoEvents();
                Assert.Empty(form.Dialogs().OfType<CharacterOnboardingWizard>());
                active = existing.CharacterId;
                form.SelectCharacter(existing.CharacterId);
                form.SelectCharacter(registered.CharacterId);
                Application.DoEvents();
                Assert.Empty(form.Dialogs().OfType<CharacterOnboardingWizard>());
                // Switch while BeginInvoke is pending, then lose reception before another callback.
                active = registered.CharacterId;
                form.SelectCharacter(active);
                active = existing.CharacterId;
                Application.DoEvents();
                active = registered.CharacterId;
                form.SelectCharacter(active);
                active = null;
                Application.DoEvents();
                Assert.Empty(form.Dialogs().OfType<CharacterOnboardingWizard>());
                Assert.Empty(titles);
                active = registered.CharacterId;
                form.SelectCharacter(active);
                Application.DoEvents();
                Assert.Empty(form.Dialogs().OfType<CharacterOnboardingWizard>());
                Assert.Empty(titles);
                // Only a first-time installation still offers the wizard automatically.
                states.Remove(existing);
                form.SelectCharacter(active);
                PumpUntil(() => titles.Count > 0);
                form.SelectCharacter(active);
                Application.DoEvents();
                Assert.Empty(form.Dialogs().OfType<CharacterOnboardingWizard>());
                Assert.Equal("Preferences — Second Adventurer", Assert.Single(titles));
                Assert.Equal(0, saves);
            }
            finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        });
    }

    [Fact]
    public void AddCharacterConfirmsFreshIdentityAndKeepsTheProfilePrivateUntilDone()
    {
        InWindow(() =>
        {
            var directory=Path.Combine(Path.GetTempPath(),"registration-ui-"+Guid.NewGuid());
            try
            {
                var store=new SqliteCharacterStore(directory);
                var runtime=new RuntimeSettings(new BridgeSettings { StateDirectory=directory, EnableVisualLocationCapture=true });
                using var worker=new BridgeWorker(runtime,
                    store,new(store,new NoRegistrationAdvice(),TimeProvider.System),
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<BridgeWorker>.Instance);
                worker.Characters["Player-main"]=new() { CharacterId="Player-main",Preferences=new() { Playstyle=new(), BankAlt=new(true,"Second Adventurer") } };
                string? active=null;
                using var form=new MapForm(()=>worker.Characters.Values.ToList(),directory,"Player-main",
                    saveCharacterPreferences:worker.SaveCharacterPreferencesAsync,readActiveCharacter:()=>active,
                    beginRegistration:worker.BeginRegistration) { Opacity=0,ShowInTaskbar=false };
                form.Show();
                var menu=form.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(m=>m.Text=="Character");
                menu.DropDownItems.OfType<ToolStripMenuItem>().Single(m=>m.Text=="Add new character…").PerformClick();
                PumpUntil(()=>form.Dialogs().Any(d=>d.Name=="AddCharacter"));
                var add=form.Dialogs().Single(d=>d.Name=="AddCharacter");
                var confirm=Find<Button>(add,"ConfirmCharacter");
                var retail=Directory.CreateDirectory(Path.Combine(directory,"_retail_")).FullName;
                File.WriteAllText(Path.Combine(retail,".flavor.info"),"wow");
                File.WriteAllText(Path.Combine(retail,"Wow.exe"),"");
                runtime.FollowVisibleGame(runtime.Current,[new(retail,true)]);
                var install=Find<Button>(add,"InstallCollector");
                PumpUntil(()=>install.Visible);
                Assert.Equal("Install Retail addon",install.Text);
                Assert.False(confirm.Enabled);
                install.PerformClick();
                PumpUntil(()=>form.Dialogs().Any(d=>d.Text=="Install addon"));
                var prompt=form.Dialogs().Single(d=>d.Text=="Install addon");
                prompt.CancelButton!.PerformClick();
                PumpUntil(()=>!form.Dialogs().Contains(prompt));
                Assert.False(BundledAssets.HasAddon(retail));
                runtime.FollowVisibleGame(runtime.Current,[]);
                PumpUntil(()=>!install.Visible);
                var incoming=ContextTests.Update() with { CharacterId="Player-alt" };
                incoming.Sections["character"].Data!["fullName"]="Second Adventurer";
                worker.ImportVisualAsync(ObservationProtocol.Read(JsonSerializer.Serialize(incoming,Protocol.Json)),default)
                    .GetAwaiter().GetResult();
                Assert.False(confirm.Enabled);
                active=incoming.CharacterId;
                PumpUntil(()=>confirm.Enabled);
                confirm.PerformClick();
                PumpUntil(()=>form.Dialogs().OfType<CharacterOnboardingWizard>().Any());
                var wizard=form.Dialogs().OfType<CharacterOnboardingWizard>().Single();
                Assert.Equal("Preferences — Second Adventurer",wizard.Text);
                Assert.False(Find<CheckBox>(wizard,"IsBankAlt").Visible);
                Assert.True(Find<CheckBox>(wizard,"IsBankAlt").Checked);
                var next=Find<Button>(wizard,"OnboardingNext");
                next.PerformClick();
                next.PerformClick(); next.PerformClick();
                Assert.Single(worker.Characters);
                next.PerformClick();
                PumpUntil(()=>worker.Characters.Count==2 && !form.HasModalPage());
                Assert.True(worker.Characters[incoming.CharacterId].Preferences.IsBankAlt);
            }
            finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory,true); }
        });
    }

    [Fact]
    public void WowSettingsDetectBothFoldersAndSaveIndependentConnectionsWithoutScrolling()
    {
        InWindow(() =>
        {
            var root=Directory.CreateTempSubdirectory("wow-settings-");
            try
            {
                var forever=root.CreateSubdirectory("_forever_").FullName;
                var retail=root.CreateSubdirectory("_retail_").FullName;
                File.WriteAllText(Path.Combine(forever,".flavor.info"),"wowf");
                File.WriteAllText(Path.Combine(retail,".flavor.info"),"wow");
                File.WriteAllText(Path.Combine(retail,"Wow.exe"),"");
                var file=Path.Combine(forever,"WTF","Account","sample","SavedVariables","AIAssistant.lua");
                using var shell=new Form { ClientSize=new(1024,680), Opacity=0, ShowInTaskbar=false };
                shell.Show();
                using var dialog=new WowSettingsDialog(new BridgeSettings().WithGame(forever,file),[]);
                dialog.Location=new(140,140);
                var task=dialog.ShowInsideAsync(shell);
                PumpUntil(()=>dialog.Visible);
                var viewport=Assert.IsType<Panel>(dialog.Parent);
                Assert.False(viewport.VerticalScroll.Visible || viewport.HorizontalScroll.Visible);
                var layout=Assert.IsType<TableLayoutPanel>(dialog.Controls[0]);
                Assert.False(layout.VerticalScroll.Visible || layout.HorizontalScroll.Visible);
                Assert.Equal(forever,Find<TextBox>(dialog,"ForeverFolder").Text);
                var path=Find<TextBox>(dialog,"RetailFolder");
                Assert.Equal(retail,path.Text);
                path.Text=forever;
                Assert.False(Find<Button>(dialog,"RetailInstall").Enabled);
                path.Text=retail;
                Find<RadioButton>(dialog,"RetailActive").Checked=true;
                dialog.AcceptButton!.PerformClick();
                PumpUntil(()=>task.IsCompleted);
                Assert.Equal(retail,dialog.Settings.GameDirectory);
                Assert.Equal(file,dialog.Settings.AccountFiles["Forever"]);
                Assert.Equal("",dialog.Settings.AccountFiles["Retail"]);
                Assert.False(BundledAssets.HasAddon(retail));
            }
            finally { root.Delete(true); }
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RegistrationOffersOnlyTheVisibleMissingCollector(bool toRetail)
    {
        var root=Directory.CreateTempSubdirectory("registration-switch-");
        try
        {
            string Game(string folder, string flavor)
            {
                var path=root.CreateSubdirectory(folder).FullName;
                File.WriteAllText(Path.Combine(path,".flavor.info"),flavor);
                File.WriteAllText(Path.Combine(path,"Wow.exe"),"");
                return path;
            }
            var retail=Game("_retail_","wow");
            var forever=Game("_forever_","wowf");
            var source=toRetail ? forever : retail;
            var target=toRetail ? retail : forever;
            var initial=new BridgeSettings { StateDirectory=root.FullName, EnableVisualLocationCapture=true }
                .WithGame(source,"original account");
            var runtime=new RuntimeSettings(initial);
            var store=new SqliteCharacterStore(root.FullName);
            using var worker=new BridgeWorker(runtime,store,new(store,new NoRegistrationAdvice(),TimeProvider.System),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<BridgeWorker>.Instance);
            using var registration=worker.BeginRegistration();
            runtime.FollowVisibleGame(initial,[new(target,true)]);
            var offer=Assert.IsType<RuntimeSettings.VisibleClient>(registration.Client);
            Assert.Equal(toRetail ? "Retail" : "Forever",offer.Product);
            Assert.True(offer.Missing);
            Assert.Same(initial,runtime.Current);
            runtime.FollowVisibleGame(initial,[new(target,false),new(source,false)]);
            Assert.Throws<InvalidOperationException>(()=>registration.InstallCollector(offer));
            runtime.FollowVisibleGame(initial,[new(Game("_ptr_","wowt"),true)]);
            Assert.Null(registration.Client!.Product);
            Assert.False(BundledAssets.HasAddon(target));
            runtime.FollowVisibleGame(initial,[new(target,true)]);
            registration.InstallCollector(offer);
            Assert.True(BundledAssets.HasAddon(target));
            Assert.False(BundledAssets.HasAddon(source));
            Assert.Throws<InvalidOperationException>(()=>registration.InstallCollector(offer));
            runtime.FollowVisibleGame(initial,[new(target,true)]);
            Assert.Equal(target,runtime.Current.GameDirectory);
            Assert.Equal("",runtime.Current.SavedVariablesPath);
            Assert.Equal("original account",runtime.Current.AccountFiles[toRetail ? "Forever" : "Retail"]);
            Assert.False(registration.Client!.Missing);
        }
        finally { root.Delete(true); }
    }

    private sealed class NoRegistrationAdvice : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update,CancellationToken token)
            => throw new InvalidOperationException("Registration must not request advice.");
    }

    [Fact]
    public void MainMenusExposeOnlyTheRequestedChoicesAndKeepAdvancedToolsAvailable()
    {
        InWindow(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "simplified-menu-" + Guid.NewGuid());
            var openedUrls = new List<string>();
            try
            {
                var state = new CharacterState { CharacterId = "one" };
                using var view = new AdviceView(() => (null, "Fixture"), (_, _, _) => throw new InvalidOperationException("No AI"), states: () => [state], compact: true);
                using var form = new MapForm(() => [state], directory, state.CharacterId, companion: view,
                    saveCharacterPreferences: (_, _) => Task.CompletedTask,
                    beginRegistration: () => throw new InvalidOperationException(), saveMemoryReview: (_, _, _) => Task.CompletedTask,
                    saveObjective: (_, _, _) => Task.FromResult(state), saveStrategy: (_, _, _) => Task.FromResult(state),
                    openBrowser: openedUrls.Add);
                var menus = form.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().ToList();
                Assert.DoesNotContain(menus, item => item.Text is "Assistant" or "Settings / Sign in");
                Assert.Equal("Settings…", menus.Single(m => m.Text == "WoW").DropDownItems[0].Text);
                var character = menus.Single(item => item.Text == "Character");
                Assert.Equal(4, character.DropDownItems.Count);
                Assert.Equal(new[] { "Add new character…", "Preferences…", "Advanced settings…" }, character.DropDownItems.OfType<ToolStripMenuItem>().Select(item => item.Text));
                Assert.Contains(menus.Single(item => item.Text == "ChatGPT").DropDownItems.Cast<ToolStripItem>(), item => item.Text == "Settings / Sign in…");
                var help = menus.Single(item => item.Text == "Help").DropDownItems.OfType<ToolStripMenuItem>().ToList();
                Assert.Equal(new[] { "Feedback", "Bug report", "GitHub Sponsors", "External updates…", "About…", "Debug" }, help.Select(item => item.Text));
                Assert.Empty(openedUrls);
                help[0].PerformClick();
                help[1].PerformClick();
                help[2].PerformClick();
                using var about = new AboutForm(openedUrls.Add);
                about.Show();
                var sponsor = Descendants(about).OfType<LinkLabel>().Single(link => link.Text == "Support Zaleo80 on GitHub Sponsors");
                ((IButtonControl)sponsor).PerformClick();
                Assert.Equal(new[]
                {
                    "https://github.com/Zaleo80/AzerothAICompanion/issues/new?template=feedback.yml",
                    "https://github.com/Zaleo80/AzerothAICompanion/issues/new?template=bug.yml",
                    "https://github.com/sponsors/Zaleo80",
                    "https://github.com/sponsors/Zaleo80"
                }, openedUrls);
                Assert.DoesNotContain(form.ViewItem("POI layers").DropDownItems.Cast<ToolStripItem>(), item => item.Text == "Coordinate grid");
                using var advanced = new AdvancedCharacterSettingsDialog(["Character limits…", "Gameplay profile…", "Objectives…", "Player memory…"]);
                Assert.Contains(Descendants(advanced).OfType<Button>(), button => button.Text == "Player memory…");
                Assert.Contains(Descendants(advanced).OfType<Button>(), button => button.Text == "Objectives…");
                using var settings = new SettingsDialog(new BridgeSettings()); Assert.Empty(Descendants(settings).OfType<CheckBox>());
                Assert.True(settings.Settings.AutomaticAdvice); Assert.True(settings.Settings.EnableVisualLocationCapture); Assert.True(settings.Settings.EnableVisualContextImport);
            }
            finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        });
    }

    [Fact]
    public void LegacyPreferencesRemainUnspecifiedAndWrittenContextIsBounded()
    {
        var legacy = JsonSerializer.Deserialize<CharacterPreferences>("{\"groupRole\":\"Healer\"}", Protocol.Json)!;
        Assert.Null(legacy.Playstyle); Assert.False(legacy.NeedsOnboarding);
        var written = legacy with { Playstyle = new(Experience: "New", Goals: "My words") };
        Assert.Equal(written, JsonSerializer.Deserialize<CharacterPreferences>(JsonSerializer.Serialize(written, Protocol.Json), Protocol.Json));
        Assert.Throws<ProtocolException>(() => new CharacterPlaystyle(Goals: new string('x', 4001)).Validate());
        Assert.Throws<ProtocolException>(() => new CharacterPlaystyle(Goals: new string('x', CharacterPlaystyle.DescriptionLimit + 1)) { UnifiedDescription = true }.Validate());
        if (EngineFixture.Official)
        {
            Assert.Contains("characterPreferences.bankAlt is the player's declared storage arrangement", EngineFixture.Prompt("chat"));
        }
    }
    [Fact]
    public void FreshStartClearsPersonalAndGeneratedContextButPreservesEvidenceUncertaintyAndBudgets()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update()) with
        {
            PlayerNotes = [new("old", 500, "Old goals")], Preferences = new(GroupRole: "Tank") { Playstyle = new(Goals: "Old") },
            Conversation = [new("Old chat", "Old answer", Purpose: RequestPurpose.Chat)],
            BackgroundConversation = [new("Old work", "Old plan")], ProviderResponseId = "codex:old", RequestsSinceRefresh = 5,
            Advice = new(NextSteps: "Old route"), AssessedAt = 999, AssessedVersion = 1, LastAdviceBatchId = "old-batch",
            PendingEvents = [new("session-1", new(1, "level_changed", "level", 1000))], FirstPendingAt = 1000, LastPendingAt = 1000,
            UncertainBatchId = "pending-result", ChatUncertainBatchId = "pending-chat", RetryAfter = 1100,
            LastAutomaticAttemptAt = 900, AutomaticAttempts = [900]
        };
        var reset = CharacterGuidance.Reset(state);
        Assert.Empty(reset.PlayerNotes); Assert.Empty(reset.Conversation); Assert.Empty(reset.BackgroundConversation);
        Assert.Empty(reset.Advice.NextSteps); Assert.Null(reset.ProviderResponseId); Assert.Null(reset.Preferences.Playstyle);
        Assert.True(reset.Preferences.NeedsOnboarding); Assert.Equal("Unspecified", reset.Preferences.GroupRole);
        Assert.Equal(state.Sections, reset.Sections); Assert.Equal(state.History, reset.History);
        Assert.Equal(state.ExportedAt, reset.ExportedAt); Assert.Equal(state.ImportedAt, reset.ImportedAt);
        Assert.Equal(state.PendingEvents, reset.PendingEvents); Assert.Equal(state.UncertainBatchId, reset.UncertainBatchId);
        Assert.Equal(state.ChatUncertainBatchId, reset.ChatUncertainBatchId); Assert.Equal(state.RetryAfter, reset.RetryAfter);
        Assert.Equal(state.AutomaticAttempts, reset.AutomaticAttempts); Assert.Equal(900, reset.LastAutomaticAttemptAt);
        Assert.False(ObservationEngine.AutomaticReady(reset, 1200, resumeInterrupted: true));
        Assert.True(ObservationEngine.AutomaticReady(reset with { Preferences = new() { Playstyle = new() } }, 1200, resumeInterrupted: true));
        Assert.Single(state.PlayerNotes); Assert.Equal("Old route", state.Advice.NextSteps);
    }

}
