using AzerothAICompanion.Core;
namespace AzerothAICompanion.Bridge;

/// <summary>One selected character's private goals, goal types and soft preferences.</summary>
internal sealed class GoalListEditor : UserControl
{
    private readonly ListBox list = new() { Name = "OnboardingGoals", Dock = DockStyle.Fill, HorizontalScrollbar = true, IntegralHeight = false, DisplayMember = nameof(GoalSuggestion.Title) };
    private readonly TextBox title = new() { Name = "NewGoalTitle", Dock = DockStyle.Fill, MaxLength = 200, PlaceholderText = "Add a goal in your own words" };
    private readonly Label detail = new() { Name = "GoalExplanation", Dock = DockStyle.Bottom, AutoSize = true, Padding = new(0, 12, 0, 12) };
    private List<GoalSuggestion> suggestions = [];
    internal GoalListEditor()
    {
        Name = "GoalListEditor";
        var actions = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 3, AutoSize = true };
        actions.ColumnStyles.Add(new(SizeType.Percent, 100)); actions.ColumnStyles.Add(new(SizeType.AutoSize)); actions.ColumnStyles.Add(new(SizeType.AutoSize));
        var add = new Button { Name = "AddGoal", Text = "Add", AutoSize = true };
        var remove = new Button { Name = "RemoveGoal", Text = "Remove selected", AutoSize = true };
        actions.Controls.Add(title, 0, 0); actions.Controls.Add(add, 1, 0); actions.Controls.Add(remove, 2, 0);
        var preferences = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var domain = new TextBox { Name = "AvoidanceElement", AccessibleName = "What would you rather avoid?",
            PlaceholderText = "Describe any activity or situation", MaxLength = 200, Width = 300 };
        var avoid = new Button { Name = "AddAvoidance", Text = "Prefer to avoid", AutoSize = true, Enabled = false };
        domain.TextChanged += (_, _) => avoid.Enabled = !string.IsNullOrWhiteSpace(domain.Text);
        preferences.Controls.Add(domain);
        preferences.Controls.Add(avoid);
        domain.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; avoid.PerformClick(); } };
        avoid.Click += (_, _) =>
        {
            var activity = domain.Text.Trim();
            if (activity.Length == 0) return;
            var index = suggestions.FindIndex(s => s.Kind == "Avoidance" && s.Title.Equals(activity, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) suggestions[index] = suggestions[index] with { Status = "Selected" };
            else if (suggestions.Count < 128)
                suggestions.Add(new("avoid:" + Guid.NewGuid().ToString("N"), activity, activity,
                    "Avoidance", "character", "Player", activity, "", false, "Selected"));
            else return;
            Render();
            list.SelectedItem = suggestions.First(s => s.Kind == "Avoidance" && s.Title.Equals(activity, StringComparison.OrdinalIgnoreCase));
            domain.Clear();
        };
        list.FormattingEnabled = true;
        list.Format += (_, e) =>
        {
            if (e.ListItem is GoalSuggestion { Kind: "Avoidance" } value) e.Value = "Prefer to avoid · " + value.Title;
            else if (e.ListItem is GoalSuggestion { GoalType: { } goalType } goal) e.Value = goalType + " · " + goal.Title;
        };
        var phases = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var type = new ComboBox { Name = "GoalType", AccessibleName = "Goal type", DropDownStyle = ComboBoxStyle.DropDownList, Width = 145 };
        type.Items.AddRange(GoalTypes.Values.ToArray());
        phases.Controls.Add(new Label { Text = "Goal type", AutoSize = true, Padding = new(0, 5, 6, 0) });
        phases.Controls.Add(type);
        var timing = new ComboBox { Name = "GoalTiming", DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        timing.Items.AddRange(["Throughout the journey", "While levelling", "At maximum level", "Finish at maximum level"]);
        phases.Controls.Add(new Label { Text = "When", AutoSize = true, Padding = new(0, 5, 6, 0) });
        phases.Controls.Add(timing);
        list.SelectedIndexChanged += (_, _) =>
        {
            type.Enabled = list.SelectedItem is GoalSuggestion { Kind: "Goal" or "Objective" or "MandatoryObjective" };
            type.SelectedIndex = type.Enabled && list.SelectedItem is GoalSuggestion { GoalType: { } current } ? type.Items.IndexOf(current) : -1;
            timing.Enabled = list.SelectedItem is GoalSuggestion { Kind: not "Avoidance" };
            timing.SelectedIndex = timing.Enabled && list.SelectedItem is GoalSuggestion row ? GameplayProgression.Timings.ToList().IndexOf(row.Timing) : -1;
        };
        type.SelectionChangeCommitted += (_, _) =>
        {
            if (!type.Enabled || list.SelectedItem is not GoalSuggestion row || type.SelectedItem is not string goalType) return;
            var updated = row with { GoalType = goalType };
            suggestions[suggestions.FindIndex(item => item.Id == row.Id)] = updated;
            list.Items[list.SelectedIndex] = updated;
        };
        timing.SelectionChangeCommitted += (_, _) =>
        {
            if (list.SelectedItem is not GoalSuggestion row || timing.SelectedIndex < 0) return;
            var updated = row with { Timing = GameplayProgression.Timings[timing.SelectedIndex] };
            suggestions[suggestions.FindIndex(item => item.Id == row.Id)] = updated;
            list.Items[list.SelectedIndex] = updated;
        };
        Controls.Add(list); Controls.Add(detail); Controls.Add(phases); Controls.Add(preferences); Controls.Add(actions);
        SizeChanged += (_, _) => detail.MaximumSize = new(Math.Max(250, ClientSize.Width - 8), 0);
        list.SelectedIndexChanged += (_, _) => detail.Text = list.SelectedItem is GoalSuggestion { Kind: "Avoidance" }
            ? "Usually skipped. You may still see an optional tip if this helps another goal with little effort."
            : list.SelectedItem is GoalSuggestion item
            ? string.Join(" ", new[] { item.Description, item.Complementary ? "Complementary idea: " + item.Reason : item.Reason }.Where(value => value.Length > 0).Distinct()) : "";
        add.Click += (_, _) =>
        {
            var text = title.Text.Trim(); if (text.Length == 0) return;
            var id = "goal:" + NavigationNetworks.Fingerprint(text)[..24];
            var existing = suggestions.FindIndex(item => item.Kind != "Avoidance" && (item.Id == id || string.Equals(item.Title, text, StringComparison.OrdinalIgnoreCase)));
            if (existing >= 0) suggestions[existing] = suggestions[existing] with { Status = "Selected" };
            else if (suggestions.Count < 128 && suggestions.Count(item => item.Kind is "Goal" or "Objective" or "MandatoryObjective") < GoalPreferences.MaximumGoals)
                suggestions.Add(new(id, text, text, "Goal", "character", "Player", text, "", false, "Selected") { GoalType = "Achievement" });
            else return;
            title.Clear(); Render(); list.SelectedIndex = list.Items.Count - 1;
        };
        remove.Click += (_, _) =>
        {
            if (list.SelectedItem is not GoalSuggestion item) return;
            suggestions = suggestions.Select(value => value.Id == item.Id ? value with { Status = "Rejected" } : value).ToList(); Render();
        };
        title.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; add.PerformClick(); } };
    }
    internal List<GoalSuggestion> Read() => suggestions.ToList();
    internal void LoadSuggestions(List<GoalSuggestion> values) { GoalSuggestions.Validate(values); suggestions = values.ToList(); Render(); }
    private void Render()
    {
        list.Items.Clear(); list.Items.AddRange(suggestions.Where(item => item.Status == "Selected").Cast<object>().ToArray());
        if (list.Items.Count > 0) list.SelectedIndex = 0; else detail.Text = "Add a goal above, or go back to describe what you enjoy.";
    }
}
