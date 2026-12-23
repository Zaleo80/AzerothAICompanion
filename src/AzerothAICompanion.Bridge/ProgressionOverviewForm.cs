using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class ProgressionOverviewForm : Form
{
    internal ProgressionOverviewForm(CharacterState selected, Func<List<CharacterState>> readStates)
    {
        Name = "ProgressionOverview";
        Text = "Progression overview — " + CharacterChoice.From(selected).Label;
        Size = new(960, 760);
        MinimumSize = new(680, 480);
        StartPosition = FormStartPosition.CenterParent;
        Font = new("Segoe UI", 10);
        var tabs = new TabControl { Dock = DockStyle.Fill };
        TextBox Page(string caption, string name)
        {
            var page = new TabPage(caption) { Padding = new(12) };
            tabs.TabPages.Add(page);
            var view = new TextBox { Name = name, Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                ScrollBars = ScrollBars.Vertical, WordWrap = true };
            page.Controls.Add(view);
            return view;
        }
        var summary = Page("Current character", "ProgressionSummary");
        summary.Text = ProgressionOverview.Describe(selected, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var report = Page("Compare locally", "LocalComparison");
        var controls = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new(0,0,0,8) };
        var other = new ComboBox { Name = "ComparisonCharacter", Width = 260, DropDownStyle = ComboBoxStyle.DropDownList };
        var item = new TextBox { Name = "ComparisonItem", Width = 150, PlaceholderText = "Optional item ID" };
        var compare = new Button { Text = "Compare", AutoSize = true, Name = "CompareCharacters" };
        var clear = new Button { Text = "Clear", AutoSize = true };
        var note = "Choose another imported character to compare dated holdings, skills, recipes and collections on this computer. " +
            "This view does not share data with AI, change the selected character or award progress. Closing it clears your choice.";
        var candidates = readStates().Where(s => s.CharacterId != selected.CharacterId && s.CharacterId != ObservationEngine.GeneralChat)
            .Select(CharacterChoice.From).ToArray();
        other.Items.AddRange(candidates);
        if (candidates.Length == 0) note = "No other imported characters are available. You can continue with the current character.";
        report.Text = note;
        compare.Enabled = false;
        other.SelectedIndexChanged += (_, _) => { report.Text = note; compare.Enabled = other.SelectedItem is CharacterChoice; };
        item.TextChanged += (_, _) => report.Text = note;
        compare.Click += (_, _) =>
        {
            if (other.SelectedItem is not CharacterChoice choice) return;
            int? id = null;
            if (!string.IsNullOrWhiteSpace(item.Text))
            {
                if (!int.TryParse(item.Text, out var value) || value <= 0) { report.Text = "Enter a positive item ID or leave it blank."; return; }
                id = value;
            }
            var states = readStates();
            var current = states.FirstOrDefault(s => s.CharacterId == selected.CharacterId);
            var alternate = states.FirstOrDefault(s => s.CharacterId == choice.Id);
            report.Text = current is null || alternate is null ? "Character no longer available." : ProgressionOverview.Compare(current,alternate,id);
        };
        clear.Click += (_, _) => { other.SelectedIndex = -1; item.Clear(); report.Text = note; };
        controls.Controls.AddRange([other, item, compare, clear]);
        report.Parent!.Controls.Add(controls);
        Controls.Add(tabs);
        WowTheme.Apply(this);
    }
}
