using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed partial class MapForm
{
    internal Func<string, string, CancellationToken, Task<Receipt>>? SearchWithAi;
    private readonly Panel searchBar = new() { Dock = DockStyle.Right, Name = "MapSearchBar" };
    private readonly MapSearchInput query = new() { Name = "MapSearch", AccessibleName = "Search places",
        PlaceholderText = "Search places", AutoSize = false, MaxLength = 100, BorderStyle = BorderStyle.None };
    private readonly ListBox matches = new() { Name = "MapMatches", AccessibleName = "Place suggestions",
        Visible = false, IntegralHeight = false, BorderStyle = BorderStyle.FixedSingle, TabStop = false };
    private readonly System.Windows.Forms.Timer suggest = new() { Interval = 160 };
    private const string AiAction = "Search using AI";
    private int searchRevision;
    private bool selecting;
    private CancellationTokenSource? activeLookup;
    private readonly System.Windows.Forms.Timer searchAnimation = new() { Interval = 80 };
    private int searchAngle;

    private void DismissSearch()
    {
        suggest.Stop();
        query.SuggestName(null);
        matches.Hide();
        var pending = activeLookup;
        activeLookup = null;
        searchAnimation.Stop();
        searchBar.Invalidate();
        pending?.Cancel();
    }
    private string? searchSession;
    private (long Time, ushort Sequence)? atSelection;

    private void AttachSearch(Panel panel)
    {
        var font = new Font("Georgia", 10f);
        query.Font = matches.Font = font;
        searchBar.Padding = new Padding(4);
        panel.Controls.Add(matches);
        matches.SelectedIndexChanged += (_, _) =>
            query.SuggestName(matches.SelectedItem is Place { Fuzzy: false } place ? place.Name : null);
        searchAnimation.Tick += (_, _) =>
        {
            searchAngle = (searchAngle + 24) % 360;
            searchBar.Invalidate(new Rectangle(0, 0, searchBar.Height, searchBar.Height));
        };
        matches.BringToFront();
        matches.DrawMode = DrawMode.OwnerDrawFixed;
        matches.DrawItem += (_, e) =>
        {
            if (e.Index < 0 || e.Index >= matches.Items.Count) return;
            var selected = (e.State & DrawItemState.Selected) != 0;
            var item = matches.Items[e.Index];
            using var back = new SolidBrush(selected ? Color.FromArgb(95, 55, 22) : WowTheme.Surface);
            e.Graphics.FillRectangle(back, e.Bounds);
            var bounds = Rectangle.Inflate(e.Bounds, -7, 0);
            var color = selected || item as string == AiAction ? WowTheme.Gold : WowTheme.Text;
            if (item as string == AiAction)
            {
                float unit = e.Bounds.Height / 26f;
                void Star(float x, float y, float r)
                {
                    PointF Point(float dx, float dy) => new(bounds.Left + (x + dx * r) * unit, bounds.Top + (y + dy * r) * unit);
                    e.Graphics.FillPolygon(Brushes.Gold, new PointF[] { Point(0,-1), Point(.3f,-.3f), Point(1,0),
                        Point(.3f,.3f), Point(0,1), Point(-.3f,.3f), Point(-1,0), Point(-.3f,-.3f) });
                }
                Star(8, 15, 8);
                Star(17, 7, 4);
                bounds.X += (int)(26 * unit);
            }
            TextRenderer.DrawText(e.Graphics, item?.ToString(), matches.Font, bounds, color,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        var clear = new Label { Name = "ClearMapSearch", Font = font, Text = "×", UseMnemonic = false, AccessibleName = "Clear search", Dock = DockStyle.Right,
            TextAlign = ContentAlignment.MiddleCenter, Cursor = Cursors.Hand };
        searchBar.Controls.AddRange([query, clear]);
        searchBar.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var side = Math.Min(searchBar.Height, refreshRoute.Width) - 1;
            if (side < 12 || searchBar.Width < 12) return;
            var bounds = new Rectangle(0, (searchBar.Height - side) / 2, searchBar.Width - 1, side);
            var face = WowSquareButton.DrawFrame(g, bounds, true);
            using var background = new SolidBrush(query.BackColor);
            g.FillRectangle(background, face);
            using var border = new Pen(query.Focused ? WowTheme.Gold : Color.FromArgb(39, 25, 16));
            g.DrawRectangle(border, face);
            using var pen = new Pen(WowTheme.Gold, 1.6f);
            float unit = searchBar.Height / 26f;
            g.ScaleTransform(unit, unit);
            if (activeLookup != null)
            {
                pen.Color = WowTheme.Gold;
                pen.Width = 2.4f;
                g.DrawArc(pen, 6, 6, 14, 14, searchAngle, 265);
                return;
            }
            g.DrawEllipse(pen, 7, 7, 9, 9);
            g.DrawLine(pen, 15, 15, 20, 20);
        };
        void LayoutSearch()
        {
            var side = searchBar.Height;
            var inset = Math.Max(2, (side - 1) / 10) + 2;
            searchBar.Padding = new Padding(inset);
            clear.Width = Math.Max(0, side - inset);
            // The single-line edit anchors its caret at the top even with extra client height.
            var top = Math.Max(inset, (side - query.Font.Height + 1) / 2);
            query.SetBounds(side, top, Math.Max(1, searchBar.Width - 2 * side), Math.Max(1, side - top - inset));
            searchBar.Invalidate();
            if (activeLookup == null) matches.Hide();
        }
        searchBar.Resize += (_, _) => LayoutSearch();
        query.FontChanged += (_, _) => LayoutSearch();
        LayoutSearch();
        clear.Click += (_, _) => { ResetSearch(); query.Focus(); };
        query.GotFocus += (_, _) => { searchBar.Invalidate(); if (query.TextLength > 0 && activeLookup == null) suggest.Start(); };
        query.LostFocus += (_, _) => searchBar.Invalidate();
        Deactivate += (_, _) => DismissSearch();
        foreach (Control control in new Control[] { query, matches })
        {
            control.Leave += (_, _) =>
            {
                if (IsHandleCreated && !Disposing) BeginInvoke(() =>
                {
                    if (!IsDisposed && !query.Focused && !matches.Focused) DismissSearch();
                });
            };
            control.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Escape) { DismissSearch(); canvas.Focus(); }
                else if (e.KeyCode == Keys.Enter)
                {
                    if (suggest.Enabled) Suggest();
                    if (matches.Visible && !string.IsNullOrWhiteSpace(query.Text)) Choose(matches.SelectedItem);
                }
                else if (e.KeyCode is Keys.Up or Keys.Down)
                {
                    if (!matches.Visible || suggest.Enabled) Suggest();
                    if (matches.Items.Count > 0)
                        matches.SelectedIndex = Math.Clamp(matches.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1), 0, matches.Items.Count - 1);
                }
                else return;
                e.SuppressKeyPress = true;
            };
        }
        matches.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && matches.IndexFromPoint(e.Location) is int i && i >= 0)
                Choose(matches.Items[i]);
        };
        query.TextChanged += (_, _) =>
        {
            if (selecting) return;
            ClearSearchMarker();
            searchRevision++;
            DismissSearch();
            if (query.TextLength > 0) suggest.Start();
        };
        suggest.Tick += (_, _) => Suggest();
        Disposed += (_, _) => { suggest.Dispose(); searchAnimation.Dispose(); font.Dispose(); };
    }

    private void ResetSearch()
    {
        searchRevision++;
        DismissSearch();
        query.Clear();
        ClearSearchMarker();
    }

    private void ClearSearchMarker()
    {
        if (canvas.SearchPlace is null) return;
        closeTip.SetToolTip(query, null);
        atSelection = null;
        canvas.SearchPlace = null;
        canvas.Invalidate();
    }

    private (RetailAtlas Atlas, List<RetailMaterials.Entry> Entries, ILookup<int,MapPoi> Points, bool Supplement,
        RetailMaterials.AreaReports Reports)? materialIndex;

    private IEnumerable<MapPoi> MaterialPoints(int? mapId=null)
    {
        if (character==null || !GameProduct.Retail(character)) return [];
        var atlas=RetailAtlas.For(character);
        if (atlas.SourceClient!=SqliteKnowledgeStore.ClientKey(character)) return [];
        if (materialIndex?.Atlas!=atlas || materialIndex.Value.Supplement!=GameFiles.RetailArtwork)
        {
            var entries=RetailMaterials.Load(publicPoiDirectory,atlas);
            var reports=new RetailMaterials.AreaReports(entries);
            var gathered=RetailMaterials.Representatives(RetailMaterials.Gathering(publicPoiDirectory,atlas,reports));
            materialIndex=(atlas,entries,RetailMaterials.Candidates(entries,atlas).Concat(gathered).ToLookup(p=>p.MapId),GameFiles.RetailArtwork,reports);
        }
        var points=materialIndex.Value.Points;
        return mapId is {} map ? points[map] : points.SelectMany(g=>g);
    }

    private IEnumerable<Place> LocalPlaces()
    {
        var catalog = MapCatalog.For(character);
        var publicPoiCache = GameProduct.Retail(character) ? null : this.publicPoiCache;
        foreach (var map in catalog)
        {
            yield return new(map.Name, map.Id, map.Instance?.Kind ?? "Map");
            if (map.Instance is not { } instance) continue;
            if (instance.Floor == 1 && instance.Name != map.Name)
                yield return new(instance.Name, map.Id, instance.Kind);
        }
        foreach (var result in Place.Unplaced(catalog)) yield return result;
        var points = RetailAtlas.PreferObservedPoints(catalog.SelectMany(m => m.Points),snapshot.Points)
            .Where(p => publicPoiCache?.UpdatedMaps.Contains(p.MapId) != true ||
                !p.Source.StartsWith("Forever reference · Undying", StringComparison.Ordinal))
            .Concat(publicPoiCache?.Points ?? []).Concat(snapshot.Points)
            .Concat(GameProduct.Retail(character) ? RetailAtlas.For(character).ObservedFlightPoints(character, snapshot.Points) : FlightReferences.Catalogue.Flights.Where(f => f.MapId != null && f.X != null && f.Y != null && f.FlightMaster.Length > 0)
                .Select(f => new MapPoi(f.Id, f.MapId!.Value, f.Name, "Flight", f.X!.Value, f.Y!.Value,
                    "Flight catalogue", f.CoordinateSourceUrl ?? f.SourceUrl, Faction: f.Faction, ClassToken: f.ClassToken)));
        var now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        // Keep dates attached to their own evidence, even for equal-valued pins.
        var observed=new Dictionary<MapPoi,long>(ReferenceEqualityComparer.Instance);
        if (snapshot.PointsObservedAt is >0 and var at && at<=now)
            foreach (var pin in snapshot.Points) observed[pin]=at;
        if (character is not null)
        {
            var research=ResearchMapPins.SearchEvidence(character,now).ToArray();
            foreach (var entry in research) observed[entry.Location]=entry.ResearchedAt;
            points = points.Concat(research.Select(entry=>entry.Location))
                .Concat(GameProduct.Retail(character) ? [] : TransportMapReferences.CataloguePoints(character).ExceptBy(
                    publicPoiCache?.Points.Select(p => p.Id) ?? [], p => p.Id));
        }
        var locations=new List<Place>();
        foreach (var place in Place.Locations(points.Concat(MaterialPoints()), character,observed))
        {
            if (place.Sources.Any(p=>p.SourceUrl is RetailMaterials.Source or RetailMaterials.DataUrl)) locations.Add(place);
            yield return place;
        }
        foreach (var place in Place.Catches(FishingReferences.For(character))) yield return place;
        if (character is not null && GameProduct.Retail(character))
        {
            var atlas = RetailAtlas.For(character);
            if (atlas.SourceClient != SqliteKnowledgeStore.ClientKey(character)) yield break;
            foreach (var place in Place.FlightMaps(atlas,character,snapshot.Points)) yield return place;
            foreach (var place in Place.JournalEntries(atlas,character)) yield return place;
            foreach (var place in Place.Areas(atlas)) yield return place;
            if (materialIndex is {} index && index.Atlas==atlas)
                foreach (var zone in RetailMaterials.Zones(index.Entries,character,locations,index.Reports)) yield return zone;
        }
    }

    private void Suggest()
    {
        suggest.Stop();
        if (activeLookup != null || (!query.Focused && !matches.Focused) || string.IsNullOrWhiteSpace(query.Text)) return;
        var results = Place.Find(LocalPlaces(), query.Text);
        ShowChoices(results,
            character?.Preferences.LlmRequestsEnabled == true && SearchWithAi != null ? AiAction :
            results.Count == 0 ? "No local match · AI unavailable" : null);
    }

    private void ShowChoices(List<Place> results, string? action)
    {
        matches.ItemHeight = Math.Max(matches.Font.Height + 6, 26 * DeviceDpi / 96);
        query.SuggestName(null);
        matches.Items.Clear();
        foreach (var result in results) matches.Items.Add(result);
        if (action != null) matches.Items.Add(action);
        matches.SelectedIndex = results.Count > 0 ? 0 : -1;
        var anchor = matches.Parent!.PointToClient(searchBar.PointToScreen(new(searchBar.Width, searchBar.Height)));
        var width = Math.Min(anchor.X, Math.Max(searchBar.Width, 430 * DeviceDpi / 96));
        matches.SetBounds(anchor.X - width, anchor.Y, width, matches.ItemHeight * matches.Items.Count + 4);
        matches.BringToFront();
        matches.Show();
    }

    private async void Choose(object? item)
    {
        if (item is Place place)
        {
            if (place.LostOffer(snapshot,DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
            {
                matches.Hide();
                return;
            }
            searchRevision++;
            query.SuggestName(null);
            selecting = true;
            query.Text = place.Name;
            selecting = false;
            suggest.Stop();
            matches.Hide();
            if (place.Journal is {} entry)
            {
                ClearSearchMarker();
                await EmbeddedDialogs.NotifyAsync(this,
                    $"{entry.Name}\n{entry.Journal} · Retail Encounter Journal #{entry.JournalEncounterId}\n\n"+
                    $"No verified map or floor for this entry.\n{entry.SourceUrl}");
                return;
            }
            if (place.InstanceOnly)
            {
                ClearSearchMarker();
                NavigateToMap(place.MapId,showInstanceDetails:true);
                return;
            }
            NavigateToMap(place.MapId, showInstanceDetails: false);
            atSelection = lastVisualPosition is { } packet ? (packet.ObservedAt, packet.Sequence) : null;
            var sources = place.Sources.Select(p => p.SourceUrl ?? p.Source).Distinct().Take(3);
            if (place.AreaSource != null) sources = sources.Prepend(place.AreaSource);
            closeTip.SetToolTip(query, string.Join(Environment.NewLine, sources.Prepend(place.Detail)));
            canvas.SearchPlace = place;
            canvas.ResetZoom();
            if (place.Center is { } center)
            {
                if (Math.Max(place.Width, place.Height) < .35)
                    canvas.View.ZoomAt(2, canvas.Width / 2, canvas.Height / 2, canvas.Width, canvas.Height);
                canvas.View.Center(center);
            }
            canvas.Focus();
            return;
        }
        if (item as string != AiAction || activeLookup != null || SearchWithAi == null || character is not { } owner) return;
        ClearSearchMarker();
        var revision = searchRevision;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(publicPoiCancellation.Token);
        activeLookup = request;
        searchAnimation.Start();
        searchBar.Invalidate();
        query.Focus();
        suggest.Stop();
        ShowChoices([], "Searching with AI…   Esc to cancel");
        try
        {
            var receipt = await SearchWithAi(owner.CharacterId, query.Text.Trim(), request.Token);
            if (IsDisposed || request.IsCancellationRequested || revision != searchRevision ||
                (!query.Focused && !matches.Focused) || character?.CharacterId != owner.CharacterId) return;
            var hits = Place.Locations(receipt.MapPins ?? [], character).Take(8).ToList();
            if (hits.Count == 1) Choose(hits[0]);
            else ShowChoices(hits, hits.Count == 0 ? "No verified location found" : null);
        }
        catch (Exception error)
        {
            if (!IsDisposed && !request.IsCancellationRequested && revision == searchRevision && (query.Focused || matches.Focused))
                ShowChoices([], error is ProviderRejectedException ? error.Message : "AI search failed · Check ChatGPT status");
        }
        finally
        {
            if (!IsDisposed && activeLookup == request)
            {
                activeLookup = null;
                searchAnimation.Stop();
                searchBar.Invalidate();
            }
        }
    }

    private void CheckSearchArrival(VisualLocationPacket visual)
    {
        if ((visual.ObservedAt, visual.Sequence) == atSelection || canvas.SearchPlace is not { } place ||
            DateTimeOffset.UtcNow.ToUnixTimeSeconds() - visual.ObservedAt is < 0 or > 3) return;
        var mapId = visual.MapId;
        if (place.MapId >= 1_000_000_000)
        {
            var floor = InstanceMapCatalog.PlayerMap(character, maps.SelectedItem as MapDefinition, snapshot);
            if (floor?.Id != place.MapId || InstanceMapCatalog.VisiblePosition(snapshot, floor) is null) return;
            mapId = floor.Id;
        }
        if (place.Center is null ? mapId == place.MapId : place.Reached(mapId, new(visual.X, visual.Y)))
            ClearSearchMarker();
    }
}
