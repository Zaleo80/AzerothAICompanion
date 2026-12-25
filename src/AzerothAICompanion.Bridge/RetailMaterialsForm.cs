using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class RetailMaterialsForm : Form
{
    internal RetailMaterialsForm(string directory, Action<int> showMap, Action<string>? openBrowser, bool matchingClient)
    {
        Text = "Retail gathering, fishing and vendors";
        Size = new(1080, 620);
        StartPosition = FormStartPosition.CenterParent;
        var atlas = RetailAtlas.For(null);
        var entries = RetailMaterials.Load(directory, atlas);
        var search = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Search item, zone, vendor, node, pool or profession" };
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false,
            RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            AutoGenerateColumns = false };
        foreach (var (field, title, width) in new[] { ("Kind","Type",90), ("Item","Material",180), ("Zone","Map",160),
            ("Location","Vendor, node or area",200), ("ReportedCost","Listed cost",100), ("Requirement","Reported requirement",215), ("ReportedPercent","Catch %",85) })
            grid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = field, HeaderText = title, Width = width });
        var note = new Label { Dock = DockStyle.Bottom, Height = 68, Padding = new(6) };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 82 };
        var source = new Button { AutoSize = true, Text = "MatFinder on CurseForge" };
        var import = new Button { AutoSize = true, Text = "Import MatFinder ZIP…" };
        var positions = new Button { AutoSize=true,Text="Import both GatherMate2 ZIPs…" };
        var nodeSource = new Button { AutoSize=true,Text="GatherMate2 Data 42.0" };
        var nameSource = new Button { AutoSize=true,Text="GatherMate2 1.52.7" };
        var status = new Label { Dock=DockStyle.Bottom, Height=50, Padding=new(6) };
        void DescribeNodes()
        {
            var count=RetailMaterials.Gathering(directory,atlas).Count;
            status.Text=count>0
                ? $"{count:N0} reported locations before character filters. The map samples eligible locations. No current spawns confirmed."
                : "Optional map locations require both original GatherMate2 archives and matching Retail map data. No addon installation required.";
        }
        nodeSource.Click+=(_,_)=>HelpLinks.Open(this,RetailMaterials.DataUrl,openBrowser);
        nameSource.Click+=(_,_)=>HelpLinks.Open(this,RetailMaterials.NamesUrl,openBrowser);
        positions.Click+=async (_,_)=>{
            using var picker=new OpenFileDialog { Filter="Original GatherMate2 ZIPs|*.zip",Multiselect=true,RestoreDirectory=true };
            if (picker.ShowDialog(this)!=DialogResult.OK) return;
            try { RetailMaterials.ImportGathering(directory,picker.FileNames); DescribeNodes(); }
            catch(Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                await EmbeddedDialogs.NotifyAsync(this,"Select both original ZIPs together. Use GatherMate2 1.52.7 and GatherMate2 Data 42.0.");
            }
        };
        var open = new Button { AutoSize = true, Text = "Open selected map" };
        grid.CurrentCellChanged+=(_,_)=>open.Enabled=matchingClient && grid.CurrentRow?.DataBoundItem is RetailMaterials.Entry {MapId:not null};
        void RefreshResults()
        {
            var rows = entries.Where(e => string.Join(" ", e.Item, e.Zone, e.Location, e.Kind, e.Requirement)
                .Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.Item).ThenBy(e => e.Zone).ToList();
            grid.DataSource = rows;
            open.Enabled = matchingClient && grid.CurrentRow?.DataBoundItem is RetailMaterials.Entry {MapId:not null};
            note.Text = entries.Count == 0
                ? "Download MatFinder file 10215943 from CurseForge and import the original MatFinder-1.1.zip. No addon installation required."
                : $"{rows.Count} results · MatFinder / Wowhead · Retail 12.1.7 · December 2026. Exact build and sample sizes unknown.\nSome reports have no map. Verify vendor access, prices, stock and expansion skills. Percentages describe reported catches.";
            if (!matchingClient) note.Text+=" Map links require "+RetailAtlas.Client+".";
        }
        void OpenMap()
        {
            if (matchingClient && grid.CurrentRow?.DataBoundItem is RetailMaterials.Entry {MapId:{} map}) showMap(map);
        }
        source.Click += (_, _) => HelpLinks.Open(this, RetailMaterials.Source, openBrowser);
        import.Click += async (_, _) =>
        {
            using var picker = new OpenFileDialog { Filter = "MatFinder archive|*.zip", RestoreDirectory = true };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                RetailMaterials.Import(directory, picker.FileName);
                entries = RetailMaterials.Load(directory, atlas);
                RefreshResults();
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                await EmbeddedDialogs.NotifyAsync(this, "Cannot import. Check the original MatFinder ZIP (file 10215943) and the local reference folder.");
            }
        };
        open.Click += (_, _) => OpenMap();
        grid.CellDoubleClick += (_, _) => OpenMap();
        search.TextChanged += (_, _) => RefreshResults();
        buttons.Controls.AddRange([source, import, open, nodeSource, nameSource, positions]);
        Controls.AddRange([grid, search, note, status, buttons]);
        DescribeNodes();
        WowTheme.Apply(this);
        RefreshResults();
    }
}
