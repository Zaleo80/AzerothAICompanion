using System.Drawing.Drawing2D;

namespace AzerothAICompanion.Bridge;

// Keep native button semantics (focus, mnemonics and dialog results) under the metal frame.
internal sealed class QuestSetupButton : Button
{
    private bool hot, pressed;

    public QuestSetupButton()
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        DoubleBuffered = true;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = TextRenderer.MeasureText(Text, Font);
        return new(Math.Max(LogicalToDeviceUnits(80), text.Width + LogicalToDeviceUnits(32)),
            Math.Max(LogicalToDeviceUnits(42), Font.Height + LogicalToDeviceUnits(16)));
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hot = false; pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); pressed = e.Button == MouseButtons.Left; Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressed = false; Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Width < 12 || Height < 12) return;
        var g = e.Graphics;
        var primary = BackColor == WowTheme.Gold;
        var bounds = new Rectangle(0, 0, Width - 1, Height - 1);
        var face = WowSquareButton.DrawFrame(g, bounds, Enabled);
        var top = primary ? Color.FromArgb(255, 227, 151) : Color.FromArgb(102, 61, 43);
        var bottom = primary ? Color.FromArgb(179, 111, 32) : Color.FromArgb(44, 23, 18);
        if (!Enabled) { top = Color.FromArgb(68, 61, 53); bottom = WowTheme.Background; }
        else if (hot) { top = ControlPaint.Light(top); bottom = ControlPaint.Light(bottom, .12f); }
        using var fill = new LinearGradientBrush(face, top, bottom, pressed ? 270f : 90f);
        using var outline = new Pen(Color.FromArgb(45, 28, 12));
        using var glint = new Pen(Color.FromArgb(115, 255, 235, 166));
        g.FillRectangle(fill, face);
        g.DrawRectangle(outline, face);
        g.DrawLine(glint, face.Left + 1, face.Top + 1, face.Right - 1, face.Top + 1);
        if (pressed) face.Offset(0, 1);
        var ink = !Enabled ? Color.DarkGray : primary ? Color.FromArgb(49, 26, 6) : Color.FromArgb(255, 226, 160);
        TextRenderer.DrawText(g, Text, Font, face, ink,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(face, -3, -3), ink, BackColor);
    }
}

internal sealed class QuestSetupProgress : Control
{
    private static readonly string[] Titles = ["Welcome", "ChatGPT", "Addon", "Launch", "Character"];
    private int current;

    public QuestSetupProgress()
    {
        DoubleBuffered = ResizeRedraw = true;
        Font = QuestTypography.Body(11, FontStyle.Bold);
        AccessibleRole = AccessibleRole.ProgressBar;
        TabStop = false;
    }

    internal void SelectStage(int index)
    {
        current = index;
        AccessibleName = $"Step {index + 1} of {Titles.Length} · {Titles[index]}";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float slot = Width / (float)Titles.Length;
        float radius = LogicalToDeviceUnits(15);
        var y = radius + 4;
        using var track = new Pen(Color.FromArgb(113, 90, 53), 3);
        using var gold = new Pen(WowTheme.Gold, 2);
        using var tick = new Pen(Color.FromArgb(255, 224, 153), 2.5f);
        using var align = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawLine(track, slot / 2, y, Width - slot / 2, y);
        g.DrawLine(gold, slot / 2, y, slot * (current + .5f), y);
        for (var i = 0; i < Titles.Length; i++)
        {
            var x = slot * (i + .5f);
            var medallion = new RectangleF(x - radius, y - radius, radius * 2, radius * 2);
            var color = i == current ? Color.FromArgb(158, 47, 26) : i < current ? Color.FromArgb(41, 90, 64) : WowTheme.Surface;
            using var fill = new LinearGradientBrush(medallion, ControlPaint.Light(color, .12f), color, 90f);
            using var ink = new SolidBrush(i == current ? Color.FromArgb(255, 216, 129) : i < current ? WowTheme.Text : Color.FromArgb(188, 171, 146));
            g.FillEllipse(fill, medallion);
            g.DrawEllipse(i <= current ? gold : track, medallion);
            if (i == current) g.DrawEllipse(gold, RectangleF.Inflate(medallion, 3, 3));
            if (i < current)
                g.DrawLines(tick, new PointF[] { new(x - radius * .5f, y), new(x - radius * .13f, y + radius * .36f), new(x + radius * .5f, y - radius * .4f) });
            else g.DrawString((i + 1).ToString(), Font, ink, medallion, align);
            g.DrawString(Titles[i], Font, ink, new RectangleF(i * slot, y + radius + 4, slot, Height - y - radius - 4), align);
        }
    }
}
