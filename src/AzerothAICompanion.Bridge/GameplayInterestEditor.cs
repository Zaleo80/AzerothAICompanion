using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

// Only the player's own interpretations are shown. All changes remain in the wizard draft.
internal sealed class GameplayInterestEditor : TableLayoutPanel
{
    private static readonly int[] Levels = [1, 2, 3, -1];
    private readonly ComboBox entries = new()
    {
        Name = "GameplayInterests", AccessibleName = "Interests and avoidances",
        Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DropDownWidth = 540
    };
    private readonly ComboBox level = new()
    {
        Name = "InterestLevel", AccessibleName = "Interest level",
        DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill
    };
    private readonly TextBox condition = new()
    {
        Name = "InterestCondition", AccessibleName = "When this applies",
        PlaceholderText = "When this applies (optional)", Dock = DockStyle.Fill,
        MaxLength = GameplayInterests.ConditionLimit
    };
    private List<GameplayInterest> values = [];
    private readonly List<int> indices = [];
    private bool loading;

    internal GameplayInterestEditor()
    {
        Name = "InterestEditor"; Dock = DockStyle.Top; AutoSize = true; ColumnCount = 4; RowCount = 2;
        ColumnStyles.Add(new(SizeType.AutoSize));
        ColumnStyles.Add(new(SizeType.Percent, 100));
        ColumnStyles.Add(new(SizeType.Absolute, 170));
        ColumnStyles.Add(new(SizeType.AutoSize));
        RowStyles.Add(new(SizeType.AutoSize)); RowStyles.Add(new(SizeType.AutoSize));
        var remove = new Button { Name = "RemoveInterest", Text = "Remove", AutoSize = true };
        Controls.Add(new Label { Text = "Interests", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        Controls.Add(entries, 1, 0); Controls.Add(level, 2, 0); Controls.Add(remove, 3, 0);
        Controls.Add(new Label { Text = "When", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 1);
        Controls.Add(condition, 1, 1); SetColumnSpan(condition, 3);
        level.Items.AddRange(Levels.Select(GameplayInterests.Label).ToArray());
        entries.SelectedIndexChanged += (_, _) =>
        {
            if (loading || entries.SelectedIndex < 0) return;
            var item = values[indices[entries.SelectedIndex]];
            loading = true;
            level.SelectedIndex = Array.IndexOf(Levels, item.Weight);
            condition.Text = item.Condition;
            loading = false;
        };
        level.SelectedIndexChanged += (_, _) => UpdateDraft();
        condition.TextChanged += (_, _) => UpdateDraft();
        remove.Click += (_, _) =>
        {
            if (entries.SelectedIndex < 0) return;
            int index = indices[entries.SelectedIndex];
            values[index] = values[index] with { Origin = "Player", Removed = true };
            Render(entries.SelectedIndex);
        };
    }

    private void UpdateDraft()
    {
        if (loading || entries.SelectedIndex < 0 || level.SelectedIndex < 0) return;
        var index = indices[entries.SelectedIndex];
        var edited = values[index] with { Origin = "Player", Weight = Levels[level.SelectedIndex], Condition = condition.Text.Trim() };
        values[index] = edited;
        loading = true;
        entries.Items[entries.SelectedIndex] = GameplayInterests.Summary(edited);
        loading = false;
    }

    internal List<GameplayInterest> Read() => [.. values];

    internal void LoadDraft(GoalPreferenceProfile profile)
    {
        values = [.. profile.Interests];
        Render(0);
    }

    private void Render(int selected)
    {
        loading = true;
        entries.Items.Clear(); indices.Clear();
        for (int i = 0; i < values.Count; i++)
            if (!values[i].Removed)
            {
                indices.Add(i);
                entries.Items.Add(GameplayInterests.Summary(values[i]));
            }
        Visible = entries.Items.Count > 0;
        loading = false;
        if (entries.Items.Count > 0) entries.SelectedIndex = Math.Min(selected, entries.Items.Count - 1);
    }
}
