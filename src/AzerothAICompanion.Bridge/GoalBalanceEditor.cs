using AzerothAICompanion.Core;
namespace AzerothAICompanion.Bridge;

internal sealed class GoalBalanceEditor : UserControl
{
    private sealed class ScrollRows : FlowLayoutPanel
    {
        private double wheelRemainder;
        internal void ScrollWheel(int delta)
        {
            var current = -AutoScrollPosition.Y;
            wheelRemainder += delta * 54d / 120;
            var pixels = (int)wheelRemainder; wheelRemainder -= pixels;
            AutoScrollPosition = new(0, Math.Clamp(current - pixels, 0, Math.Max(0, DisplayRectangle.Height - ClientSize.Height)));
        }
        protected override void OnMouseWheel(MouseEventArgs e) { ScrollWheel(e.Delta); if (e is HandledMouseEventArgs handled) handled.Handled = true; }
    }
    private readonly ScrollRows rows = new() { Dock = DockStyle.Fill, AutoScroll = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
    private readonly Label summary = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new(0, 4, 0, 10) };
    private readonly Dictionary<string, double> scores = [];
    private readonly Dictionary<string, GoalImportanceSlider> sliders = [];
    private readonly bool showExcluded;
    internal GoalPreferenceProfile Profile { get; private set; } = new();
    internal event Action? Changed;
    internal GoalBalanceEditor(bool showExcluded = true)
    {
        this.showExcluded = showExcluded;
        Name = "GoalBalanceEditor"; Dock = DockStyle.Fill; Controls.Add(rows); Controls.Add(summary);
        void Fit()
        {
            var width = Math.Max(200, rows.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 6);
            summary.MaximumSize = new(Math.Max(200, ClientSize.Width - 8), 0);
            foreach (Control row in rows.Controls) row.Width = width;
        }
        SizeChanged += (_, _) => Fit(); rows.SizeChanged += (_, _) => Fit();
    }
    internal void LoadProfile(GoalPreferenceProfile profile)
    {
        GoalPreferences.Validate(profile); Profile = profile; scores.Clear();
        var active = profile.Goals.Where(g => !g.Rejected).ToList(); var minimum = active.Where(g => g.Weight > 0).Select(g => g.Weight).DefaultIfEmpty(1).Min();
        foreach (var goal in active) scores[goal.Id] = Math.Clamp(goal.Weight / (double)minimum, 1, 2);
        Rebalance(); Render(); Changed?.Invoke();
    }
    private void Rebalance()
    {
        try
        {
            Profile = Profile with { Goals = RelativeGoalBalance.Allocate(Profile.Goals, scores), RelativeBalance = true };
            summary.Text = Profile.Goals.Any(g => !g.Rejected) ? "" : "You can continue without goals or go back to add one. Your interests are separate.";
            summary.Visible = summary.Text.Length > 0;
        }
        catch (ProtocolException error) { summary.Text = error.Message; summary.Visible = true; }
    }
    private void Render()
    {
        rows.SuspendLayout(); foreach (Control old in rows.Controls.Cast<Control>().ToArray()) old.Dispose(); rows.Controls.Clear(); sliders.Clear();
        var activeCount = Profile.Goals.Count(g => !g.Rejected);
        foreach (var goal in Profile.Goals.Where(g => showExcluded || !g.Rejected))
        {
            var row = new TableLayoutPanel { Name = "GoalRow_" + goal.Id, ColumnCount = 2, RowCount = 2, Height = 54,
                Width = Math.Max(200, rows.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 6), Margin = new(0, 0, 0, 3), Padding = Padding.Empty };
            row.ColumnStyles.Add(new(SizeType.Percent, 100)); row.ColumnStyles.Add(new(SizeType.Absolute, 64));
            row.RowStyles.Add(new(SizeType.Absolute, 22)); row.RowStyles.Add(new(SizeType.Absolute, 30));
            var title = new Label { Text = goal.Title + (goal.Rejected ? " — removed" : ""), Dock = DockStyle.Fill, AutoEllipsis = true, UseMnemonic = false, Margin = Padding.Empty };
            row.Controls.Add(title, 0, 0); row.SetColumnSpan(title, 2);
            var slider = new GoalImportanceSlider { Name = "WeightSlider_" + goal.Id, Dock = DockStyle.Fill, Margin = Padding.Empty,
                Value = scores.GetValueOrDefault(goal.Id, 1), Enabled = !goal.Locked && !goal.Rejected && activeCount > 1, AccessibleName = goal.Title + " relative focus" };
            sliders[goal.Id] = slider;
            var locked = new WowCheckBox { Name = "Lock_" + goal.Id, Text = "Lock", Checked = goal.Locked, AutoSize = false, Enabled = !goal.Rejected, Anchor = AnchorStyles.Left };
            row.Controls.Add(slider, 0, 1); row.Controls.Add(locked, 1, 1);
            slider.Changed += () => { scores[goal.Id] = slider.Value; Rebalance(); Changed?.Invoke(); };
            slider.MouseWheel += (_, e) => { rows.ScrollWheel(e.Delta); if (e is HandledMouseEventArgs handled) handled.Handled = true; };
            locked.CheckedChanged += (_, _) =>
            {
                Profile = Profile with { Goals = Profile.Goals.Select(g => g.Id == goal.Id ? g with { Locked = locked.Checked } : g).ToList() };
                slider.Enabled = !locked.Checked && activeCount > 1; Rebalance(); Changed?.Invoke();
            };
            rows.Controls.Add(row);
        }
        rows.ResumeLayout();
    }
}
