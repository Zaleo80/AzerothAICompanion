using AzerothAICompanion.Core;
namespace AzerothAICompanion.Bridge;

/// <summary>One selected character's private goal list. Types and scope stay internal.</summary>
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
        var phases = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var timing = new ComboBox { Name = "GoalTiming", DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        timing.Items.AddRange(["Throughout the journey", "While levelling", "At maximum level", "Finish at maximum level"]);
        phases.Controls.Add(new Label { Text = "Pursue selected goal", AutoSize = true, Padding = new(0, 5, 6, 0) });
        phases.Controls.Add(timing);
        list.SelectedIndexChanged += (_, _) =>
        {
            timing.Enabled = list.SelectedItem is GoalSuggestion;
            timing.SelectedIndex = list.SelectedItem is GoalSuggestion row ? GameplayProgression.Timings.ToList().IndexOf(row.Timing) : -1;
        };
        timing.SelectionChangeCommitted += (_, _) =>
        {
            if (list.SelectedItem is not GoalSuggestion row || timing.SelectedIndex < 0) return;
            var updated = row with { Timing = GameplayProgression.Timings[timing.SelectedIndex] };
            suggestions[suggestions.FindIndex(item => item.Id == row.Id)] = updated;
            list.Items[list.SelectedIndex] = updated;
        };
        Controls.Add(list); Controls.Add(detail); Controls.Add(phases); Controls.Add(actions);
        SizeChanged += (_, _) => detail.MaximumSize = new(Math.Max(250, ClientSize.Width - 8), 0);
        list.SelectedIndexChanged += (_, _) => detail.Text = list.SelectedItem is GoalSuggestion item
            ? string.Join(" ", new[] { item.Description, item.Complementary ? "Complementary idea: " + item.Reason : item.Reason }.Where(value => value.Length > 0).Distinct()) : "";
        add.Click += (_, _) =>
        {
            var text = title.Text.Trim(); if (text.Length == 0 || suggestions.Count >= GoalPreferences.MaximumGoals) return;
            var id = "goal:" + NavigationNetworks.Fingerprint(text)[..24];
            var existing = suggestions.FindIndex(item => item.Id == id || string.Equals(item.Title, text, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0) suggestions[existing] = suggestions[existing] with { Status = "Selected" };
            else suggestions.Add(new(id, text, text, "Goal", "character", "Player", text, "", false, "Selected"));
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
