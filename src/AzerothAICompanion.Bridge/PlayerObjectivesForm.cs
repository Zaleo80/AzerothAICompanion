using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class PlayerObjectivesForm : Form
{
    private CharacterState state;
    private string expected;
    private readonly Func<string, string, ObjectiveCommand, Task<CharacterState>> save;
    private readonly ListBox objectives = new() { Name = "ObjectiveList", Dock = DockStyle.Fill, DisplayMember = "Label" };
    private readonly TextBox title = new() { Name = "ObjectiveTitle", Dock = DockStyle.Fill, MaxLength = 200 };
    private readonly TextBox description = new() { Name = "ObjectiveDescription", Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 4000 };
    private readonly TextBox constraints = new() { Name = "ObjectiveConstraints", Dock = DockStyle.Fill, Multiline = true, ScrollBars = ScrollBars.Vertical, MaxLength = 16000 };
    private readonly NumericUpDown priority = new() { Name = "ObjectivePriority", Minimum = 0, Maximum = 100, Width = 90 };
    private readonly TextBox category = new() { Name = "ObjectiveCategory", Dock = DockStyle.Fill, MaxLength = 100 };
    private readonly ComboBox journey = new() { Name = "ObjectiveJourney", DropDownStyle = ComboBoxStyle.DropDownList,
        DataSource = ProgressionOverview.Journeys.ToArray(), Dock = DockStyle.Top };
    private ActivityPlan? activity;
    private readonly Button editActivity = new() { Name = "ObjectiveActivity", AutoSize = true, Text = "Activity and readiness…" };
    private readonly CheckBox partial = new() { Name = "ObjectivePartialCatalogue", Text = "Partial catalogue", AutoSize = true };
    private readonly NumericUpDown cost = new() { Name = "ObjectiveCost", Width = 140, Maximum = 1_000_000_000_000 };
    private readonly NumericUpDown interval = new() { Name = "ObjectiveCostDays", Width = 70, Maximum = 3650 };
    private readonly TextBox role = new() { Name = "ObjectiveRole", PlaceholderText = "Optional role or build", MaxLength = 100, Width = 190 };
    private readonly ComboBox investment = new() { Name = "ObjectiveInvestment", DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, DataSource = DevelopmentReview.Investments.ToArray() };
    private readonly ComboBox timing = new() { Name = "ObjectiveTiming", DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, DataSource = GameplayProgression.Timings.Take(3).ToArray() };
    private readonly CheckBox maintain = new() { Name = "ObjectiveMaintain", Text = "Maintain", AutoSize = true };
    private readonly NumericUpDown repeat = new() { Name = "ObjectiveRepeatHours", Maximum = 8760, Width = 75 };
    private readonly ComboBox scope = new() { Name = "ObjectiveScope", DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    private readonly ComboBox parent = new() { Name = "ObjectiveParent", DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, DisplayMember = "Label" };
    private readonly CheckedListBox dependencies = new() { Name = "ObjectiveDependencies", Dock = DockStyle.Fill, CheckOnClick = true, DisplayMember = "Label" };
    private readonly DataGridView criteria = new() { Name = "ObjectiveCriteria", Dock = DockStyle.Fill, AutoGenerateColumns = false,
        AllowUserToAddRows = true, AllowUserToDeleteRows = true, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
    private readonly TextBox details = new() { Name = "ObjectiveDetails", Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    private readonly TextBox reason = new() { Name = "ObjectiveReason", Dock = DockStyle.Fill, MaxLength = 2000, PlaceholderText = "Optional reason for this change; required when blocking" };
    private readonly Label status = new() { Name = "ObjectivesStatus", AutoSize = true, Dock = DockStyle.Fill,
        Text = "Changes stay local and apply to the next requested assessment. Your current journey remains available as previous guidance." };
    private readonly List<Button> buttons = [];
    private string selectedId = "";
    private bool loading;
    private sealed record Choice(string Id, string Label);

    internal PlayerObjectivesForm(CharacterState initial, Func<string, string, ObjectiveCommand, Task<CharacterState>> save)
    {
        state = PlayerObjectives.Reconcile(initial, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        expected = PlayerObjectives.EditToken(initial); this.save = save;
        Name = "PlayerObjectives"; Text = "Objectives — " + CharacterChoice.From(initial).Label;
        Size = new(1150, 850); MinimumSize = new(900, 680); StartPosition = FormStartPosition.CenterParent;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Padding = new(14) };
        root.ColumnStyles.Add(new(SizeType.Percent, 30)); root.ColumnStyles.Add(new(SizeType.Percent, 70));
        root.RowStyles.Add(new(SizeType.Percent, 100)); root.RowStyles.Add(new(SizeType.AutoSize)); root.RowStyles.Add(new(SizeType.AutoSize));
        var list = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 6, ColumnCount = 1 };
        list.RowStyles.Add(new(SizeType.Percent, 100)); list.RowStyles.Add(new(SizeType.AutoSize));
        list.Controls.Add(objectives, 0, 0);
        var add = new Button { Name = "NewObjective", Text = "New objective", AutoSize = true };
        add.Click += (_, _) => New(); list.Controls.Add(add, 0, 1); buttons.Add(add);
        var flights = new Button { Name = "NewNetwork", Text = "Track eligible flight points", AutoSize = true };
        flights.Click += (_, _) =>
        {
            New();
            ShowDefinition(new("Learn all eligible flight points", Criteria: [new("network", "Learn every eligible point in the public catalogue", "FlightNetwork")]));
        };
        list.RowStyles.Add(new(SizeType.AutoSize));
        list.Controls.Add(flights, 0, 2);
        buttons.Add(flights);
        list.RowStyles.Add(new(SizeType.AutoSize));
        list.Controls.Add(editActivity, 0, 3);
        list.RowStyles.Add(new(SizeType.AutoSize));
        list.RowStyles.Add(new(SizeType.AutoSize));
        list.Controls.Add(new Label { Text = "Journey for this objective", AutoSize = true }, 0, 4);
        list.Controls.Add(journey, 0, 5);
        editActivity.Click += async (_, _) =>
        {
            using var dialog = new ActivityPlanForm(activity);
            if (await dialog.ShowInsideAsync(this) != DialogResult.OK) return;
            activity = dialog.Result;
            editActivity.Text = activity is null ? "Activity and readiness…" : "Activity · " + activity.Kind + "…";
        };
        root.Controls.Add(list, 0, 0);
        var editor = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 12, Padding = new(12, 0, 0, 0) };
        editor.ColumnStyles.Add(new(SizeType.Absolute, 125)); editor.ColumnStyles.Add(new(SizeType.Percent, 100));
        foreach (var height in new[] { 32, 55, 34, 32, 34, 50, 60, 34, 34 }) editor.RowStyles.Add(new(SizeType.Absolute, height));
        editor.RowStyles.Add(new(SizeType.Percent, 50)); editor.RowStyles.Add(new(SizeType.Percent, 50)); editor.RowStyles.Add(new(SizeType.Absolute, 34));
        void Row(int index, string label, Control control) { editor.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new(0, 4, 0, 0) }, 0, index); editor.Controls.Add(control, 1, index); }
        Row(0, "Objective", title); Row(1, "What it means", description);
        scope.Items.AddRange(["character", "session"]); scope.SelectedIndex = 0;
        var preferences = new FlowLayoutPanel { Dock = DockStyle.Fill };
        preferences.Controls.Add(scope); preferences.Controls.Add(new Label { Text = "Priority", AutoSize = true, Padding = new(5) }); preferences.Controls.Add(priority);
        preferences.Controls.Add(timing);
        var cycle = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1 };
        cycle.ColumnStyles.Add(new(SizeType.Percent, 100));
        cycle.Controls.Add(category); cycle.Controls.Add(maintain);
        cycle.Controls.Add(new Label { Text = "Repeat every (hours, 0 off)", AutoSize = true, Padding = new(0, 4, 0, 0) });
        cycle.Controls.Add(repeat);
        Row(2, "Scope / priority", preferences); Row(3, "Category", cycle); Row(4, "Parent objective", parent); Row(5, "Prerequisites", dependencies);
        Row(6, "Your constraints\n(one per line)", constraints);
        var goals = new FlowLayoutPanel { Dock = DockStyle.Fill };
        goals.Controls.AddRange([role, investment, partial]);
        Row(7, "Role / standard", goals);
        var expense = new FlowLayoutPanel { Dock = DockStyle.Fill };
        expense.Controls.AddRange([cost, new Label { Text = "Every (days, 0 once)", AutoSize = true, Padding = new(0,4,0,0) }, interval]);
        Row(8, "Cost (copper)", expense);
        criteria.Columns.Add(new DataGridViewTextBoxColumn { Name = "description", HeaderText = "Completion criterion", FillWeight = 55 });
        criteria.Columns.Add(new DataGridViewComboBoxColumn { Name = "confirmation", HeaderText = "Confirmation", FillWeight = 30,
            DataSource = new[] { "Manual", "Quest pickup", "Quest objectives", "Quest turn-in" }.Concat(ProgressionEvidence.Kinds).ToArray() });
        criteria.Columns.Add(new DataGridViewTextBoxColumn { Name = "questId", HeaderText = "Target ID", FillWeight = 18, ToolTipText = "Encounter uses bossEncounterID:difficultyID. DungeonReward uses instanceID:difficultyID. Leave blank for Honor, HonorLevel and PvPMatch. SlotItem and SlotEnchant use slot:ID. SlotLevel uses the slot number. VisitSubzone uses mapID:Exact name. For collections, separate up to 16 entry IDs with commas. CraftStock uses output item ID. ProfessionMastery uses skill ID and your verified final rank. Leave blank for Durability (%), FlightNetwork, level, maximum level, free slots and gold. Other targets use their ID." });
        criteria.Columns.Add(new DataGridViewTextBoxColumn { Name = "minimum", HeaderText = "Minimum", FillWeight = 18, ToolTipText = "Amount, rank, level or standing. Enter gold in copper. Blank means 1." });
        criteria.DefaultValuesNeeded += (_, e) => { e.Row.Cells["confirmation"].Value = "Manual"; };
        Row(9, "Success criteria", criteria); Row(10, "Progress / source", details); Row(11, "Change reason", reason);
        root.Controls.Add(editor, 1, 0);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new(0, 8, 0, 0) };
        foreach (var (action, label) in new[] { ("Save", "Save objective"), ("Accept", "Accept"), ("Pause", "Pause"),
            ("Resume", "Resume"), ("Block", "Mark blocked"), ("Complete", "Mark completed"), ("Reopen", "Reopen"), ("Abandon", "Abandon") })
        {
            var button = new Button { Name = "Objective" + action, Text = label, AutoSize = true };
            button.Click += async (_, _) => await Execute(action); actions.Controls.Add(button); buttons.Add(button);
        }
        var close = new Button { Name = "CloseObjectives", Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel }; actions.Controls.Add(close);
        root.Controls.Add(actions, 0, 1); root.SetColumnSpan(actions, 2);
        root.Controls.Add(status, 0, 2); root.SetColumnSpan(status, 2);
        Controls.Add(root); CancelButton = close;
        objectives.SelectedIndexChanged += (_, _) => { if (!loading) SelectObjective(); };
        Reload(); WowTheme.Apply(this);
    }

    private void Reload()
    {
        loading = true;
        objectives.DataSource = state.Objectives.Items.OrderBy(item => item.Status is ObjectiveStatus.Completed or ObjectiveStatus.Abandoned)
            .ThenByDescending(item => item.Definition.Priority).ThenBy(item => item.CreatedAt)
            .Select(item => new Choice(item.Id, "[" + item.Status + "] " + item.Definition.Title)).ToList();
        objectives.SelectedItem = objectives.Items.Cast<Choice>().FirstOrDefault(item => item.Id == selectedId);
        loading = false;
        if (selectedId.Length > 0) SelectObjective(); else New();
    }

    private void New()
    {
        selectedId = ""; loading = true; objectives.ClearSelected(); loading = false;
        ShowDefinition(new("")); details.Text = "A new objective starts as a proposal. Review it, save it and accept it when you choose to pursue it.\r\n"
            + "Priority 0 is unspecified. Session objectives expire with the current game session, at most twelve hours. "
            + "Partial catalogue keeps the goal open until you verify its scope. Leave qualitative criteria manual. Gold uses copper. Hover over Target ID for formats. Maintain checks equipment, stock, free slots, gold or reputation. Repeat hours run from completion, checked on import.";
    }

    private void SelectObjective()
    {
        if (objectives.SelectedItem is not Choice choice) return;
        selectedId = choice.Id; var objective = state.Objectives.Items.Single(item => item.Id == selectedId);
        ShowDefinition(objective.Definition);
        var progress = PlayerObjectives.Progress(state, objective);
        var steps = state.Advice.Itinerary?.Actions.Where(action => action.ObjectiveIds?.Contains(objective.Id) == true).Select(action => action.Number).ToList() ?? [];
        var date = objective.Source.RecordedAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(objective.Source.RecordedAt).ToLocalTime().ToString("g") : "Date not recorded";
        details.Text = "Progress: " + GameplayProgression.ObjectiveState(state, objective) + "  •  " + objective.Status + (objective.CompletionSource.Length > 0 ? " (" + objective.CompletionSource + ")" : "")
            + (objective.BlockingReason.Length > 0 ? "\r\n" + objective.BlockingReason : "")
            + "\r\nPrevious completions: " + objective.Cycles.Count
            + (objective.Status == ObjectiveStatus.Completed && objective.Definition.Activity?.Reset is "Daily" or "Weekly"
                ? "\r\nNext reset · " + (objective.ResetAt is { } reset ? DateTimeOffset.FromUnixTimeSeconds(reset).ToLocalTime().ToString("g") : "Unknown") : "")
            + (objective.Status == ObjectiveStatus.Completed && objective.Definition.RepeatHours > 0
                ? "\r\nDue " + DateTimeOffset.FromUnixTimeSeconds(objective.CompletedAt).AddHours(objective.Definition.RepeatHours).ToLocalTime().ToString("g")
                : "")
            + "\r\nObserved criteria: " + progress.SatisfiedCriteria + "/" + progress.Criteria
            + (progress.Qualitative ? "; qualitative progress remains unconfirmed." : "")
            + "\r\nChild objectives completed: " + progress.CompletedChildren + "/" + progress.Children
            + (steps.Count > 0 ? "\r\nDisplayed plan: steps " + string.Join(", ", steps) : "\r\nNo linked step in the displayed plan.")
            + "\r\n\r\nOriginal intention (" + date + "):\r\n" + objective.Source.OriginalText.Replace("\r\n", "\n").Replace("\n", "\r\n");
    }

    private void ShowDefinition(ObjectiveDefinition definition)
    {
        title.Text = definition.Title; description.Text = definition.Description; priority.Value = definition.Priority; category.Text = definition.Category;
        journey.SelectedItem = definition.Journey;
        activity = definition.Activity;
        editActivity.Text = activity is null ? "Activity and readiness…" : "Activity · " + activity.Kind + "…";
        partial.Checked = definition.PartialCatalogue;
        cost.Value = definition.ExpectedCopper;
        interval.Value = definition.CostEveryDays;
        role.Text = definition.Role;
        investment.SelectedItem = definition.Investment;
        timing.SelectedItem = definition.Timing; maintain.Checked = definition.Maintain; repeat.Value = definition.RepeatHours;
        scope.SelectedItem = definition.Scope; scope.Enabled = selectedId.Length == 0;
        constraints.Lines = (definition.Constraints ?? []).ToArray(); reason.Clear();
        var choices = state.Objectives.Items.Where(item => item.Id != selectedId).Select(item => new Choice(item.Id, item.Definition.Title)).ToList();
        parent.DataSource = new[] { new Choice("", "None") }.Concat(choices).ToList();
        parent.SelectedItem = parent.Items.Cast<Choice>().FirstOrDefault(choice => choice.Id == definition.ParentId) ?? parent.Items[0];
        dependencies.Items.Clear();
        foreach (var choice in choices) dependencies.Items.Add(choice, definition.Dependencies?.Contains(choice.Id) == true);
        criteria.Rows.Clear();
        foreach (var criterion in definition.Criteria ?? [])
        {
            var confirmation = criterion.Kind != "QuestPhase" ? criterion.Kind : criterion.Phase == "Pickup" ? "Quest pickup" : criterion.Phase == "Objective" ? "Quest objectives" : "Quest turn-in";
            var row = criteria.Rows[criteria.Rows.Add(criterion.Description, confirmation, criterion.QuestId > 0 ? criterion.QuestId.ToString() : criterion.Target, criterion.Minimum)];
            row.Tag = criterion.Id;
        }
        UpdateButtons();
    }

    private ObjectiveDefinition Definition()
    {
        criteria.EndEdit();
        var conditions = new List<ObjectiveCriterion>();
        foreach (DataGridViewRow row in criteria.Rows)
        {
            if (row.IsNewRow) continue;
            var text = row.Cells["description"].Value?.ToString() ?? "";
            var confirmation = row.Cells["confirmation"].Value?.ToString() ?? "Manual";
            var questText = row.Cells["questId"].Value?.ToString() ?? "";
            var minimumText = row.Cells["minimum"].Value?.ToString()?.Trim();
            if (!long.TryParse(string.IsNullOrEmpty(minimumText) ? "1" : minimumText, out var minimum))
                throw new ProtocolException("Enter a whole number for the minimum.");
            if (ProgressionEvidence.Kinds.Contains(confirmation))
            {
                var entries = confirmation is "QuestHistory" or "CollectedItem" or "Title" or "Companion" or "Recipe" or "Mount" or "LegacyChallenge" or "AccountLegacy"
                    ? questText.Split(',', StringSplitOptions.TrimEntries) : [questText.Trim()];
                if (conditions.Count + entries.Length > 16)
                    throw new ProtocolException("Use up to 16 criteria per objective. Group larger collections with child objectives.");
                for (var index = 0; index < entries.Length; index++)
                {
                    var existing = index == 0 ? row.Tag as string : null;
                    conditions.Add(new(existing ?? "criterion-" + Guid.NewGuid().ToString("N"), text, confirmation)
                        { Target = entries[index], Minimum = minimum });
                }
                continue;
            }
            if (minimum != 1) throw new ProtocolException("Leave the minimum at 1 for manual or quest criteria.");
            var manual = confirmation == "Manual";
            if (manual && questText.Length > 0) throw new ProtocolException("Choose a quest confirmation for a quest ID, or clear that ID for a manual criterion.");
            if (!manual && (!int.TryParse(questText, out var quest) || quest <= 0)) throw new ProtocolException("A quest confirmation needs a positive quest ID.");
            var id = row.Tag as string ?? "criterion-" + Guid.NewGuid().ToString("N");
            conditions.Add(new(id, text, manual ? "Manual" : "QuestPhase", manual ? 0 : int.Parse(questText),
                manual ? "" : confirmation == "Quest pickup" ? "Pickup" : confirmation == "Quest objectives" ? "Objective" : "TurnIn"));
        }
        return new(title.Text.Trim(), description.Text, (parent.SelectedItem as Choice)?.Id ?? "",
            dependencies.CheckedItems.Cast<Choice>().Select(item => item.Id).ToList(), conditions, (int)priority.Value,
            constraints.Lines.Where(line => !string.IsNullOrWhiteSpace(line)).ToList(), scope.Text, category.Text.Trim())
            { Journey = journey.Text, Activity = activity, PartialCatalogue = partial.Checked, ExpectedCopper = (long)cost.Value, CostEveryDays = (int)interval.Value, Role = role.Text.Trim(), Investment = investment.Text, Timing = timing.Text, Maintain = maintain.Checked, RepeatHours = (int)repeat.Value,
                Mandatory = state.Objectives.Items.FirstOrDefault(item => item.Id == selectedId)?.Definition.Mandatory == true };
    }

    private void UpdateButtons()
    {
        var objective = state.Objectives.Items.FirstOrDefault(item => item.Id == selectedId);
        foreach (var button in buttons)
            button.Enabled = button.Name switch
            {
                "NewObjective" or "NewNetwork" => state.Objectives.Items.Count < PlayerObjectives.Capacity,
                "ObjectiveSave" => objective is null || objective.Status is not (ObjectiveStatus.Completed or ObjectiveStatus.Abandoned),
                "ObjectiveReopen" => objective?.Status == ObjectiveStatus.Completed,
                "ObjectiveAccept" => objective?.Status == ObjectiveStatus.Proposed,
                "ObjectivePause" => objective?.Status is ObjectiveStatus.Accepted or ObjectiveStatus.Active or ObjectiveStatus.Blocked,
                "ObjectiveResume" => objective?.Status is ObjectiveStatus.Paused or ObjectiveStatus.Blocked && objective.BlockKind != "Session",
                "ObjectiveBlock" or "ObjectiveComplete" => objective?.Status == ObjectiveStatus.Active,
                "ObjectiveAbandon" => objective is not null && objective.Status is not (ObjectiveStatus.Completed or ObjectiveStatus.Abandoned), _ => true
            };
    }

    private async Task Execute(string action)
    {
        foreach (var button in buttons) button.Enabled = false;
        try
        {
            var id = selectedId.Length > 0 ? selectedId : "objective:" + Guid.NewGuid().ToString("N");
            var definition = action == "Save" ? Definition() : null;
            var command = new ObjectiveCommand(action == "Save" ? selectedId.Length == 0 ? "Create" : "Edit" : action, id, definition, reason.Text);
            state = await save(state.CharacterId, expected, command); expected = PlayerObjectives.EditToken(state); selectedId = id;
            Reload(); status.Text = "Objective saved locally. Use ChatGPT → Update advice when you want a new shared plan.";
        }
        catch (Exception error) { status.Text = error.Message; }
        finally { UpdateButtons(); }
    }
}
