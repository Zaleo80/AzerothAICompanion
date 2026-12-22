namespace AIAssistant.Bridge;

internal sealed class GamePathDialog : Form
{
    private readonly TextBox path = new() { Dock = DockStyle.Fill, AccessibleName = "Path" };
    private readonly ListBox entries = new() { Dock = DockStyle.Fill, AccessibleName = "Folders and files", IntegralHeight = false };
    private readonly Label status = new() { Dock = DockStyle.Bottom, Height = 48, TextAlign = ContentAlignment.MiddleLeft };
    private readonly bool export;
    private string directory = "";
    internal string SelectedPath { get; private set; } = "";

    internal GamePathDialog(string initial, bool export = false)
    {
        this.export = export;
        Text = export ? "Choose AIAssistant.lua" : "Choose the _forever_ or _retail_ game folder";
        ClientSize = new(650, 430);
        Padding = new(16);
        var toolbar = new Panel { Dock = DockStyle.Top, Height = 36 };
        var up = new Button { Text = "Up", Dock = DockStyle.Left };
        var go = new Button { Text = "Go", Dock = DockStyle.Right };
        toolbar.Controls.AddRange([path, up, go]);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 48 };
        var use = new QuestSetupButton { Text = export ? "Select file" : "Select folder", AutoSize = true };
        var cancel = new QuestSetupButton { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        actions.Controls.AddRange([use, cancel]);
        Controls.AddRange([entries, toolbar, status, actions]);
        WowTheme.Apply(this);
        use.BackColor = WowTheme.Gold;
        CancelButton = cancel;
        AcceptButton = go;
        go.Click += (_, _) => Browse(path.Text);
        up.Click += (_, _) => Browse(directory.Length == 0 ? "" : Directory.GetParent(directory)?.FullName ?? "");
        entries.SelectedIndexChanged += (_, _) =>
        {
            if (entries.SelectedItem is string name) path.Text = Path.Combine(directory, name);
        };
        entries.DoubleClick += (_, _) => Browse(path.Text);
        use.Click += (_, _) =>
        {
            var value = path.Text.Trim();
            if (export ? File.Exists(value) && Path.GetFileName(value).Equals("AIAssistant.lua", StringComparison.OrdinalIgnoreCase)
                : BundledAssets.Supported(value))
            {
                SelectedPath = Path.GetFullPath(value);
                this.AcceptInside();
            }
            else status.Text = export ? "Choose AIAssistant.lua from your account’s SavedVariables folder."
                : "Choose the _forever_ or _retail_ folder inside World of Warcraft.";
        };
        Browse(File.Exists(initial) ? Path.GetDirectoryName(initial) ?? "" : Directory.Exists(initial) ? initial : "");
        if (File.Exists(initial)) path.Text = initial;
    }

    private void Browse(string value)
    {
        try
        {
            value = value.Trim();
            if (export && File.Exists(value)) { path.Text = value; return; }
            var folder = value.Length == 0 ? "" : Path.GetFullPath(value);
            string[] names = folder.Length == 0 ? Directory.GetLogicalDrives()
                : Directory.EnumerateDirectories(folder).Select(p => Path.GetFileName(p))
                    .Order(StringComparer.CurrentCultureIgnoreCase).ToArray();
            directory = path.Text = folder;
            entries.Items.Clear();
            if (export && folder.Length != 0 && File.Exists(Path.Combine(folder, "AIAssistant.lua")))
                entries.Items.Add("AIAssistant.lua");
            entries.Items.AddRange(names);
            status.Text = "Double-click a folder to open it, or paste a path above. Use Up to return to the drives.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            status.Text = "Cannot open that folder. Check the path and access permissions.";
        }
    }
}
