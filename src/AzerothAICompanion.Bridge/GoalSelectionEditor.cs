using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class GoalSelectionEditor : UserControl
{
    private readonly DataGridView grid = new() { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
    private List<GoalSuggestion> suggestions = [];
    private readonly bool complementary;
    private bool rendering;
    internal event Action? Changed;
    internal GoalSelectionEditor(bool complementary)
    {
        this.complementary = complementary; Name = complementary ? "ExtendGoals" : "QuantifyGoals"; Dock = DockStyle.Fill;
        grid.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Selected", HeaderText = "Include", FillWeight = 30 });
        grid.Columns.Add("Title", "Identifiable goal");
        grid.Columns.Add(new DataGridViewComboBoxColumn { Name = "Kind", HeaderText = "Type", DataSource = new[] { "Goal", "Objective", "MandatoryObjective", "Constraint", "Session" } });
        grid.Columns.Add(new DataGridViewComboBoxColumn { Name = "Scope", HeaderText = "Scope", DataSource = new[] { "character", "player", "session" }, FillWeight = 55 });
        grid.Columns.Add("Reason", "Description / reason"); grid.Columns["Reason"]!.FillWeight = 170;
        grid.Columns.Add(new DataGridViewComboBoxColumn { Name = "Timing", HeaderText = "When", DataSource = GameplayProgression.Timings.ToArray(),
            ToolTipText = "Both phases, while levelling, at maximum level, or finish upon reaching the cap." });
        grid.Columns["Kind"]!.HeaderText = "Kind";
        grid.Columns.Add(new DataGridViewComboBoxColumn { Name = "GoalType", HeaderText = "Goal type",
            DataSource = GoalTypes.Values.ToArray(), ToolTipText = GoalTypes.Guidance });
        grid.DataError += (_, e) => { e.ThrowException = false; };
        grid.CurrentCellDirtyStateChanged += (_, _) => { if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        grid.CellValueChanged += (_, _) => { if (!rendering) Changed?.Invoke(); };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var add = new Button { Name = complementary ? "AddComplementaryGoal" : "AddStructuredGoal", Text = "Add my own goal", AutoSize = true };
        var reject = new Button { Text = "Exclude selected goal", AutoSize = true };
        var remove = new Button { Name = "RemoveDraftGoal", Text = "Remove from draft", AutoSize = true };
        add.Click += (_, _) =>
        {
            ReadRows(); suggestions.Add(new("goal:" + Guid.NewGuid().ToString("N"), "My goal", "", "Goal", "character", "Player", "", "", complementary, "Selected")); Render();
            Changed?.Invoke();
            grid.CurrentCell = grid.Rows[^1].Cells["Title"]; grid.BeginEdit(true);
        };
        reject.Click += (_, _) => { if (grid.CurrentRow is { } row) row.Cells["Selected"].Value = false; };
        remove.Click += (_, _) => { if (grid.CurrentRow is not { } row) return; var index = row.Index; ReadRows(); suggestions.RemoveAt(index); Render(); Changed?.Invoke(); };
        actions.Controls.Add(add); actions.Controls.Add(reject); actions.Controls.Add(remove); Controls.Add(grid); Controls.Add(actions);
    }
    internal void LoadSuggestions(IEnumerable<GoalSuggestion> values) { suggestions = values.Where(value => value.Complementary == complementary).ToList(); Render(); }
    internal List<GoalSuggestion> Read() { ReadRows(); GoalSuggestions.Validate(suggestions); return suggestions.ToList(); }
    private void ReadRows()
    {
        grid.EndEdit();
        for (var index = 0; index < grid.Rows.Count; index++)
        {
            var row = grid.Rows[index]; var old = suggestions[index];
            suggestions[index] = old with { Title = row.Cells["Title"].Value?.ToString()?.Trim() ?? "",
                GoalType = row.Cells["Kind"].Value?.ToString() is "Constraint" or "Session" || row.Cells["Scope"].Value?.ToString() == "session"
                    ? null : row.Cells["GoalType"].Value?.ToString(),
                Timing = row.Cells["Timing"].Value?.ToString() ?? "Both", Kind = row.Cells["Kind"].Value?.ToString() ?? "Goal", Scope = row.Cells["Scope"].Value?.ToString() ?? "character",
                Description = row.Cells["Reason"].Value?.ToString() ?? "",
                Status = row.Cells["Selected"].Value is true ? "Selected" : old.Status == "Selected" ? "Rejected" : old.Status };
        }
    }
    private void Render()
    {
        rendering = true;
        grid.Rows.Clear();
        foreach (var value in suggestions)
        {
            var index = grid.Rows.Add(value.Status == "Selected", value.Title, value.Kind, value.Scope, value.Description.Length > 0 ? value.Description : value.Reason, value.Timing);
            grid.Rows[index].Cells["GoalType"].Value = value.GoalType;
            grid.Rows[index].Cells["Title"].ToolTipText = $"{value.Origin}\nOriginal wording: {value.SourceQuote}\nWhy: {value.Reason}";
        }
        rendering = false;
    }
}
