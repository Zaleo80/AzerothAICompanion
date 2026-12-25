using System.Drawing.Drawing2D;

namespace AzerothAICompanion.Bridge;

internal sealed partial class MapCanvas
{
    private const string NoMapOpen = "No map open";
    private const string MapArtworkUnavailable = "Map artwork unavailable";

    private void DrawPlaceholder(Graphics graphics)
    {
        if (Width < 2 || Height < 2) return;

        var scale = DeviceDpi / 96f;
        var hasMap = Tag is int;
        var centerX = Width / 2f;
        var centerY = Height / 2f;
        var radius = Math.Min(92 * scale, Math.Min(Width, Height) * .23f);
        var compassY = hasMap ? centerY : centerY - radius * .40f;
        var night = Color.FromArgb(22, 23, 24);
        using var glowShape = new GraphicsPath();
        glowShape.AddEllipse(-Width * .25f, compassY - Height * .72f, Width * 1.5f, Height * 1.44f);
        using var glow = new PathGradientBrush(glowShape)
        {
            CenterColor = Color.FromArgb(60, 49, 37),
            SurroundColors = [night]
        };
        using var ground = new SolidBrush(night);
        graphics.FillRectangle(ground, ClientRectangle);
        graphics.FillPath(glow, glowShape);

        var inset = Math.Min(14 * scale, Math.Min(Width, Height) * .08f);
        var border = new RectangleF(inset, inset, Width - 2 * inset - 1, Height - 2 * inset - 1);
        using var bronze = new Pen(Color.FromArgb(82, WowTheme.Gold), scale);
        using var gold = new Pen(Color.FromArgb(154, WowTheme.Gold), scale);
        graphics.DrawRectangle(bronze, border);
        var corner = Math.Min(24 * scale, Math.Min(border.Width, border.Height) / 3);
        foreach (var (x, y, dx, dy) in new (float X, float Y, int Dx, int Dy)[]
        {
            (border.Left, border.Top, 1, 1), (border.Right, border.Top, -1, 1),
            (border.Left, border.Bottom, 1, -1), (border.Right, border.Bottom, -1, -1)
        })
        {
            graphics.DrawLines(gold, [new PointF(x + dx * corner, y), new PointF(x, y), new PointF(x, y + dy * corner)]);
        }

        DrawCompass(graphics, new(centerX, compassY), radius, hasMap);

        var title = hasMap ? MapArtworkUnavailable : NoMapOpen;
        var titleY = hasMap ? inset + 12 * scale : compassY + radius + 16 * scale;
        using var heading = QuestTypography.Heading(hasMap ? 11 : 18);
        using var body = QuestTypography.Body(11);
        using var titleInk = new SolidBrush(WowTheme.Text);
        using var bodyInk = new SolidBrush(WowTheme.Gold);
        using var centered = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap };
        var textWidth = border.Width - 2 * inset;
        var lineHeight = heading.GetHeight(graphics);
        if (textWidth <= 0 || titleY + lineHeight > border.Bottom) return;
        graphics.DrawString(title, heading, titleInk, new RectangleF(centerX - textWidth / 2, titleY, textWidth, lineHeight + 2), centered);
        var hintY = titleY + lineHeight + 7 * scale;
        const string hint = "Choose a character or search for a place.";
        if (!hasMap && hintY + body.GetHeight(graphics) <= border.Bottom)
        {
            centered.FormatFlags = 0;
            graphics.DrawString(hint, body, bodyInk,
                RectangleF.FromLTRB(centerX - textWidth / 2, hintY, centerX + textWidth / 2, border.Bottom), centered);
        }
    }

    private static void DrawCompass(Graphics graphics, PointF center, float radius, bool watermark)
    {
        var state = graphics.Save();
        graphics.TranslateTransform(center.X, center.Y);
        graphics.ScaleTransform(radius / 100, radius / 100);
        using var fine = new Pen(Color.FromArgb(watermark ? 22 : 88, WowTheme.Gold), 1.15f);
        using var rim = new Pen(Color.FromArgb(watermark ? 34 : 174, WowTheme.Gold), 1.6f);
        using var bright = new SolidBrush(Color.FromArgb(watermark ? 32 : 220, WowTheme.Gold));
        using var shade = new SolidBrush(Color.FromArgb(watermark ? 25 : 180, 129, 90, 45));
        graphics.DrawEllipse(fine, -98, -98, 196, 196);
        graphics.DrawEllipse(rim, -78, -78, 156, 156);
        graphics.DrawEllipse(fine, -70, -70, 140, 140);
        for (var tick = 0; tick < 32; tick++)
        {
            var angle = tick * Math.Tau / 32;
            var x = (float)Math.Sin(angle);
            var y = (float)Math.Cos(angle);
            var inner = tick % 4 == 0 ? 83 : 89;
            graphics.DrawLine(tick % 4 == 0 ? rim : fine, x * inner, y * inner, x * 93, y * 93);
        }
        graphics.RotateTransform(45);
        for (var point = 0; point < 8; point++)
        {
            graphics.RotateTransform(45);
            var tip = point % 2 == 0 ? -74 : -44;
            graphics.FillPolygon(bright, [new PointF(0, tip), new PointF(0, 0), new PointF(-10, -11)]);
            graphics.FillPolygon(shade, [new PointF(0, tip), new PointF(10, -11), new PointF(0, 0)]);
        }
        graphics.FillEllipse(bright, -6, -6, 12, 12);
        graphics.Restore(state);
    }
}
