using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed record ExternalTextLink(int Start, int Length, string Title, Uri Url, bool Search = false, bool Heading = false, bool TextLabel = false);
internal sealed record InlineTextAction(int Start, int Length, string Title, string Key, Action Invoke, string? Description = null, MapPoiSymbol? RowIcon = null, bool TextLabel = false);

/// <summary>Native sourced-reference links and read-only tooltips. Hover is entirely local.</summary>
internal sealed class ItemTextLinks : IDisposable
{
    private readonly RichTextBox box;
    private readonly Action<Uri> open;
    internal MapNameLinks? MapLinks { get; set; }
    private List<InlineTextAction> mapActions = [];
    private readonly ToolTip tooltip = new() { OwnerDraw = true, InitialDelay = 300, ReshowDelay = 100,
        AutoPopDelay = 20000, ShowAlways = true, UseAnimation = false };
    private readonly Font titleFont = new("Segoe UI", 11, FontStyle.Bold);
    private readonly Font bodyFont = new("Segoe UI", 9.5f);
    private List<ItemMention> mentions = [];
    private List<QuestMention> questMentions = [];
    private List<DestinationMention> destinationMentions = [];
    private List<ExternalTextLink> externalLinks = [];
    private List<InlineTextAction> inlineActions = [];
    private sealed record HitRegion(Rectangle Text, Rectangle Target, HoverReference Reference);
    private readonly List<HitRegion> hitRegions = [];
    private readonly Dictionary<(int Start, int Length), float> lineHeights = [];
    private bool geometryDirty = true;
    private string? renderedText, fingerprint;
    private sealed record HoverReference(string Name, Uri? Url, int? Quality, List<ItemDetailLine> Details,
        string Provenance, long ObservedAt, string Status, long? ReferenceAt, DisplayItem? Item = null,
        DisplayQuest? Quest = null, DisplayDestination? Destination = null, ExternalTextLink? External = null,
        InlineTextAction? InlineAction = null)
    {
        internal MapPoiSymbol? RowIcon { get; init; }
        internal static HoverReference From(DisplayItem item) => new(item.Name, item.Url, item.Quality, item.Details,
            item.Provenance, item.ObservedAt, item.Status, item.ReferenceAt, Item: item);
        internal static HoverReference From(DisplayQuest quest) => new("[" + quest.Name + "]", quest.Url, 7, quest.Details,
            quest.Provenance, quest.ObservedAt, "quest", null, Quest: quest);
        internal static HoverReference From(DisplayDestination destination) => new("[" + destination.Name + "]", destination.Url,
            7, destination.Details, destination.Provenance, destination.ResearchedAt, "reference", null, Destination: destination);
        internal static HoverReference From(ExternalTextLink link) => new(link.Title, link.Url, 7,
            [new(link.Search ? "Search the web for more information." : "Open the reference page.")],
            link.Url.Host, 0, "reference", null, External: link);
        internal static HoverReference From(InlineTextAction action) => new(action.Title, null, 7,
            [new(action.Description ?? "Open Chat with this objective attached, then type your question.")], "", 0, "action", null, InlineAction: action);
    }
    private HoverReference? hovered;
    private Point pressed;
    private bool disposed;
    internal DisplayItem? HoveredItem => hovered?.Item;
    internal DisplayQuest? HoveredQuest => hovered?.Quest;
    internal DisplayDestination? HoveredDestination => hovered?.Destination;
    internal IReadOnlyList<ItemMention> Mentions => mentions;
    internal IReadOnlyList<QuestMention> QuestMentions => questMentions;
    internal IReadOnlyList<DestinationMention> DestinationMentions => destinationMentions;

    internal ItemTextLinks(RichTextBox box, Action<Uri>? open = null)
    {
        this.box = box;
        if (box is QuestBriefingText paper) paper.PaintChoices += PaintChoices;
        this.open = open ?? (url =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true }); }
            catch (Exception) { _ = EmbeddedDialogs.NotifyAsync(box.FindForm(), "The reference page could not be opened.", "Reference link"); }
        });
        box.MouseMove += Move; box.MouseLeave += Leave; box.MouseDown += Down; box.MouseUp += Up;
        box.VScroll += Scroll; box.HScroll += Scroll; box.TextChanged += TextChanged; box.Disposed += BoxDisposed;
        box.Resize += LayoutChanged; box.FontChanged += FontChanged; box.ContentsResized += ContentsResized;
        tooltip.Popup += (_, e) =>
        {
            if (hovered is null) { e.Cancel = true; return; }
            using var graphics = box.CreateGraphics(); e.ToolTipSize = TooltipSize(graphics, hovered);
        };
        tooltip.Draw += (_, e) => { if (hovered is { } item) DrawTooltip(e.Graphics, e.Bounds, item); };
    }
    internal void Refresh(ItemCatalog catalog, QuestCatalog? quests = null, DestinationCatalog? destinations = null,
        IReadOnlyList<ExternalTextLink>? links = null, IReadOnlyList<InlineTextAction>? actions = null)
    {
        quests ??= QuestCatalog.Empty;
        destinations ??= DestinationCatalog.Empty;
        links ??= [];
        actions ??= [];
        // Refresh callbacks even when only their captured objective metadata changed.
        var previousActions = inlineActions;
        inlineActions = actions.ToList();
        geometryDirty = true;
        var stamp = MapLinks?.Revision + "/" + catalog.Fingerprint + "/" + quests.Fingerprint + "/" + destinations.Fingerprint
            + "/" + System.Text.Json.JsonSerializer.Serialize(links)
            + "/" + System.Text.Json.JsonSerializer.Serialize(actions.Select(action => new { action.Start, action.Length, action.Title, action.Key, action.Description, action.RowIcon, action.TextLabel }));
        if (renderedText == box.Text && fingerprint == stamp) return;
        ClearHover();
        var start = box.SelectionStart; var length = box.SelectionLength;
        foreach (var old in mentions.Select(m => (m.Start, m.Length)).Concat(questMentions.Select(m => (m.Start, m.Length)))
            .Concat(destinationMentions.Select(m => (m.Start, m.Length))).Concat(externalLinks.Select(m => (m.Start, m.Length)))
            .Concat(previousActions.Select(m => (m.Start, m.Length))).Concat(mapActions.Select(m => (m.Start, m.Length))))
        {
            if (old.Start + old.Length > box.TextLength) continue;
            box.Select(old.Start, old.Length); box.SelectionColor = box.ForeColor;
            box.SelectionCharOffset = 0;
            using var previous = box.SelectionFont;
            if (previous is not null)
            {
                using var font = new Font(previous.FontFamily, previous.Size, previous.Style & ~FontStyle.Underline);
                box.SelectionFont = font;
            }
        }
        renderedText = box.Text; fingerprint = stamp;
        externalLinks = links.ToList();
        lineHeights.Clear(); geometryDirty = true;
        questMentions = quests.Mentions(box.Text, bracketedOnly: true);
        mentions = catalog.Mentions(box.Text);
        mentions.RemoveAll(m => questMentions.Any(q => q.Start < m.Start + m.Length && m.Start < q.Start + q.Length));
        destinationMentions = destinations.Mentions(box.Text, bracketedOnly: true);
        destinationMentions.RemoveAll(m => mentions.Select(i => (i.Start, i.Length)).Concat(questMentions.Select(q => (q.Start, q.Length)))
            .Any(other => other.Start < m.Start + m.Length && m.Start < other.Start + other.Length));
        if (box is ChatLogText chat)
        {
            mentions.RemoveAll(m => chat.IntersectsCode(m.Start, m.Length));
            questMentions.RemoveAll(m => chat.IntersectsCode(m.Start, m.Length));
            destinationMentions.RemoveAll(m => chat.IntersectsCode(m.Start, m.Length));
        }
        var occupied = mentions.Select(m => (m.Start, m.Length)).Concat(questMentions.Select(m => (m.Start, m.Length)))
            .Concat(destinationMentions.Select(m => (m.Start, m.Length))).Concat(externalLinks.Select(m => (m.Start, m.Length)))
            .Concat(inlineActions.Select(m => (m.Start, m.Length))).ToList();
        mapActions = MapLinks?.Find(box.Text).Where(m => !occupied.Any(o => o.Start < m.Start + m.Length && m.Start < o.Start + o.Length)
            && !(box is ChatLogText log && log.IntersectsCode(m.Start, m.Length))).ToList() ?? [];
        foreach (var mention in mentions)
        {
            box.Select(mention.Start, mention.Length);
            box.SelectionColor = box is ChatLogText ? mention.Item.Quality switch {
                0 => Color.FromArgb(165, 165, 165), 2 => Color.FromArgb(90, 220, 90), 3 => Color.FromArgb(100, 175, 255),
                4 => Color.FromArgb(200, 140, 255), 5 => Color.FromArgb(255, 165, 65), _ => Color.FromArgb(225, 225, 225) }
                : mention.Item.Quality switch {
                0 => Color.FromArgb(85, 85, 85), 2 => Color.FromArgb(20, 95, 25), 3 => Color.FromArgb(30, 65, 150),
                4 => Color.FromArgb(105, 45, 145), 5 => Color.FromArgb(155, 75, 0), _ => Color.FromArgb(35, 70, 120) };
            using var selected = box.SelectionFont;
            lineHeights[(mention.Start, mention.Length)] = (selected ?? box.Font).GetHeight(96f);
            if (selected is not null)
            {
                using var linkFont = new Font(selected.FontFamily, selected.Size, selected.Style | FontStyle.Underline);
                box.SelectionFont = linkFont;
            }
        }
        foreach (var mention in questMentions)
        {
            box.Select(mention.Start, mention.Length); box.SelectionColor = box is ChatLogText ? WowTheme.Gold : Color.FromArgb(115, 65, 20);
            using var selected = box.SelectionFont;
            lineHeights[(mention.Start, mention.Length)] = (selected ?? box.Font).GetHeight(96f);
            if (selected is not null)
            {
                using var font = new Font(selected.FontFamily, selected.Size, selected.Style | FontStyle.Underline);
                box.SelectionFont = font;
            }
        }
        foreach (var mention in destinationMentions.Select(m => (m.Start,m.Length)).Concat(mapActions.Select(m => (m.Start,m.Length))))
        {
            box.Select(mention.Start, mention.Length);
            box.SelectionColor = box is ChatLogText ? WowTheme.Gold : Color.FromArgb(115, 65, 20);
            using var selected = box.SelectionFont;
            lineHeights[(mention.Start, mention.Length)] = (selected ?? box.Font).GetHeight(96f);
            if (selected is not null)
            {
                using var font = new Font(selected.FontFamily, selected.Size, selected.Style | FontStyle.Underline);
                box.SelectionFont = font;
            }
        }
        using var actionFont = new Font("Segoe UI", box.Font.Size * .7f, FontStyle.Bold);
        using var dismissFont = new Font("Segoe UI", box.Font.Size * .85f, FontStyle.Underline);
        var actionCenter = IconCenter(NextStepInformation.AiIcon, actionFont);
        foreach (var link in externalLinks)
        {
            box.Select(link.Start, link.Length);
            if (link.TextLabel)
            {
                if (box is QuestBriefingText && IsStandalone(link.Start, link.Length))
                {
                    StyleChoice();
                    box.Select(link.Start + link.Length - NextStepInformation.Icon.Length, NextStepInformation.Icon.Length);
                    using var glyph = new Font("Segoe MDL2 Assets", box.Font.Size * .85f);
                    box.SelectionFont = glyph;
                    continue;
                }
                using var original = box.SelectionFont;
                using var labelFont = new Font((original ?? box.Font).FontFamily, (original ?? box.Font).Size, FontStyle.Underline);
                box.SelectionFont = labelFont; box.SelectionCharOffset = 0;
                box.SelectionColor = Color.FromArgb(35, 70, 120);
                lineHeights[(link.Start, link.Length)] = labelFont.GetHeight(96f);
                if (box.SelectedText.EndsWith(NextStepInformation.Icon, StringComparison.Ordinal))
                {
                    box.Select(link.Start + link.Length - NextStepInformation.Icon.Length, NextStepInformation.Icon.Length);
                    using var symbol = new Font("Segoe MDL2 Assets", labelFont.Size * .85f);
                    box.SelectionFont = symbol;
                }
                continue;
            }
            using var headingFont = link.Heading ? QuestTypography.Heading(18) : null;
            using var font = new Font("Segoe MDL2 Assets", link.Heading ? (headingFont ?? box.Font).Size * .8f : box.Font.Size * .85f, FontStyle.Regular);
            box.SelectionFont = font;
            // Symbol fonts and text fonts have different ink positions above their baseline.
            // Align visible centres in logical pixels, then apply the current display scale.
            var center = link.Heading ? IconCenter("H", headingFont ?? box.Font) : actionCenter;
            box.SelectionCharOffset = (int)Math.Round((IconCenter(box.SelectedText, font) - center) * box.DeviceDpi / 96f);
            box.SelectionColor = Color.FromArgb(155, 122, 77);
            lineHeights[(link.Start, link.Length)] = font.GetHeight(96f);
        }
        foreach (var action in inlineActions)
        {
            box.Select(action.Start, action.Length);
            if (action.RowIcon.HasValue)
            {
                StyleChoice(SessionChoiceIndent);
                continue;
            }
            if (action.TextLabel && box.SelectionFont is { } currentFont)
            {
                using (currentFont)
                using (var labelFont = new Font(currentFont, currentFont.Style | FontStyle.Underline))
                {
                    box.SelectionFont = labelFont;
                    box.SelectionColor = Color.FromArgb(92, 48, 12);
                    lineHeights[(action.Start, action.Length)] = labelFont.GetHeight(96f);
                }
                continue;
            }
            var isDismiss = action.Key.StartsWith("dismiss-session-menu:", StringComparison.Ordinal);
            var linkFont = isDismiss ? dismissFont : actionFont;
            box.SelectionFont = linkFont;
            box.SelectionCharOffset = 0;
            box.SelectionColor = isDismiss ? Color.FromArgb(92, 48, 12) : Color.FromArgb(155, 122, 77);
            lineHeights[(action.Start, action.Length)] = linkFont.GetHeight(96f);
        }
        box.Select(Math.Min(start, box.TextLength), Math.Min(length, Math.Max(0, box.TextLength - start)));
        if (box is QuestBriefingText) box.Parent?.Invalidate(box.Bounds, true);
    }
    private bool IsStandalone(int start, int length) => renderedText is { } text
        && (start == 0 || text[start - 1] == '\n') && (start + length == text.Length || text[start + length] == '\n');

    private int SessionChoiceIndent => box.Name == "QuestBriefing" ? (int)Math.Round(16 * box.DeviceDpi / 96f) : 0;

    private void StyleChoice(int indent = 0)
    {
        using var font = QuestTypography.Body(box.Font.Size + 1);
        box.SelectionFont = font;
        box.SelectionIndent = indent + (int)Math.Ceiling(font.GetHeight(box.DeviceDpi) * 1.25);
        box.SelectionCharOffset = 0;
        box.SelectionColor = Color.FromArgb(92, 48, 12);
    }

    // Paint behind transparent Rich Edit so native glyphs, selection and scrolling stay intact.
    private void PaintChoices(Graphics graphics)
    {
        if (!inlineActions.Any(a => a.RowIcon.HasValue) && !externalLinks.Any(l => l.TextLabel)) return;
        if (geometryDirty) RebuildGeometry();
        foreach (var region in hitRegions)
        {
            if (region.Reference.RowIcon is not { } icon) continue;
            var row = region.Text;
            // Refresh replaces callbacks, but the same visible choice remains hovered.
            if (hovered?.RowIcon == icon && (region.Reference.InlineAction is { } action
                ? action.Key == hovered.InlineAction?.Key : region.Reference.External == hovered.External))
            {
                using var glow = new System.Drawing.Drawing2D.LinearGradientBrush(row,
                    Color.FromArgb(230, 255, 222, 87), Color.FromArgb(20, 255, 237, 135), 0f);
                graphics.FillRectangle(glow, row);
                using var edge = new Pen(Color.FromArgb(200, 255, 247, 158));
                graphics.DrawLine(edge, row.Left, row.Top, row.Right, row.Top);
                graphics.DrawLine(edge, row.Left, row.Bottom - 1, row.Right, row.Bottom - 1);
            }
            var size = Math.Min(row.Height, box.Font.GetHeight(box.DeviceDpi) * 1.1f);
            MapPoiIcons.Draw(graphics, icon, new(row.Left + size / 2 + 1, row.Top + size / 2), size, WowTheme.Gold);
        }
    }
    private static float IconCenter(string text, Font font)
    {
        using var path = new System.Drawing.Drawing2D.GraphicsPath();
        using var format = StringFormat.GenericTypographic;
        var size = font.SizeInPoints * 96f / 72f;
        path.AddString(text, font.FontFamily, (int)font.Style, size, PointF.Empty, format);
        var bounds = path.GetBounds();
        var ascent = font.FontFamily.GetCellAscent(font.Style) * size / font.FontFamily.GetEmHeight(font.Style);
        return (bounds.Top + bounds.Bottom) / 2 - ascent;
    }
    private void RebuildGeometry()
    {
        hitRegions.Clear(); geometryDirty = false;
        if (!box.IsHandleCreated || box.TextLength == 0) return;
        var text = box.Text;
        var scale = box.DeviceDpi / 96f;
        var padding = Math.Max(2, (int)Math.Round(3 * scale));
        using var graphics = box.CreateGraphics();
        var ranges = mentions.Select(m => (m.Start, m.Length, Reference: HoverReference.From(m.Item)))
            .Concat(questMentions.Select(m => (m.Start, m.Length, Reference: HoverReference.From(m.Quest))))
            .Concat(destinationMentions.Select(m => (m.Start, m.Length, Reference: HoverReference.From(m.Destination))))
            .Concat(externalLinks.Select(m => (m.Start, m.Length, Reference: HoverReference.From(m))))
            .Concat(inlineActions.Concat(mapActions).Select(m => (m.Start, m.Length, Reference: HoverReference.From(m))));
        foreach (var range in ranges)
        {
            var icon = range.Reference.InlineAction?.RowIcon;
            if (box is QuestBriefingText && range.Reference.External is { TextLabel: true } && IsStandalone(range.Start, range.Length))
                icon = MapPoiSymbol.Book;
            if (icon.HasValue && range.Length > 0)
            {
                var top = box.GetPositionFromCharIndex(range.Start).Y;
                var last = range.Start + range.Length - 1;
                var next = box.GetFirstCharIndexFromLine(box.GetLineFromCharIndex(last) + 1);
                var bottom = next >= 0 ? box.GetPositionFromCharIndex(next).Y
                    : box.GetPositionFromCharIndex(last).Y + (int)Math.Ceiling(box.Font.GetHeight(box.DeviceDpi) * 1.1);
                var left = range.Reference.InlineAction is null ? 0 : SessionChoiceIndent;
                var row = Rectangle.FromLTRB(left, top, box.ClientSize.Width, bottom);
                if (row.IntersectsWith(box.ClientRectangle)) hitRegions.Add(new(row, row, range.Reference with { RowIcon = icon }));
                continue;
            }
            var height = (int)Math.Ceiling(Math.Max(lineHeights.GetValueOrDefault((range.Start, range.Length)),
                box.Font.GetHeight(96f)) * scale);
            Rectangle? segment = null;
            void AddSegment()
            {
                if (segment is not { } bounds) return;
                var target = bounds; target.Inflate(padding, padding);
                target = Rectangle.Intersect(target, box.ClientRectangle);
                if (target.Width > 0 && target.Height > 0) hitRegions.Add(new(bounds, target, range.Reference));
            }
            // Native caret positions give true rendered advances, including spaces and the brackets.
            // Keep wrapped lines separate so the empty remainder of a line never becomes a link.
            for (var index = range.Start; index < Math.Min(range.Start + range.Length, text.Length); index++)
            {
                if (text[index] is '\r' or '\n') continue;
                var position = box.GetPositionFromCharIndex(index);
                var next = box.GetPositionFromCharIndex(index + 1);
                var nextLine = box.GetFirstCharIndexFromLine(box.GetLineFromCharIndex(index) + 1);
                var lineHeight = nextLine >= 0 ? box.GetPositionFromCharIndex(nextLine).Y - position.Y : 0;
                var width = next.Y == position.Y && next.X > position.X ? next.X - position.X
                    : TextRenderer.MeasureText(graphics, text[index].ToString(), box.Font, Size.Empty,
                        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
                var character = new Rectangle(position.X, position.Y, Math.Max(1, width),
                    Math.Max(1, lineHeight > 0 ? lineHeight : height));
                if (segment is { } previous && previous.Y != position.Y) { AddSegment(); segment = null; }
                segment = segment is { } current ? Rectangle.Union(current, character) : character;
            }
            AddSegment();
        }
    }
    private HoverReference? At(Point point)
    {
        if (!box.ClientRectangle.Contains(point)) return null;
        if (geometryDirty) RebuildGeometry();
        static int Distance(Point p, Rectangle bounds)
        {
            var dx = Math.Max(bounds.Left - p.X, Math.Max(p.X - bounds.Right, 0));
            var dy = Math.Max(bounds.Top - p.Y, Math.Max(p.Y - bounds.Bottom, 0));
            return dx * dx + dy * dy;
        }
        // Where padding overlaps, prefer the actual text box and then the nearest visual line.
        return hitRegions.Where(r => r.Target.Contains(point)).OrderByDescending(r => r.Text.Contains(point))
            .ThenBy(r => Distance(point, r.Text))
            .ThenBy(r => Math.Abs(point.Y - (r.Text.Top + r.Text.Height / 2)))
            .ThenBy(r => Math.Abs(point.X - (r.Text.Left + r.Text.Width / 2))).FirstOrDefault()?.Reference;
    }
    internal DisplayItem? ItemAt(Point point) => At(point)?.Item;
    internal DisplayQuest? QuestAt(Point point) => At(point)?.Quest;
    internal DisplayDestination? DestinationAt(Point point) => At(point)?.Destination;
    internal bool ActivateAt(Point point)
    {
        if (At(point) is not { } item) return false;
        if (item.InlineAction is { } action) action.Invoke();
        else if (item.Destination is { } destination) OpenDestination(destination);
        else if (item.Url is { } url) open(url);
        return true;
    }
    private void OpenDestination(DisplayDestination destination)
    {
        if (Control.ModifierKeys.HasFlag(Keys.Control) || MapLinks?.Open(destination) != true) open(destination.Url);
    }
    internal bool ActivateSelection()
    {
        var action = inlineActions.Concat(mapActions).FirstOrDefault(action => box.SelectionStart >= action.Start && box.SelectionStart < action.Start + action.Length);
        if (action is not null) { action.Invoke(); return true; }
        var destination = destinationMentions.FirstOrDefault(m => box.SelectionStart >= m.Start && box.SelectionStart < m.Start + m.Length);
        if (destination is not null) { OpenDestination(destination.Destination); return true; }
        var link = externalLinks.FirstOrDefault(link => box.SelectionStart >= link.Start && box.SelectionStart < link.Start + link.Length);
        if (link is null) return false;
        open(link.Url); return true;
    }
    private void Move(object? sender, MouseEventArgs e)
    {
        var item = At(e.Location);
        box.Cursor = item is null ? Cursors.Arrow : Cursors.Hand;
        if (Equals(item, hovered)) return;
        var redraw = IsChoice(hovered) || IsChoice(item);
        hovered = item;
        if (redraw) box.Parent?.Invalidate(box.Bounds, true);
        if (IsChoice(item)) { tooltip.SetToolTip(box, ""); return; }
        tooltip.SetToolTip(box, item is null ? "" : item.Name + "\n" + string.Join("\n", Lines(item).Select(l => l.Text)));
    }
    private void Down(object? sender, MouseEventArgs e) => pressed = e.Location;
    private void Up(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && box.SelectionLength == 0 && Math.Abs(pressed.X - e.X) < 4 && Math.Abs(pressed.Y - e.Y) < 4)
            ActivateAt(e.Location);
    }
    private void Leave(object? sender, EventArgs e) => ClearHover();
    private void Scroll(object? sender, EventArgs e) { geometryDirty = true; ClearHover(); }
    private void LayoutChanged(object? sender, EventArgs e) { geometryDirty = true; ClearHover(); }
    private void FontChanged(object? sender, EventArgs e) { lineHeights.Clear(); LayoutChanged(sender, e); }
    private void ContentsResized(object? sender, ContentsResizedEventArgs e) => geometryDirty = true;
    private void TextChanged(object? sender, EventArgs e)
    {
        // Rich Edit also raises TextChanged for character formatting; retain hit targets in that case.
        geometryDirty = true;
        if (box.Text == renderedText) return;
        mentions = []; questMentions = []; destinationMentions = []; externalLinks = []; inlineActions = []; mapActions = []; hitRegions.Clear(); ClearHover();
    }
    private void BoxDisposed(object? sender, EventArgs e) => Dispose();
    private static bool IsChoice(HoverReference? item) => item?.RowIcon.HasValue == true;
    private void ClearHover()
    {
        if (IsChoice(hovered)) box.Parent?.Invalidate(box.Bounds, true);
        hovered = null; tooltip.Hide(box); tooltip.SetToolTip(box, ""); box.Cursor = Cursors.Arrow;
    }
    private List<ItemDetailLine> Lines(HoverReference item)
    {
        if (item.InlineAction is { } action) return [.. item.Details,
            new(action.Description is null ? "Click or press Enter to ask about this objective." : "Click or press Enter to activate.", "#FFD66B")];
        var lines = item.Details.Count > 0 ? item.Details.Take(30).ToList()
            : [new ItemDetailLine(item.Quest is null ? "Detailed item data is not available locally." : "Detailed quest data is not available locally.")];
        lines.Add(new("", "#999999"));
        lines.Add(new(item.Provenance + (item.Status == "stale" ? " · last observed" : ""), "#AAAABB"));
        if (item.ObservedAt > 0) lines.Add(new((item.Status == "reference" ? "Reference fetched: " : "Observed: ")
            + DateTimeOffset.FromUnixTimeSeconds(item.ObservedAt).ToLocalTime().ToString("g"), "#AAAABB"));
        if (item.Status != "reference" && item.ReferenceAt is > 0 and var fetched)
            lines.Add(new("Reference fetched: " + DateTimeOffset.FromUnixTimeSeconds(fetched).ToLocalTime().ToString("g"), "#AAAABB"));
        if (item.Destination is { } destination)
            lines.Add(new("Reference expires: " + DateTimeOffset.FromUnixTimeSeconds(destination.ExpiresAt).ToLocalTime().ToString("g"), "#AAAABB"));
        lines.Add(new(item.External is not null ? "Click or press Enter to " + (item.External.Search ? "search" : "open") + " · " + item.Url!.Host
            : item.Destination is not null && MapLinks is not null ? "Click for map if available · Ctrl+click for source"
            : item.Destination is not null ? "Click to open reference · " + item.Url!.Host
            : item.Quest is null ? "Click to open Wowhead" : "Click to open quest source · " + item.Url!.Host, "#FFD66B"));
        return lines;
    }
    internal Size TooltipSize(Graphics graphics, DisplayItem item)
        => TooltipSize(graphics, HoverReference.From(item));
    private Size TooltipSize(Graphics graphics, HoverReference item)
    {
        var height = TextRenderer.MeasureText(graphics, item.Name, titleFont, new Size(365, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 24;
        foreach (var line in Lines(item)) height += Math.Max(8, TextRenderer.MeasureText(graphics, line.Text, bodyFont,
            new Size(365, 0), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height);
        return new(395, Math.Min(650, height + 10));
    }
    internal void DrawTooltip(Graphics graphics, Rectangle bounds, DisplayItem item)
        => DrawTooltip(graphics, bounds, HoverReference.From(item));
    private void DrawTooltip(Graphics graphics, Rectangle bounds, HoverReference item)
    {
        using var paper = new SolidBrush(Color.FromArgb(9, 13, 32)); graphics.FillRectangle(paper, bounds);
        using var border = new Pen(Color.FromArgb(155, 145, 185));
        graphics.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
        var textBounds = new Rectangle(bounds.X + 12, bounds.Y + 10, bounds.Width - 24, bounds.Height - 20);
        var titleColor = item.Quality switch { 0 => Color.Gray, 2 => Color.FromArgb(30,255,0), 3 => Color.FromArgb(0,112,255),
            4 => Color.FromArgb(163,53,238), 5 => Color.FromArgb(255,128,0), 7 => Color.FromArgb(230,204,128), _ => Color.White };
        var flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
        var height = TextRenderer.MeasureText(graphics, item.Name, titleFont, new Size(textBounds.Width, 0), flags).Height;
        TextRenderer.DrawText(graphics, item.Name, titleFont, textBounds, titleColor, flags);
        textBounds.Y += height + 7;
        foreach (var line in Lines(item))
        {
            height = Math.Max(8, TextRenderer.MeasureText(graphics, line.Text, bodyFont, new Size(textBounds.Width, 0), flags).Height);
            if (textBounds.Y + height > bounds.Bottom - 6) break;
            var color = line.Color is { Length: 7 } hex && System.Text.RegularExpressions.Regex.IsMatch(hex, "^#[0-9A-Fa-f]{6}$")
                ? ColorTranslator.FromHtml(hex) : Color.FromArgb(235,235,240);
            TextRenderer.DrawText(graphics, line.Text, bodyFont, new Rectangle(textBounds.X, textBounds.Y, textBounds.Width, height), color, flags);
            textBounds.Y += height;
        }
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        if (box is QuestBriefingText paper) paper.PaintChoices -= PaintChoices;
        box.MouseMove -= Move; box.MouseLeave -= Leave; box.MouseDown -= Down; box.MouseUp -= Up;
        box.VScroll -= Scroll; box.HScroll -= Scroll; box.TextChanged -= TextChanged; box.Disposed -= BoxDisposed;
        box.Resize -= LayoutChanged; box.FontChanged -= FontChanged; box.ContentsResized -= ContentsResized;
        tooltip.Dispose(); titleFont.Dispose(); bodyFont.Dispose();
    }
}
