using System.Text;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class CharacterOnboardingWizard : Form
{
    internal static readonly string[] Stages = ["Describe", "Analyse", "Your goals", "Balance", "Your companion", "Done"];
    internal const string DescriptionExample = "I want to enjoy levelling, experience the class storyline in detail and eventually become a Holy raid healer. "
        + "I want to level my professions alongside my character progression, experience all dungeons with other players and avoid rushing through content. "
        + "I don't enjoy PvP or unnecessary travelling. Just make sure I have enough gold to learn my class spells when I level and get a mount as soon as I am eligible.";
    private readonly CharacterPreferences original;
    private GoalPreferenceProfile draft;
    private readonly GoalListEditor goalList = new();
    private readonly GoalBalanceEditor balance = new(false);
    private readonly CheckBox isBankAlt = new() { Name = "IsBankAlt", AutoSize = true,
        Text = "This character is a bank alt (money and inventory advice only)" };
    private readonly CheckBox hasBankAlt = new() { Name = "HasBankAlt", AutoSize = true, Text = "I use a bank alt", Anchor = AnchorStyles.Left };
    private readonly ComboBox bankAlt = new() { Name = "BankAltName", AccessibleName = "Bank alt name",
        DropDownStyle = ComboBoxStyle.DropDown, Width = 260, MaxLength = BankAltPreference.NameLimit };
    private readonly TextBox goals = new() { Name = "Goals", Multiline = true, AcceptsReturn = true, Dock = DockStyle.Fill,
        ScrollBars = ScrollBars.Vertical, MaxLength = CharacterPlaystyle.DescriptionLimit, PlaceholderText = "What would make this character's journey enjoyable for you?" };
    private readonly ComboBox companion = new() { Name = "CompanionMode", DropDownStyle = ComboBoxStyle.DropDownList, Width = 340 };
    private readonly ComboBox adaptation = new() { Name = "AdaptationMode", DropDownStyle = ComboBoxStyle.DropDownList, Width = 340 };
    private readonly Label heading = new() { Name = "OnboardingHeading", UseMnemonic = false, AutoSize = true, Font = new("Georgia", 17, FontStyle.Bold) };
    private readonly Label description = new() { AutoSize = true, Dock = DockStyle.Fill, Margin = new(0, 8, 0, 16) };
    private readonly Label notice = new() { Name = "OnboardingNotice", AutoSize = true, Dock = DockStyle.Fill, MaximumSize = new(800, 0) };
    private readonly Label progress = new() { Name = "OnboardingProgress", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly QuestSetupButton back = new() { Name = "OnboardingBack", Text = "Back", AutoSize = true };
    private readonly QuestSetupButton next = new() { Name = "OnboardingNext", Text = "Next", AutoSize = true };
    private readonly QuestSetupButton cancel = new() { Name = "OnboardingLater", Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
    private readonly ChatProcessingSpinner spinner = new() { Name = "GoalAnalysisSpinner", AccessibleName = "Analysing goals", Size = new(48, 48) };
    private readonly Label analysisStatus = new() { AutoSize = true, Margin = new(0, 0, 0, 24) };
    private readonly QuestSetupButton retry = new() { Name = "RetryGoalAnalysis", Text = "Try again", AutoSize = true, Visible = false };
    private readonly QuestSetupButton manual = new() { Name = "ContinueGoalsManually", Text = "Continue with goals", AutoSize = true, Visible = false };
    private readonly TextBox review = new() { Name = "OnboardingReview", ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    private readonly Panel content = new() { Dock = DockStyle.Fill };
    private readonly List<Control> pages = [];
    private readonly Func<string, CharacterSetupContext, Task<Receipt>>? discuss;
    private readonly Func<CharacterPreferences, Task>? save;
    private string? analysedDescription;
    private int page;
    private bool analysing, saving;
    internal CharacterPreferences Value { get; private set; }

    internal CharacterOnboardingWizard(CharacterState state, Func<CharacterPreferences, Task>? save = null,
        Func<string, CharacterSetupContext, Task<Receipt>>? discuss = null, IEnumerable<CharacterChoice>? characters = null, string? gameDirectory = null)
    {
        original = PlayerMemory.Project(state, DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Preferences;
        Value = original; this.save = save; this.discuss = discuss;
        draft = GoalPreferences.Effective(state) with { Scope = "character", Version = original.GoalPreferences.Version };
        goals.Text = original.Playstyle?.Describe() ?? "";
        companion.Items.AddRange(Enum.GetValues<CompanionMode>().Cast<object>().ToArray());
        adaptation.Items.AddRange(Enum.GetValues<PreferenceAdaptation>().Cast<object>().ToArray());
        companion.SelectedItem = draft.CompanionOverride ? draft.Companion : CompanionMode.Proactive;
        adaptation.SelectedItem = draft.AdaptationOverride ? draft.Adaptation : PreferenceAdaptation.AutomaticUnlocked;
        PreferenceModeLabels.Apply(companion); PreferenceModeLabels.Apply(adaptation);
        adaptation.Format += (_, e) => { if (e.ListItem is PreferenceAdaptation.AutomaticUnlocked) e.Value = "Automatic"; };
        var initial = GoalSuggestions.Current(draft);
        goalList.LoadSuggestions(initial.Select(item => item with { Scope = "character", Status = item.Status == "Rejected" ? "Rejected" : "Selected" }).ToList());
        if (original.Playstyle?.UnifiedDescription == true && draft.StructuredSelectionConfirmed
            && draft.GoalReviewVersion == GoalSuggestions.ReviewVersion && draft.Goals.All(goal => draft.Suggestions.Any(item => item.Id == goal.Id))
            && draft.InitialGoalsTextHash == NavigationNetworks.Fingerprint(goals.Text)) analysedDescription = goals.Text;
        balance.LoadProfile(draft); balance.Changed += () => draft = balance.Profile;

        var currentName = CharacterChoice.From(state).Label;
        Text = "Preferences — " + currentName;
        Name = "CharacterOnboarding"; StartPosition = FormStartPosition.CenterParent;
        Size = new(900, 720); MinimumSize = new(760, 600); Font = new("Segoe UI", 10);
        MaximizeBox = false; MinimizeBox = false; AutoScaleMode = AutoScaleMode.Font;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new(24) };
        root.ColumnStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.AutoSize)); root.RowStyles.Add(new(SizeType.AutoSize));
        root.RowStyles.Add(new(SizeType.Percent, 100)); root.RowStyles.Add(new(SizeType.AutoSize)); root.RowStyles.Add(new(SizeType.AutoSize));
        root.Controls.Add(heading, 0, 0); root.Controls.Add(description, 0, 1); root.Controls.Add(content, 0, 2); root.Controls.Add(notice, 0, 3);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, Padding = new(0, 16, 0, 0) };
        footer.ColumnStyles.Add(new(SizeType.Percent, 100));
        for (var i = 0; i < 3; i++) footer.ColumnStyles.Add(new(SizeType.AutoSize));
        footer.Controls.Add(progress, 0, 0); footer.Controls.Add(back, 1, 0); footer.Controls.Add(next, 2, 0); footer.Controls.Add(cancel, 3, 0);
        root.Controls.Add(footer, 0, 4); Controls.Add(root);
        void AddPage(Control control) { control.Dock = DockStyle.Fill; pages.Add(control); content.Controls.Add(control); }
        var describe = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        describe.ColumnStyles.Add(new(SizeType.Percent, 100)); describe.RowStyles.Add(new(SizeType.Percent, 100));
        describe.RowStyles.Add(new(SizeType.AutoSize)); describe.RowStyles.Add(new(SizeType.AutoSize)); describe.Controls.Add(goals, 0, 0);
        var example = new Label { Name = "GoalsExample", Text = "Example: “" + DescriptionExample + "”", AutoSize = true, Dock = DockStyle.Fill, Margin = new(0, 12, 0, 8) };
        describe.SizeChanged += (_, _) => example.MaximumSize = new(Math.Max(300, describe.ClientSize.Width - 8), 0);
        describe.Controls.Add(example, 0, 1);
        var useExample = new Button { Name = "UseDescriptionExample", Text = "Use and edit example", AutoSize = true };
        useExample.Click += (_, _) => { goals.Text = DescriptionExample; goals.Focus(); goals.SelectAll(); };
        describe.Controls.Add(useExample, 0, 2);
        var bankRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new(0, 12, 0, 0) };
        var hint = new Label { Text = "Select or type a character name", AutoSize = true, Anchor = AnchorStyles.Left };
        bankAlt.Items.AddRange((characters ?? []).Where(choice => choice.Id != state.CharacterId
                && GameProduct.RetailId(choice.Id) == GameProduct.Retail(state)
                && choice.Id != ObservationEngine.GeneralChat && choice.Label != "Character name unavailable")
            .Select(choice => choice.Label)
            .Concat(gameDirectory is null ? [] : CharacterChoice.LocalNames(gameDirectory))
            .Where(name => name.Length <= BankAltPreference.NameLimit
                && !name.Equals(currentName, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray());
        bankAlt.Text = original.BankAlt?.Name ?? "";
        hasBankAlt.Checked = original.BankAlt?.HasBankAlt == true;
        bankAlt.Enabled = hint.Enabled = hasBankAlt.Checked;
        hasBankAlt.CheckedChanged += (_, _) =>
        {
            notice.Text = "";
            bankAlt.Enabled = hint.Enabled = hasBankAlt.Checked;
            if (hasBankAlt.Checked) bankAlt.Focus();
        };
        bankAlt.TextChanged += (_, _) => notice.Text = "";
        bankRow.Controls.AddRange([hasBankAlt, bankAlt, hint]);
        describe.RowStyles.Add(new(SizeType.AutoSize));
        describe.Controls.Add(bankRow, 0, 3);
        describe.RowStyles.Add(new(SizeType.AutoSize));
        describe.Controls.Add(isBankAlt, 0, 4);
        isBankAlt.CheckedChanged += (_, _) =>
        {
            hasBankAlt.Enabled = !isBankAlt.Checked;
            bankAlt.Enabled = hint.Enabled = hasBankAlt.Checked && !isBankAlt.Checked;
        };
        isBankAlt.Checked = original.IsBankAlt;
        AddPage(describe);
        var analysis = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new(0, 60, 0, 0) };
        analysis.Controls.Add(analysisStatus);
        analysis.Controls.Add(spinner); analysis.Controls.Add(retry); analysis.Controls.Add(manual); AddPage(analysis);
        AddPage(goalList); AddPage(balance);
        var behaviour = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        void Explain(string text) => behaviour.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new(680, 0), Margin = new(0, 8, 0, 22) });
        Explain("Companion behaviour"); behaviour.Controls.Add(companion);
        Explain("Proactive offers timely opportunities. Choose On demand for help only when you ask, or a quieter or more detailed style.");
        Explain("Adaptive intelligence"); behaviour.Controls.Add(adaptation);
        Explain("Automatic gradually adjusts unlocked goal weights from sustained evidence. Suggest lets you approve changes; Manual keeps weights as you set them. Locks and firm limits stay in place. Progression alone does not mean your preferences changed.");
        AddPage(behaviour); AddPage(review);
        back.Click += (_, _) => { notice.Text = ""; ShowPage(page == 2 || page == 4 && isBankAlt.Checked ? 0 : page - 1); };
        retry.Click += async (_, _) => await AnalyseAsync();
        manual.Click += (_, _) => { notice.Text = "You can add or remove goals here."; ShowPage(2); };
        next.Click += async (_, _) => await NextAsync(); CancelButton = cancel;
        cancel.Click += (_, _) => Close();
        FormClosing += (_, e) => { if (saving && DialogResult != DialogResult.OK) e.Cancel = true; };
        WowTheme.Apply(this);
        next.BackColor = retry.BackColor = WowTheme.Gold;
        heading.Font = QuestTypography.Heading(17);
        heading.UseCompatibleTextRendering = true;
        heading.ForeColor = WowTheme.Gold;
        ShowPage(0);
    }

    private CharacterPreferences ReadValue() => original with
    {
        NeedsOnboarding = false,
        IsBankAlt = isBankAlt.Checked,
        BankAlt = new(!isBankAlt.Checked && hasBankAlt.Checked, !isBankAlt.Checked && hasBankAlt.Checked ? bankAlt.Text.Trim() : ""),
        GoalPreferences = draft with { Scope = "character", Suggestions = goalList.Read(),
            Companion = (CompanionMode)companion.SelectedItem!, CompanionOverride = true,
            Adaptation = (PreferenceAdaptation)adaptation.SelectedItem!, AdaptationOverride = true },
        Playstyle = new(Goals: goals.Text) { UnifiedDescription = true, SavedAt = original.Playstyle?.SavedAt ?? 0 }
    };

    private async Task AnalyseAsync()
    {
        if (analysing || IsDisposed) return;
        ShowPage(1); analysing = true; next.Enabled = back.Enabled = false;
        analysisStatus.Text = "Analysing your goals and finding complementary ideas…";
        retry.Visible = manual.Visible = false; spinner.Visible = true;
        try
        {
            var value = ReadValue(); value.Validate();
            if (string.IsNullOrWhiteSpace(goals.Text) || discuss is null || !original.LlmRequestsEnabled)
            {
                analysedDescription = goals.Text;
                notice.Text = !original.LlmRequestsEnabled ? "AI requests are disabled for this character. Add or edit goals below." : "Add or edit your goals below.";
            }
            else if (analysedDescription != goals.Text)
            {
                var result = await discuss("Reconcile my description and current goals into one list of distinct intentions. Combine equivalent meanings using equivalentIds, preserve distinct ambitions, and add only genuinely complementary outcomes. Use strategy_propose_goals; keep my description unchanged.",
                    new(value));
                if (IsDisposed || Disposing || DialogResult == DialogResult.Cancel) return;
                var suggestions = result.SetupDraft?.GoalPreferences.Suggestions
                    ?? throw new ProtocolException("Your goals could not be analysed. Try again or continue and add goals yourself.");
                GoalSuggestions.Validate(suggestions);
                if (suggestions.Count == 0) throw new ProtocolException("No goals were returned. Try again or continue and add goals yourself.");
                var reconciled = result.SetupDraft!.GoalPreferences;
                if (reconciled.GoalReviewVersion != GoalSuggestions.ReviewVersion)
                    throw new ProtocolException("Your goals were not reconciled. Try again or keep editing manually.");
                GoalPreferences.Validate(reconciled);
                draft = reconciled; goalList.LoadSuggestions(reconciled.Suggestions); analysedDescription = goals.Text;
            }
            ShowPage(2);
        }
        catch (Exception error)
        {
            if (!IsDisposed && !Disposing && DialogResult != DialogResult.Cancel)
            { analysisStatus.Text = "We couldn't analyse your goals."; notice.Text = error.Message; retry.Visible = manual.Visible = true; spinner.Visible = false; }
        }
        finally
        {
            analysing = false;
            if (!IsDisposed && !Disposing) { back.Enabled = page > 0; next.Enabled = page != 1; }
        }
    }

    private async Task NextAsync()
    {
        if (saving || analysing) return;
        try
        {
            notice.Text = "";
            if (page == 0)
            {
                ReadValue().BankAlt!.Validate();
                if (isBankAlt.Checked) { ShowPage(4); return; }
                await AnalyseAsync();
                return;
            }
            if (page == 2)
            {
                draft = GoalSuggestions.Select(draft, goalList.Read(), goals.Text); balance.LoadProfile(draft);
            }
            Value = ReadValue(); Value.Validate();
            if (page == 3 && !balance.Profile.RelativeBalance)
                throw new ProtocolException("Unlock the conflicting goal weights before continuing.");
            if (page < pages.Count - 1) { ShowPage(page + 1); return; }
            saving = true; back.Enabled = next.Enabled = cancel.Enabled = false;
            if (save is not null) await save(Value);
            DialogResult = DialogResult.OK; Close();
        }
        catch (Exception error) { if (!IsDisposed) notice.Text = error.Message; }
        finally
        {
            saving = false;
            if (!IsDisposed) { back.Enabled = page > 0; next.Enabled = page != 1; cancel.Enabled = true; }
        }
    }

    private void ShowPage(int index)
    {
        page = index;
        string[] descriptions = ["What do you enjoy doing on this character? What would you like to achieve eventually?",
            "Your description becomes an editable set of goals for this character.",
            "Keep what fits. Remove anything you don't want, or add your own goals.",
            "Adjust relative focus. The strongest goal can be at most twice as important as the weakest.",
            "Choose how actively your companion helps and learns.",
            "Check your goals and limits. Done saves these preferences for this character."];
        heading.Text = $"{page + 1:00}  {Stages[page]}"; description.Text = descriptions[page];
        description.Visible = page != 3;
        foreach (var control in pages) control.Visible = false;
        if (page == 5) review.Text = ReviewText();
        pages[page].Visible = true; pages[page].BringToFront();
        progress.Text = $"Step {page + 1} of {Stages.Length}";
        back.Enabled = page > 0; next.Enabled = page != 1; next.Text = page == 5 ? "Done" : "Next";
    }

    private string ReviewText()
    {
        var value = ReadValue(); var text = new StringBuilder();
        text.AppendLine(FirstCharacterTips.CharacterChecklist).AppendLine();
        text.AppendLine("Your description").AppendLine(goals.Text.Length == 0 ? "Not specified" : goals.Text).AppendLine();
        text.Append("Bank alt: ").AppendLine(value.IsBankAlt ? "This character (money and inventory only)" : value.BankAlt is { HasBankAlt: true } alt ? alt.Name : "None").AppendLine();
        if (value.IsBankAlt)
            return text.AppendLine("Review stock on login when automatic advice is enabled. Compare auction, vendor and scrap values, and disenchant only when eligible.")
                .AppendLine("Companion behaviour: " + companion.GetItemText(companion.SelectedItem)).ToString();
        text.AppendLine("Your goals");
        foreach (var goal in value.GoalPreferences.Goals.Where(goal => !goal.Rejected).OrderByDescending(goal => goal.Weight))
            text.AppendLine(goal.Title + (goal.Timing switch
            {
                "Levelling" => " — while levelling", "EndGame" => " — at maximum level",
                "ReachCap" => " — finish at maximum level", _ => ""
            }) + (goal.Locked ? " (locked)" : ""));
        if (value.GoalPreferences.HardConstraints.Count > 0)
            text.AppendLine().AppendLine("Your limits").AppendLine(string.Join("\r\n", value.GoalPreferences.HardConstraints));
        text.AppendLine().AppendLine("Companion behaviour: " + companion.GetItemText(companion.SelectedItem))
            .AppendLine("Adaptive intelligence: " + adaptation.GetItemText(adaptation.SelectedItem));
        return text.ToString();
    }
}
