using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed partial class MapForm
{
    private const string MapArtworkPreviewName = "MapArtworkPreview";
    private readonly MapVersionsButton mapVersions = new()
    {
        Name = "MapVersions", Anchor = AnchorStyles.Top | AnchorStyles.Right, Visible = false,
        AccessibleName = "Map version", AccessibleRole = AccessibleRole.ButtonDropDown
    };
    private readonly ContextMenuStrip mapVersionMenu = new()
    {
        Name = "MapVersionMenu", Renderer = new MapMenuRenderer(), BackColor = WowTheme.Surface
    };
    private IReadOnlyList<RetailAtlas.MapVersion> mapVersionChoices = [];
    private IReadOnlyList<RetailAtlas.PhaseArtwork> phaseArtworkChoices = [];
    private IReadOnlyList<RetailAtlas.MinimapSource> modelDetailChoices = [];
    private IReadOnlyList<RetailAtlas.MinimapSource> positionedMinimapChoices = [];
    private IReadOnlyList<RetailMapImage.ConditionalVersion> conditionalArtwork = [];
    private IReadOnlyList<RetailAtlas.InteriorArtwork> retailInteriorArtwork = [];
    private IReadOnlyList<(string Label, Func<Bitmap?> Open)> terrainDetails = [];
    private bool modelMinimapVersion;
    private bool terrainArtworkVersion;
    private IReadOnlyList<ForeverCaveArtwork.Chart> caveArtwork = [];
    private bool localDungeonArtwork;
    private ForeverDungeonArtwork.Diagram? dungeonDiagram;
    private bool showDungeonDiagram;
    private MapArtworkPreference? localArtwork;
    private bool triedLocalArtwork;
    private bool HasMapVersionChoices => mapVersionChoices.Count > 1 || phaseArtworkChoices.Count > 0 ||
        modelDetailChoices.Count > 0 || positionedMinimapChoices.Count > 0 || conditionalArtwork.Count > 0 ||
        caveArtwork.Count > 0 || retailInteriorArtwork.Count > 0 ||
        localDungeonArtwork || modelMinimapVersion || terrainArtworkVersion || terrainDetails.Count > 0;

    private void AttachMapVersions()
    {
        canvas.Controls.Add(mapVersions);
        void PlaceButton()
        {
            var scale = canvas.DeviceDpi / 96d;
            var size = (int)Math.Round(27 * scale);
            var inset = (int)Math.Round(6 * scale);
            mapVersions.SetBounds(Math.Max(inset, canvas.ClientSize.Width - size - inset), inset, size, size);
        }
        canvas.SizeChanged += (_, _) => PlaceButton();
        canvas.DpiChangedAfterParent += (_, _) => PlaceButton();
        PlaceButton();
        mapVersions.ContextMenuStrip = mapVersionMenu;
        mapVersions.Click += (_, _) => mapVersionMenu.Show(mapVersions,
            new Point(mapVersions.Width, mapVersions.Height), ToolStripDropDownDirection.BelowLeft);
        mapVersionMenu.Opening += (_, eventArgs) =>
        {
            foreach (var old in mapVersionMenu.Items.Cast<ToolStripItem>().ToArray())
                old.Dispose();
            if (maps.SelectedItem is not MapDefinition current || !HasMapVersionChoices)
            {
                eventArgs.Cancel = true;
                return;
            }

            var currentId = current.Id;
            foreach (var choice in mapVersionChoices)
            {
                var item = new ToolStripMenuItem(choice.Label.Replace("&", "&&", StringComparison.Ordinal))
                {
                    Checked = choice.MapId == currentId, ForeColor = WowTheme.Text
                };
                item.Click += (_, _) =>
                {
                    if (choice.MapId != currentId)
                        NavigateToMap(choice.MapId, showInstanceDetails: false);
                };
                mapVersionMenu.Items.Add(item);
            }
            if (phaseArtworkChoices.Count > 0)
                AddArtworkMenu(current, "Phase artwork", phaseArtworkChoices, choice => GameProduct.Retail(character)
                    ? RetailMapImage.AlternateBackground(RetailAtlas.For(character), current.Id, choice.ArtId) : null);
            foreach (var version in conditionalArtwork)
            {
                var item = new ToolStripMenuItem(version.Label.Replace("&", "&&", StringComparison.Ordinal))
                    { ForeColor = WowTheme.Text };
                item.Click += async (_, _) => await PreviewMapArtwork(current, version.Label,
                    () => RetailMapImage.ConditionalBackground(character, current, version));
                mapVersionMenu.Items.Add(item);
            }
            if (modelMinimapVersion)
            {
                const string label = "Client minimap (partial)";
                var item = new ToolStripMenuItem(label) { ForeColor = WowTheme.Text };
                item.Click += async (_, _) => await PreviewMapArtwork(current, label,
                    () => RetailMapImage.HasIllustrationMinimapVersion(character, current)
                        ? RetailMapImage.MinimapBackground(RetailAtlas.For(character), current) : null);
                mapVersionMenu.Items.Add(item);
            }
            if (terrainArtworkVersion)
            {
                var label = RetailAtlas.For(character).TerrainPreview(current.Id)?.Source is
                    { ExtendsPastTileGrid: true } or { ModelAssignmentIds: not null }
                    ? "Client minimap (partial)" : "Client terrain map";
                var item = new ToolStripMenuItem(label) { ForeColor = WowTheme.Text };
                item.Click += async (_, _) => await PreviewMapArtwork(current, label,
                    () => RetailMapImage.TerrainArtworkBackground(character, current));
                mapVersionMenu.Items.Add(item);
            }
            if (modelDetailChoices.Count > 0 || positionedMinimapChoices.Count > 0)
            {
                var details = AddArtworkMenu(current, "Minimap details", modelDetailChoices,
                    choice => RetailMapImage.ModelDetail(character, current, choice));
                for (var index = 0; index < positionedMinimapChoices.Count; index++)
                {
                    var choice = positionedMinimapChoices[index];
                    var label = choice.ModelPlacementId == 0 ? "Exterior terrain" : positionedMinimapChoices.Count == 1
                        ? "Floor artwork (partial)" : $"Floor artwork (partial) {index + 1}";
                    var item = new ToolStripMenuItem(label) { ForeColor = WowTheme.Text };
                    item.Click += async (_, _) => await PreviewMapArtwork(current, label,
                        () => RetailMapImage.ModelDetail(character, current, choice, positioned: true));
                    details.DropDownItems.Add(item);
                }
            }
            if (retailInteriorArtwork.Count > 0)
            {
                var interiors = new ToolStripMenuItem("Interior maps") { ForeColor = WowTheme.Text };
                var names = retailInteriorArtwork.ToLookup(interior => interior.Label, StringComparer.OrdinalIgnoreCase);
                foreach (var interior in retailInteriorArtwork)
                {
                    var label = names[interior.Label].Skip(1).Any()
                        ? $"{interior.Label} · Map {interior.MapId}" : interior.Label;
                    var item = new ToolStripMenuItem(label.Replace("&", "&&", StringComparison.Ordinal)) { ForeColor = WowTheme.Text };
                    item.Click += async (_, _) => await PreviewMapArtwork(current, label,
                        () => RetailMapImage.InteriorBackground(character, current, interior));
                    interiors.DropDownItems.Add(item);
                }
                mapVersionMenu.Items.Add(interiors);
            }
            if (terrainDetails.Count > 0)
            {
                var terrain = new ToolStripMenuItem("Terrain details") { ForeColor = WowTheme.Text };
                foreach (var (label, open) in terrainDetails)
                {
                    var item = new ToolStripMenuItem(label.Replace("&", "&&", StringComparison.Ordinal)) { ForeColor = WowTheme.Text };
                    item.Click += async (_, _) => await PreviewMapArtwork(current, label, open);
                    terrain.DropDownItems.Add(item);
                }
                mapVersionMenu.Items.Add(terrain);
            }
            foreach (var floorArtwork in caveArtwork.Where(view => view.ClientFloorArtwork))
            {
                const string label = "Client floor artwork";
                var item = new ToolStripMenuItem(label) { ForeColor = WowTheme.Text };
                item.Click += async (_, _) => await PreviewMapArtwork(current, label,
                    () => ForeverCaveArtwork.Open(character, current, floorArtwork));
                mapVersionMenu.Items.Add(item);
            }
            foreach (var kind in caveArtwork.Where(view => !view.ClientFloorArtwork)
                .GroupBy(cave => (cave.PlacedModelFloor > 0, cave.IsIllustration, cave.Fragment) switch
                {
                    (true, _, _) => "Interior floor plans",
                    (_, true, _) => "Cave maps",
                    (_, _, true) => "Interior fragments",
                    _ => "Cave and interior minimaps"
                }))
            {
                var artworkGroup = new ToolStripMenuItem(kind.Key) { ForeColor = WowTheme.Text };
                foreach (var named in kind.GroupBy(cave => cave.Name))
                {
                    var versions = named.ToArray();
                    for (var index = 0; index < versions.Length; index++)
                    {
                        var cave = versions[index];
                        var label = versions.Length == 1 ? cave.Name : $"{cave.Name} · {index + 1}";
                        var description = (cave.Fragment, cave.ModelLocal) switch
                        {
                            (true, true) => $"{label} · Interior fragment · Model orientation",
                            (false, true) => $"{label} · Model orientation",
                            (true, false) => $"{label} · Interior fragment",
                            _ => label
                        };
                        var item = new ToolStripMenuItem(label) { ForeColor = WowTheme.Text };
                        item.Click += async (_, _) => await PreviewMapArtwork(current, description,
                            () => ForeverCaveArtwork.Open(character, current, cave));
                        artworkGroup.DropDownItems.Add(item);
                    }
                }
                mapVersionMenu.Items.Add(artworkGroup);
            }
            if (localDungeonArtwork)
            {
                if (dungeonDiagram is { } diagram)
                {
                    AddDungeonArtworkVersion(current.Id, "Client minimap", false);
                    AddDungeonArtworkVersion(current.Id, diagram.Label, true);
                }
                var item = new ToolStripMenuItem("Open local dungeon diagram…") { ForeColor = WowTheme.Text };
                item.Click += async (_, _) => await SelectDungeonArtwork(current);
                mapVersionMenu.Items.Add(item);
            }
            eventArgs.Cancel = false;
        };
        closeTip.SetToolTip(mapVersions, "Choose map version");
    }

    private ToolStripMenuItem AddArtworkMenu<T>(MapDefinition map, string title, IReadOnlyList<T> choices, Func<T, Bitmap?> open)
    {
        if (mapVersionMenu.Items.Count > 0) mapVersionMenu.Items.Add(new ToolStripSeparator());
        var group = new ToolStripMenuItem(title) { ForeColor = WowTheme.Text };
        foreach (var (index, choice) in choices.Index())
        {
            var label = choices.Count == 1 ? "Preview" : $"View {index + 1} of {choices.Count}";
            var item = new ToolStripMenuItem(label) { ForeColor = WowTheme.Text, ImageScaling = ToolStripItemImageScaling.None };
            item.Click += async (_, _) => await PreviewMapArtwork(map, choices.Count == 1 ? title : $"{title} · {label}",
                () => open(choice));
            // These frames have no published names. Load a thumbnail only when the submenu opens.
            group.DropDownOpening += (_, _) =>
            {
                if (item.Image is not null) return;
                try
                {
                    using var image = open(choice);
                    if (image is null) return;
                    var height = LogicalToDeviceUnits(48);
                    var thumbnail = new Bitmap(image, height * image.Width / image.Height, height);
                    item.Image = thumbnail;
                    item.Disposed += (_, _) => thumbnail.Dispose();
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
                {
                    // The full preview reports unavailable artwork on selection.
                }
            };
            group.DropDownItems.Add(item);
        }
        mapVersionMenu.Items.Add(group);
        return group;
    }

    private void UpdateMapVersions(MapDefinition? map, RetailAtlas? retail)
    {
        mapVersionMenu.Close();
        this.Dialogs().FirstOrDefault(dialog => dialog.Name == MapArtworkPreviewName)?.Close();
        mapVersionChoices = map is not null ? retail?.Versions(map.Id) ?? [] : [];
        if (map is { Instance: null } && mapVersionChoices.Count == 0)
            mapVersionChoices = RetailMapImage.RelatedIllustratedVersions(character, map);
        phaseArtworkChoices = map is { Instance: null } && retail is not null
            ? RetailMapImage.AlternateArtwork(retail, map.Id) : [];
        modelDetailChoices = map is not null && retail is not null ? RetailMapImage.ModelDetails(character, map) : [];
        positionedMinimapChoices = map is not null && retail is not null
            ? RetailMapImage.ModelDetails(character, map, positioned: true) : [];
        conditionalArtwork = map is not null && retail is not null ? RetailMapImage.ConditionalArtwork(character, map) : [];
        modelMinimapVersion = map is not null && retail is not null && RetailMapImage.HasIllustrationMinimapVersion(character, map);
        terrainArtworkVersion = map is not null && retail is not null && !retail.IsGnomereganHeritageArtwork(map.Id) &&
            RetailMapImage.HasTerrainArtworkVersion(character, map);
        var foreverCharts = map is not null && retail is null ? ForeverCaveArtwork.Find(character, map) : [];
        caveArtwork = foreverCharts.Where(chart => !chart.TerrainMinimap).ToArray();
        var uiMapId = map?.Instance?.UiMapId ?? map?.Id;
        terrainDetails = map is null ? [] : retail is null
            ? foreverCharts.Where(chart => chart.TerrainMinimap)
                .Select(chart => (map.Instance is null ? chart.Name : "Client terrain overview",
                                  (Func<Bitmap?>)(() => ForeverCaveArtwork.Open(character, map, chart)))).ToArray()
            : RetailMapImage.TerrainDetails(character, map)
                .Where(detail => detail.Positioned || uiMapId is { } id && detail.IsParentMap(id) &&
                    detail.RelatedUiMapId != id && !mapVersionChoices.Any(version => version.MapId == detail.RelatedUiMapId))
                .Select(detail =>
                (detail.RelatedUiMapId is { } related && map.Instance?.UiMapId == related
                    ? $"{detail.Name} · Exterior" : detail.Name,
                 (Func<Bitmap?>)(() => RetailMapImage.TerrainDetailBackground(character, map, detail))))
                .Concat(RetailMapImage.ExteriorDetails(character, map).Select(exterior =>
                    ($"{exterior.Map.Name} · Exterior",
                     (Func<Bitmap?>)(() => RetailMapImage.ModelDetail(character, exterior.Map, exterior.Source, positioned: true)))))
                .ToArray();
        retailInteriorArtwork = map is not null && retail is not null ? RetailMapImage.InteriorArtwork(character, map) : [];
        localDungeonArtwork = map is not null && retail is null && ForeverDungeonArtwork.Supports(character, map);
        if (localDungeonArtwork && map is not null) RestoreLocalArtwork(map);
        mapVersions.AccessibleDescription = mapVersionChoices.FirstOrDefault(choice => choice.MapId == map?.Id)?.Label;
        mapVersions.Visible = HasMapVersionChoices;
    }

    private void AddDungeonArtworkVersion(int mapId, string label, bool showDiagram)
    {
        var item = new ToolStripMenuItem(label) { ForeColor = WowTheme.Text, Checked = showDungeonDiagram == showDiagram };
        item.Click += (_, _) =>
        {
            if (showDungeonDiagram == showDiagram) return;
            showDungeonDiagram = showDiagram;
            var saved = localArtwork is { MapId: var previousId } && previousId == mapId ? localArtwork : null;
            localArtwork = new(mapId, saved?.Path ?? "", showDiagram);
            ChangeMap();
            SavePreferences();
        };
        mapVersionMenu.Items.Add(item);
    }

    private async Task SelectDungeonArtwork(MapDefinition map)
    {
        using var picker = new OpenFileDialog
        {
            Title = "Open local dungeon artwork",
            Filter = "Add-on archive or Leatrix Maps atlas|*.zip;*.blp",
            CheckFileExists = true,
            RestoreDirectory = true,
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            LoadDungeonArtwork(map, picker.FileName);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            await EmbeddedDialogs.NotifyAsync(this,
                ForeverDungeonArtwork.ReviewedSources, map.Name);
        }
    }

    private void LoadDungeonArtwork(MapDefinition map, string path)
    {
        if ((maps.SelectedItem as MapDefinition)?.Id != map.Id ||
            ForeverDungeonArtwork.Open(character, map, path) is not { } diagram)
            return;
        dungeonDiagram?.Image.Dispose();
        dungeonDiagram = diagram;
        showDungeonDiagram = true;
        localArtwork = new(map.Id, path);
        triedLocalArtwork = true;
        ChangeMap();
        SavePreferences();
    }

    private void RestoreLocalArtwork(MapDefinition map)
    {
        if (triedLocalArtwork) return;
        triedLocalArtwork = true;
        var saved = localArtwork is { MapId: var id } && id == map.Id ? localArtwork : null;
        if (saved?.Path is { Length: > 0 } path && Path.IsPathFullyQualified(path))
            dungeonDiagram = ForeverDungeonArtwork.TryOpen(character, map, path);
        dungeonDiagram ??= ForeverDungeonArtwork.OpenInstalled(character, map, foreverArtworkDirectory?.Invoke());
        showDungeonDiagram = dungeonDiagram is not null && saved?.ShowIllustration != false;
    }

    private async Task PreviewMapArtwork(MapDefinition map, string label, Func<Bitmap?> openArtwork)
    {
        if ((maps.SelectedItem as MapDefinition)?.Id != map.Id) return;
        try
        {
            using var image = openArtwork();
            if (image is null) return;
            using var dialog = new Form { Name = MapArtworkPreviewName, Text = $"{map.Name} · {label}", ClientSize = new(760, 520) };
            dialog.Controls.Add(new PictureBox
            {
                Dock = DockStyle.Fill, Image = image, SizeMode = PictureBoxSizeMode.Zoom,
                AccessibleName = $"{map.Name} · {label}"
            });
            WowTheme.Apply(dialog);
            await dialog.ShowInsideAsync(this);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            await EmbeddedDialogs.NotifyAsync(this, "Map artwork is unavailable.", map.Name);
        }
    }
}

internal sealed class MapVersionsButton : WowSquareButton
{
    protected override void DrawGlyph(Graphics graphics, Rectangle bounds, float shift, Color color)
    {
        var state = graphics.Save();
        graphics.TranslateTransform(bounds.Left + shift, bounds.Top + shift);
        graphics.ScaleTransform(bounds.Width / 32f, bounds.Height / 32f);
        using var line = new Pen(color, 1.6f);
        graphics.DrawRectangle(line, 7, 8, 13, 10);
        graphics.DrawLines(line, [new Point(10, 21), new(10, 24), new(23, 24), new(23, 20)]);
        using var fill = new SolidBrush(color);
        graphics.FillPolygon(fill, [new Point(18, 14), new(27, 14), new(22, 19)]);
        graphics.Restore(state);
    }
}
