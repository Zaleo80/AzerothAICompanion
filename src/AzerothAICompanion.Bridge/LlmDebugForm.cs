using AzerothAICompanion.Core;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Bridge;

internal sealed class LlmDebugForm : Form
{
    private readonly SqliteLlmDebugStore store;
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 1000 };
    private readonly ListView entries = new() { Name = "LlmDebugEntries", Dock = DockStyle.Fill, View = View.Details,
        FullRowSelect = true, HideSelection = false, MultiSelect = false };
    private readonly RichTextBox detail = new() { Name = "LlmDebugDetail", Dock = DockStyle.Fill, ReadOnly = true,
        DetectUrls = false, WordWrap = false, Font = new Font("Consolas", 10) };
    private readonly ComboBox filter = new() { Name = "LlmDebugFilter", DropDownStyle = ComboBoxStyle.DropDownList, Width = 150 };
    private readonly CheckBox follow = new() { Text = "Follow latest", Checked = true, AutoSize = true };
    private readonly Label summary = new() { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8) };
    private long newest = -1;
    private const string Compare = "Model comparison";
    private static readonly (string, int)[] LogColumns =
        [("Time", 100), ("Activity", 95), ("Stage", 120), ("Provider", 100), ("Model", 140), ("Character", 180), ("Request", 250)];
    private static readonly (string, int)[] ModelColumns =
        [("Model", 185), ("Edition", 95), ("Window", 110), ("Turns", 75), ("Applied", 85), ("Rejected", 90), ("Failed", 75), ("Fixed", 75)];

    internal LlmDebugForm(string directory)
    {
        store = new(directory);
        Text = "AzerothAICompanion — LLM Debug"; Name = "LlmDebug";
        Size = new Size(1100, 800); MinimumSize = new Size(750, 500); StartPosition = FormStartPosition.CenterParent;
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, Padding = new Padding(8) };
        filter.Items.AddRange(["All", Compare, "Chat", "Advice", "Navigation", "Errors / retries", "Knowledge",
            "Map search", "Chat route", "Onboarding", "Bank chat", "Bank advice"]); filter.SelectedIndex = 0;
        toolbar.Controls.Add(filter); toolbar.Controls.Add(follow);
        var copy = new Button { Text = "Copy selected", AutoSize = true };
        copy.Click += (_, _) => { if (detail.TextLength > 0) Clipboard.SetText(detail.Text); };
        toolbar.Controls.Add(copy);
        var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal,
            Size = new Size(1050, 650), SplitterDistance = 250, Panel1MinSize = 100, Panel2MinSize = 150 };
        foreach (var column in LogColumns)
            entries.Columns.Add(column.Item1, column.Item2);
        entries.SelectedIndexChanged += (_, _) => ShowEntry();
        filter.SelectedIndexChanged += (_, _) =>
        {
            entries.Clear();
            foreach (var column in filter.SelectedItem?.ToString() == Compare ? ModelColumns : LogColumns)
                entries.Columns.Add(column.Item1, column.Item2);
            newest = -1;
            RefreshEntries();
        };
        split.Panel1.Controls.Add(entries); split.Panel2.Controls.Add(detail);
        Controls.Add(split); Controls.Add(summary); Controls.Add(toolbar);
        WowTheme.Apply(this);
        entries.BackColor = ChatSurface.Background; entries.ForeColor = ChatSurface.Foreground;
        detail.BackColor = ChatSurface.Background; detail.ForeColor = ChatSurface.Foreground;
        refresh.Tick += (_, _) => RefreshEntries(); refresh.Start(); RefreshEntries();
    }

    private void RefreshEntries()
    {
        try
        {
            var current = store.LatestId();
            if (newest == current) return;
            var all = store.Read();
            newest = current;
            var selected = entries.SelectedItems.Count > 0 ? (entries.SelectedItems[0].Tag as LlmCommunication)?.Id : null;
            var mode = filter.SelectedItem?.ToString() ?? "All";
            if (mode == Compare)
            {
                ShowModels(all);
                return;
            }
            var shown = all.Where(entry => mode == "All" || entry.Activity == mode
                || mode == "Knowledge" && entry.Stage == "Knowledge"
                || mode == "Errors / retries" && entry.Stage is "Error" or "Retry" or "Interrupted" or "Rejected").ToList();
            entries.BeginUpdate(); entries.Items.Clear();
            foreach (var entry in shown)
            {
                var row = new ListViewItem([DateTimeOffset.FromUnixTimeMilliseconds(entry.RecordedAt).ToLocalTime().ToString("HH:mm:ss.fff"),
                    entry.Activity, entry.Stage, entry.Provider, entry.Model, entry.CharacterId, entry.RequestId]) { Tag = entry };
                entries.Items.Add(row);
                if (!follow.Checked && entry.Id == selected) row.Selected = true;
            }
            if (follow.Checked && entries.Items.Count > 0) entries.Items[0].Selected = true;
            entries.EndUpdate(); ShowEntry();
            summary.Text = all.Count == 0 ? "Monitoring starts with this build. No LLM communication recorded yet. Opening Debug does not send a request."
                : $"{shown.Count} shown · Up to {SqliteLlmDebugStore.MaximumEntries} recent entries retained locally. Credentials, private reasoning and transient captured locations are excluded.";
        }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException or JsonException)
        { summary.Text = "Waiting for local monitoring history: " + error.GetType().Name; }
    }

    private void ShowModels(List<LlmCommunication> all)
    {
        var previous = entries.SelectedItems.Count > 0 ? entries.SelectedItems[0].Tag as ModelComparison : null;
        var models = ModelComparison.Read(all);
        entries.BeginUpdate();
        entries.Items.Clear();
        foreach (var m in models)
        {
            var row = new ListViewItem([m.Model, m.Edition, m.Window, m.Turns.Count.ToString(),
                m.Applied.ToString(), m.Rejected.ToString(), m.Failed.ToString(), m.Restored.ToString()]) { Tag = m };
            entries.Items.Add(row);
            if (!follow.Checked && previous?.Model == m.Model && previous.Edition == m.Edition) row.Selected = true;
        }
        if (entries.SelectedItems.Count == 0 && entries.Items.Count > 0) entries.Items[0].Selected = true;
        entries.EndUpdate();
        ShowEntry();
        summary.Text = models.Count == 0 ? "Model comparison starts with the next request. Opening Debug does not send one."
            : $"Choose a model to see {GameplayCatalog.Domains.Count} gameplay domains and {GameplayCatalog.ReviewKeys.Count} independent checks. Uses retained local Debug entries. No extra requests.";
    }

    private void ShowEntry()
    {
        if (entries.SelectedItems.Count > 0 && entries.SelectedItems[0].Tag is ModelComparison comparison)
        {
            detail.Tag = comparison;
            detail.Text = comparison.Report();
            detail.Select(0, 0);
            return;
        }
        if (entries.SelectedItems.Count == 0 || entries.SelectedItems[0].Tag is not LlmCommunication entry)
        { detail.Clear(); detail.Tag = null; return; }
        if (Equals(detail.Tag, entry.Id)) return;
        detail.Tag = entry.Id;
        detail.Text = $"{entry.Activity} · {entry.Stage} · {entry.Provider} / {entry.Model}\nCharacter: {entry.CharacterId}\nRequest: {entry.RequestId}\n\n{ReadableDetail(entry.Detail)}";
        detail.Select(0, 0);
    }

    private static string ReadableDetail(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject value) return text;
            var parameters = value?["parameters"];
            if (parameters?["baseInstructions"]?.GetValue<string>() is { } instructions)
                return "Instructions sent to the model:\n\n" + instructions + "\n\nRequest metadata:\n" + text;
            var input = parameters?["input"]?[0]?["text"]?.GetValue<string>()
                ?? (value?["input"] is JsonValue content && content.TryGetValue<string>(out var raw) ? raw : null);
            if (input is not null)
                return "Context and question sent to the model:\n\n" + (JsonNode.Parse(input)?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? input)
                    + "\n\nComplete request:\n" + text;
            if (value?["params"]?["item"]?["text"]?.GetValue<string>() is { } response)
                return "Response received from the model:\n\n" + response;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { }
        return text;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) refresh.Dispose();
        base.Dispose(disposing);
    }
}
