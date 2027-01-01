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
    internal const string BankDescription = "I use this bank alt for storage and making gold. Suggest disenchanting or other ways to use my professions when available.";
    private GoalPreferenceProfile? bankDraft;
    private GoalPreferenceProfile draft;
    private readonly GoalListEditor goalList = new();
    private readonly GameplayInterestEditor interests = new();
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
    private CharacterPreferences? analysedPreferences;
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
        interests.LoadDraft(draft);
        goalList.LoadSuggestions(initial.Select(item => item with { Scope = "character", Status = item.Status == "Rejected" ? "Rejected" : "Selected" }).ToList());
        if (original.Playstyle?.UnifiedDescription == true && draft.StructuredSelectionConfirmed
            && (draft.GoalReviewVersion == GoalSuggestions.ReviewVersion
                || draft.GoalReviewVersion == 1 && original.SoloRole != "Unspecified" && original.GroupRole != "Unspecified")
            && draft.Goals.All(goal => draft.Suggestions.Any(item => item.Id == goal.Id))
            && draft.InitialGoalsTextHash == NavigationNetworks.Fingerprint(goals.Text)) analysedDescription = goals.Text;
        balance.LoadProfile(draft);
        balance.Changed += () =>
        {
            if (isBankAlt.Checked) bankDraft = balance.Profile;
            else draft = balance.Profile;
        };

        var current = CharacterChoice.From(state);
        var currentName = current.Label;
        var others = (characters ?? []).Where(choice => choice.Id != state.CharacterId
            && GameProduct.RetailId(choice.Id) == GameProduct.Retail(state)
            && choice.Id != ObservationEngine.GeneralChat).ToList();
        bool SameRealm(CharacterChoice choice) => current.Realm is null || choice.Realm is null
            || current.Realm.Equals(choice.Realm, StringComparison.OrdinalIgnoreCase);
        var linked = currentName != "Character name unavailable"
            && others.Any(choice => SameRealm(choice) && currentName.Equals(choice.BankRecipient, StringComparison.OrdinalIgnoreCase))
            && !others.Any(choice => SameRealm(choice) && currentName.Equals(choice.Label, StringComparison.OrdinalIgnoreCase));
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
        if (!linked) bankAlt.Items.AddRange(others.Where(choice => choice.Label != "Character name unavailable")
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
        isBankAlt.Visible = !linked;
        isBankAlt.CheckedChanged += (_, _) =>
        {
            bankRow.Visible = !isBankAlt.Checked;
            example.Visible = useExample.Visible = !isBankAlt.Checked;
            goals.PlaceholderText = isBankAlt.Checked ? BankDescription : "What would make this character's journey enjoyable for you?";
            if (isBankAlt.Checked && string.IsNullOrWhiteSpace(goals.Text)) goals.Text = BankDescription;
            else if (!isBankAlt.Checked && goals.Text == BankDescription && original.Playstyle?.Describe() != BankDescription) goals.Clear();
            hasBankAlt.Enabled = !isBankAlt.Checked;
            bankAlt.Enabled = hint.Enabled = hasBankAlt.Checked && !isBankAlt.Checked;
        };
        isBankAlt.Checked = linked || original.IsBankAlt;
        AddPage(describe);
        var analysis = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new(0, 60, 0, 0) };
        analysis.Controls.Add(analysisStatus);
        analysis.Controls.Add(spinner); analysis.Controls.Add(retry); analysis.Controls.Add(manual); AddPage(analysis);
        var goalsPage = new Panel();
        goalList.Dock = DockStyle.Fill;
        goalsPage.Controls.Add(goalList);
        goalsPage.Controls.Add(interests);
        AddPage(goalsPage); AddPage(balance);
        var behaviour = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        var bankHelp = new Label { Text = "Bank alts only receive advice and navigation when you ask. Use Update advice to review stock or type /nav followed by a destination in Chat.", AutoSize = true, MaximumSize = new(680, 0) };
        behaviour.Controls.Add(bankHelp);
        Label Explain(string text)
        {
            var label = new Label { Text = text, AutoSize = true, MaximumSize = new(680, 0), Margin = new(0, 8, 0, 22) };
            behaviour.Controls.Add(label);
            return label;
        }
        var companionTitle = Explain("Companion behaviour"); behaviour.Controls.Add(companion);
        var companionHelp = Explain("Proactive offers timely opportunities. Choose On demand for help only when you ask, or a quieter or more detailed style.");
        Explain("Adaptive intelligence"); behaviour.Controls.Add(adaptation);
        Explain("Automatic gradually adjusts unlocked goal weights from sustained evidence. Suggest lets you approve changes; Manual keeps weights as you set them. Locks and firm limits stay in place. Progression alone does not mean your preferences changed.");
        AddPage(behaviour); AddPage(review);
        void ShowBehaviour()
        {
            bankHelp.Visible = isBankAlt.Checked;
            companionTitle.Visible = companion.Visible = companionHelp.Visible = !isBankAlt.Checked;
        }
        ShowBehaviour();
        isBankAlt.CheckedChanged += (_, _) => { ShowBehaviour(); ShowPage(0); };
        back.Click += (_, _) => { notice.Text = ""; ShowPage(page == 2 || page == 3 && isBankAlt.Checked ? 0 : page - 1); };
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
        SoloRole = CurrentRoles.SoloRole,
        GroupRole = CurrentRoles.GroupRole,
        NeedsOnboarding = false,
        IsBankAlt = isBankAlt.Checked,
        BankAlt = new(!isBankAlt.Checked && hasBankAlt.Checked, !isBankAlt.Checked && hasBankAlt.Checked ? bankAlt.Text.Trim() : ""),
        GoalPreferences = (isBankAlt.Checked ? bankDraft ?? original.GoalPreferences : draft with { Suggestions = goalList.Read(), Interests = interests.Read() }) with { Scope = "character",
            Companion = isBankAlt.Checked ? original.GoalPreferences.Companion : (CompanionMode)companion.SelectedItem!,
            CompanionOverride = !isBankAlt.Checked || original.GoalPreferences.CompanionOverride,
            Adaptation = (PreferenceAdaptation)adaptation.SelectedItem!, AdaptationOverride = true },
        Playstyle = new(Goals: goals.Text) { UnifiedDescription = true, SavedAt = original.Playstyle?.SavedAt ?? 0 }
    };

    private CharacterPreferences CurrentRoles => !isBankAlt.Checked && goals.Text == analysedDescription
        ? analysedPreferences ?? original : original;

    private async Task AnalyseAsync()
    {
        if (analysing || IsDisposed) return;
        ShowPage(1); analysing = true; next.Enabled = back.Enabled = false;
        analysisStatus.Text = "Analysing your goals, interests and activities you prefer to avoid…";
        retry.Visible = manual.Visible = false; spinner.Visible = true;
        try
        {
            var value = ReadValue(); value.Validate();
            if (string.IsNullOrWhiteSpace(goals.Text) || discuss is null || !original.LlmRequestsEnabled)
            {
                analysedPreferences = null;
                analysedDescription = goals.Text;
                notice.Text = !original.LlmRequestsEnabled ? "AI requests are disabled for this character. Add or edit goals below." : "Add or edit your goals below.";
            }
            else if (analysedDescription != goals.Text)
            {
                var result = await discuss("Reconcile my goals by intended outcome using equivalentIds. Extract interests and activities I prefer to avoid separately from my own description. Use strategy_propose_goals and keep my description unchanged.",
                    new(value));
                if (IsDisposed || Disposing || DialogResult == DialogResult.Cancel) return;
                if (goals.Text != value.Playstyle?.Goals)
                    throw new ProtocolException("Your description changed. Review it before analysing again.");
                var suggestions = result.SetupDraft?.GoalPreferences.Suggestions
                    ?? throw new ProtocolException("Your goals could not be analysed. Try again or continue and add goals yourself.");
                GoalSuggestions.Validate(suggestions);
                var reconciled = result.SetupDraft!.GoalPreferences;
                if (suggestions.Count == 0 && reconciled.Interests.Count == 0)
                    throw new ProtocolException("No goals or interests were returned. Try again or continue and add goals yourself.");
                if (reconciled.GoalReviewVersion != GoalSuggestions.ReviewVersion)
                    throw new ProtocolException("Your goals were not reconciled. Try again or keep editing manually.");
                GoalPreferences.Validate(reconciled);
                analysedPreferences = result.SetupDraft;
                interests.LoadDraft(reconciled);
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
                if (isBankAlt.Checked)
                {
                    bankDraft ??= original.GoalPreferences;
                    if (!GoalPreferences.HasOwnBalance(bankDraft) && bankDraft.Suggestions.Count == 0)
                    {
                        GoalSuggestion BankGoal(string id, string title) =>
                            new(id, title, title, "Goal", "character", "Suggested", "", "", false, "Selected");
                        bankDraft = GoalSuggestions.Select(bankDraft,
                            [BankGoal("bank-storage", "Organize storage"), BankGoal("bank-gold", "Make gold")], goals.Text);
                    }
                    balance.LoadProfile(bankDraft);
                    ShowPage(3);
                    return;
                }
                await AnalyseAsync();
                return;
            }
            if (page == 2)
            {
                draft = GoalSuggestions.Select(draft with { Interests = interests.Read() }, goalList.Read(), goals.Text);
                balance.LoadProfile(draft);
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
        string[] descriptions = ["Tell us what you enjoy, what you prefer to avoid and what you hope to achieve with this character.",
            "Review your goals and interests together before saving.",
            "Achievement · reach a measurable result once. Habit · repeat an activity. Aspiration · keep working toward an ideal. You can also describe what you prefer to avoid.",
            "Adjust relative focus. The strongest goal can be at most twice as important as the weakest.",
            "Choose how actively your companion helps and learns.",
            "Check your goals and limits. Done saves these preferences for this character."];
        var step = isBankAlt.Checked && page >= 3 ? page - 1 : page + 1;
        heading.Text = $"{step:00}  {Stages[page]}";
        description.Text = isBankAlt.Checked && page == 0 ? "What should this bank alt store or do to make gold?" : descriptions[page];
        description.Visible = page != 3;
        foreach (var control in pages) control.Visible = false;
        if (page == 5) review.Text = ReviewText();
        pages[page].Visible = true; pages[page].BringToFront();
        progress.Text = $"Step {step} of {(isBankAlt.Checked ? 4 : Stages.Length)}";
        back.Enabled = page > 0; next.Enabled = page != 1; next.Text = page == 5 ? "Done" : "Next";
    }

    private string ReviewText()
    {
        var value = ReadValue(); var text = new StringBuilder();
        text.AppendLine(FirstCharacterTips.CharacterChecklist).AppendLine();
        text.AppendLine("Your description").AppendLine(goals.Text.Length == 0 ? "Not specified" : goals.Text).AppendLine();
        text.Append("Bank alt: ").AppendLine(value.IsBankAlt ? "This character (money and inventory only)" : value.BankAlt is { HasBankAlt: true } alt ? alt.Name : "None").AppendLine();
        if (value.IsBankAlt)
            text.AppendLine("Advice and navigation are available on request.").AppendLine();
        else text.AppendLine("Preferred solo role: " + value.SoloRole)
            .AppendLine("Preferred group role: " + value.GroupRole).AppendLine();
        text.AppendLine("Your goals");
        foreach (var goal in value.GoalPreferences.Goals.Where(goal => !goal.Rejected).OrderByDescending(goal => goal.Weight))
            text.AppendLine((goal.GoalType == null ? "" : goal.GoalType + " · ") + goal.Title + (goal.Timing switch
            {
                "Levelling" => " — while levelling", "EndGame" => " — at maximum level",
                "ReachCap" => " — finish at maximum level", _ => ""
            }) + (goal.Locked ? " (locked)" : ""));
        if (GoalSuggestions.Avoided(value.GoalPreferences) is { Length: > 0 } avoided)
            text.AppendLine().AppendLine("Prefer to avoid (optional tips only)").AppendLine(string.Join(", ", avoided));
        if (!value.IsBankAlt && value.GoalPreferences.Interests.Any(i => !i.Removed))
        {
            text.AppendLine().AppendLine("Interests and activities to avoid");
            foreach (var item in value.GoalPreferences.Interests.Where(i => !i.Removed))
                text.AppendLine(GameplayInterests.Summary(item));
        }
        if (value.GoalPreferences.HardConstraints.Count > 0)
            text.AppendLine().AppendLine("Your limits").AppendLine(string.Join("\r\n", value.GoalPreferences.HardConstraints));
        if (!value.IsBankAlt) text.AppendLine().AppendLine("Companion behaviour: " + companion.GetItemText(companion.SelectedItem));
        text.AppendLine("Adaptive intelligence: " + adaptation.GetItemText(adaptation.SelectedItem));
        return text.ToString();
    }
}
