using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

// The parent objective owns the draft. Closing this window never saves a strategy or requests advice.
internal sealed class ActivityPlanForm : Form
{
    internal ActivityPlan? Result { get; private set; }

    internal ActivityPlanForm(ActivityPlan? initial)
    {
        var plan = initial ?? new ActivityPlan();
        Text = "Activity and readiness";
        Name = "ActivityEditor";
        StartPosition = FormStartPosition.CenterParent;
        Size = new(720, 780);
        MinimumSize = new(580, 460);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new(12) };
        grid.ColumnStyles.Add(new(SizeType.Absolute, 190));
        grid.ColumnStyles.Add(new(SizeType.Percent, 100));
        scroll.Controls.Add(grid);
        void Row(string caption, Control input)
        {
            var row = grid.RowCount++;
            grid.RowStyles.Add(new(SizeType.AutoSize));
            grid.Controls.Add(new Label { Text = caption, AutoSize = true, Padding = new(0,5,0,0) }, 0, row);
            input.Dock = DockStyle.Top;
            grid.Controls.Add(input, 1, row);
        }
        ComboBox Pick(string caption, string[] options, string value)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            box.Items.AddRange(options);
            box.SelectedItem = value;
            Row(caption, box);
            return box;
        }
        DateTimePicker Date(string caption, long? value)
        {
            var picker = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "ddd dd MMM yyyy HH:mm",
                ShowCheckBox = true, Value = value is null ? DateTime.Now : DateTimeOffset.FromUnixTimeSeconds(value.Value).LocalDateTime,
                Checked = value != null };
            Row(caption, picker);
            return picker;
        }
        static long? Stamp(DateTimePicker picker) => picker.Checked ? new DateTimeOffset(picker.Value).ToUnixTimeSeconds() : null;
        var kind = Pick("Activity", ActivityReview.Kinds, plan.Kind);
        var feedback = Pick("Personal experience", ActivityReview.Feedback, plan.Feedback);
        var notes = new TextBox { Multiline = true, Height = 65, ScrollBars = ScrollBars.Vertical, MaxLength = 1000,
            Text = plan.Notes, PlaceholderText = "Learning goals, difficulties, friends, guild or roleplay commitments" };
        Row("Player notes", notes);
        var ratings = ActivityReview.Dimensions.ToDictionary(d => d, d => Pick(d, ActivityReview.Ratings, plan.Readiness.GetValueOrDefault(d,"Unknown")));
        var estimates = new Dictionary<string,TextBox>();
        foreach (var stage in ActivityReview.Stages)
        {
            var box = new TextBox { MaxLength = 5, PlaceholderText = "Minutes · blank if unknown, 0 if unnecessary",
                Text = plan.Minutes.TryGetValue(stage, out var value) ? value.ToString() : "" };
            estimates.Add(stage, box);
            Row(stage + " (min)", box);
        }
        var start = Date("Available from (local)", plan.StartsAt);
        var end = Date("Available until (local)", plan.EndsAt);
        var reset = Pick("Verified reset cycle", ActivityReview.Resets, plan.Reset);
        var name = new TextBox { Text = plan.LockName, PlaceholderText = "Optional exact saved instance name", MaxLength = 200 };
        Row("Compare saved lock", name);
        var difficulty = new NumericUpDown { Maximum = 10000, Value = plan.Difficulty };
        Row("Difficulty ID", difficulty);
        Row("Evidence", new Label { AutoSize = true, MaximumSize = new(390,0),
            Text = "Set a reset only for a confirmed daily or weekly activity. Use separate criteria for bosses, dungeon rewards and loot. Personal mastery uses manual confirmation." });
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new(8) };
        var apply = new Button { Text = "Apply to draft", AutoSize = true };
        apply.Click += (_, _) =>
        {
            var minutes = new Dictionary<string,int>();
            foreach (var (key, box) in estimates)
            {
                if (string.IsNullOrWhiteSpace(box.Text)) continue;
                if (!int.TryParse(box.Text, out var n) || n is < 0 or > 10080)
                {
                    _ = EmbeddedDialogs.NotifyAsync(this, "Use whole minutes between 0 and 10080.");
                    box.Focus();
                    return;
                }
                minutes[key] = n;
            }
            if (Stamp(end) <= Stamp(start)) { _ = EmbeddedDialogs.NotifyAsync(this, "The end must be later than the start."); return; }
            Result = new() { Kind = kind.Text, Feedback = feedback.Text, Notes = notes.Text.Trim(), Reset = reset.Text,
                LockName = name.Text.Trim(), Difficulty = (int)difficulty.Value, StartsAt = Stamp(start), EndsAt = Stamp(end),
                Minutes = minutes, Readiness = ratings.ToDictionary(p => p.Key, p => p.Value.Text) };
            this.AcceptInside();
        };
        var clear = new Button { Text = "Remove activity", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        buttons.Controls.AddRange([apply, clear, cancel]);
        CancelButton = cancel;
        Controls.Add(scroll);
        Controls.Add(buttons);
        WowTheme.Apply(this);
    }
}
