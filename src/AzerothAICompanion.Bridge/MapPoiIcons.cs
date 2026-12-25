using System.Drawing.Drawing2D;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal enum MapPoiSymbol { Quest, TurnIn, Objective, Skull, Gryphon, Ore, Herb, Hearthstone, Mailbox, Coins, Book, Portal, DungeonEntrance, Boat, Zeppelin, Tram, Tower, Pin, UnlearnedGryphon, UnknownGryphon }

/// <summary>Original native vector artwork, scaled with the map control's DPI. No game textures or font glyph dependencies.</summary>
internal static class MapPoiIcons
{
    internal static MapPoiSymbol SymbolFor(MapPoi pin, QuestAssessment? quest = null) => pin.DisplayCategory switch
    {
        "Quest" when pin.QuestPhase == "TurnIn" => MapPoiSymbol.TurnIn,
        "Quest" when pin.QuestStart || pin.QuestPhase == "Pickup" => MapPoiSymbol.Quest,
        "Quest" when pin.QuestPhase == "TurnIn" || quest?.ReadyToTurnIn == true => MapPoiSymbol.TurnIn,
        "Quest" when pin.ObjectiveKind == "Combat" || quest?.IsCombatObjective == true => MapPoiSymbol.Skull,
        "Quest" => MapPoiSymbol.Objective,
        "Enemy" or "Boss" => MapPoiSymbol.Skull,
        "Flight" when pin.FlightUndiscovered==true => MapPoiSymbol.UnlearnedGryphon,
        "Flight" when pin.FlightUndiscovered==false => MapPoiSymbol.Gryphon,
        "Flight" => MapPoiSymbol.UnknownGryphon,
        "Mining" => MapPoiSymbol.Ore,
        "Herbalism" => MapPoiSymbol.Herb,
        "Inn" => MapPoiSymbol.Hearthstone,
        "Mailbox" => MapPoiSymbol.Mailbox,
        "Vendor" => MapPoiSymbol.Coins,
        "Trainer" => MapPoiSymbol.Book,
        "Dungeon" or "Raid" => MapPoiSymbol.DungeonEntrance,
        "Portal" when InstanceGuideLinks.ForPoi(pin).Count>0 => MapPoiSymbol.DungeonEntrance,
        "Portal" => MapPoiSymbol.Portal,
        "Boat" => MapPoiSymbol.Boat,
        "Zeppelin" => MapPoiSymbol.Zeppelin,
        "Tram" => MapPoiSymbol.Tram,
        "Landmark" => MapPoiSymbol.Tower,
        _ => MapPoiSymbol.Pin
    };

    internal static string Label(MapPoiSymbol symbol) => symbol switch
    {
        MapPoiSymbol.Quest => "! Quest pickup / advised quest hub", MapPoiSymbol.TurnIn => "? Quest turn-in",
        MapPoiSymbol.Objective => "Target · Quest objective (combat unconfirmed)",
        MapPoiSymbol.Skull => "Skull · Kill / enemy destination", MapPoiSymbol.Gryphon => "Gryphon · Learned flight point",
        MapPoiSymbol.UnlearnedGryphon => "Gryphon with red ! · Flight point not yet learned",
        MapPoiSymbol.UnknownGryphon => "Gryphon with grey ? · Flight point learning status unknown",
        MapPoiSymbol.Ore => "Ore deposit · Mining", MapPoiSymbol.Herb => "Plant · Herbalism",
        MapPoiSymbol.Hearthstone => "Hearthstone · Inn", MapPoiSymbol.Mailbox => "Mailbox · Planned mail stop",
        MapPoiSymbol.Coins => "Coins · Vendor", MapPoiSymbol.Book => "Book · Trainer",
        MapPoiSymbol.Boat => "Boat · Planned boarding dock", MapPoiSymbol.Zeppelin => "Zeppelin · Planned boarding tower",
        MapPoiSymbol.Tram => "Tram · Free Ironforge–Stormwind crossing",
        MapPoiSymbol.Portal => "Arcane portal · Transport", MapPoiSymbol.DungeonEntrance => "Stone archway · Dungeon / raid entrance",
        MapPoiSymbol.Tower => "Tower · Landmark", _ => "Personal location"
    };

    internal static void Draw(Graphics graphics, MapPoiSymbol symbol, PointF center, float size, Color tint)
    {
        var saved = graphics.Save();
        try
        {
            graphics.TranslateTransform(center.X - size / 2, center.Y - size / 2);
            graphics.ScaleTransform(size / 32, size / 32);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var shadow = new SolidBrush(Color.FromArgb(115, 12, 9, 5));
            graphics.FillEllipse(shadow, 0, 2, 32, 30);
            using var glow = new SolidBrush(Color.FromArgb(65, tint));
            graphics.FillEllipse(glow, 1, 1, 30, 30);
            if (symbol is MapPoiSymbol.Herb or MapPoiSymbol.Skull or MapPoiSymbol.Objective)
            {
                // Keep gathering skill-up and quest difficulty colors clear around natural-colored artwork.
                using var status = new Pen(tint, 1.6f);
                graphics.DrawEllipse(status, 1, 1, 30, 30);
            }
            new Painter(graphics).Draw(symbol, tint);
        }
        finally { graphics.Restore(saved); }
    }

    private sealed class Painter(Graphics g)
    {
        private static readonly Color Edge = Color.FromArgb(30, 22, 13);
        private static readonly Color Gold = Color.FromArgb(242, 186, 55);
        private static readonly Color Ivory = Color.FromArgb(242, 231, 194);
        private static readonly Color Stone = Color.FromArgb(155, 157, 148);

        private void Fill(GraphicsPath path, Color color, bool outline = true)
        {
            using var brush = new LinearGradientBrush(new Rectangle(0, 0, 32, 33),
                ControlPaint.Light(color, .35f), ControlPaint.Dark(color, .22f), LinearGradientMode.Vertical);
            g.FillPath(brush, path);
            if (outline) { using var pen = new Pen(Edge, 1.8f) { LineJoin = LineJoin.Round }; g.DrawPath(pen, path); }
        }
        private void Polygon(Color color, params PointF[] points)
        { using var path = new GraphicsPath(); path.AddPolygon(points); Fill(path, color); }
        private void Ellipse(Color color, float x, float y, float w, float h, bool outline = true)
        { using var path = new GraphicsPath(); path.AddEllipse(x, y, w, h); Fill(path, color, outline); }
        private void Line(Color color, float width, params PointF[] points)
        {
            using var pen = new Pen(color, width) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, points);
        }
        internal void Draw(MapPoiSymbol symbol, Color tint)
        {
            switch (symbol)
            {
                case MapPoiSymbol.Quest:
                    Polygon(tint, new(11, 2), new(21, 2), new(19, 20), new(13, 20));
                    Line(ControlPaint.Light(tint), 1.4f, new(13, 4), new(14, 16));
                    Ellipse(tint, 12, 23, 8, 8); break;
                case MapPoiSymbol.TurnIn:
                    using (var hook = new GraphicsPath())
                    {
                        hook.AddBezier(8, 9, 8, -1, 25, -1, 25, 9);
                        hook.AddBezier(25, 9, 25, 15, 16, 15, 16, 20);
                        using var border = new Pen(Edge, 9) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        using var ink = new Pen(tint, 5.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        g.DrawPath(border, hook); g.DrawPath(ink, hook);
                    }
                    Ellipse(tint, 12, 24, 8, 7); break;
                case MapPoiSymbol.Objective:
                    Ellipse(tint, 5, 5, 22, 22);
                    Ellipse(Edge, 10, 10, 12, 12, false);
                    Ellipse(Ivory, 14, 14, 4, 4, false);
                    Line(tint, 2, new(16, 1), new(16, 7));
                    Line(tint, 2, new(16, 25), new(16, 31));
                    Line(tint, 2, new(1, 16), new(7, 16));
                    Line(tint, 2, new(25, 16), new(31, 16)); break;
                case MapPoiSymbol.Skull:
                    // Bone silhouette and hollow eyes remain readable at normal map size.
                    using (var skull = new GraphicsPath())
                    {
                        skull.AddBezier(6, 19, -2, 0, 33, -5, 27, 18);
                        skull.AddLines([new(27, 18), new(23, 22), new(22, 29), new(10, 29), new(9, 22), new(6, 19)]);
                        skull.CloseFigure(); Fill(skull, Ivory);
                    }
                    Ellipse(Edge, 7, 11, 8, 7, false); Ellipse(Edge, 18, 11, 8, 7, false);
                    Polygon(Edge, new(16, 18), new(13, 22), new(19, 22));
                    Line(Edge, 1.3f, new(13, 25), new(13, 28)); Line(Edge, 1.3f, new(17, 25), new(17, 29));
                    Line(Edge, 1.3f, new(20, 25), new(20, 28)); break;
                case MapPoiSymbol.Gryphon:
                case MapPoiSymbol.UnlearnedGryphon:
                case MapPoiSymbol.UnknownGryphon:
                    // Spread feathered wings, eagle head/beak and lion body.
                    Polygon(Ivory, new(14, 18), new(2, 4), new(2, 14), new(5, 13), new(5, 20), new(8, 18), new(10, 24), new(16, 23));
                    Polygon(Ivory, new(18, 18), new(30, 4), new(30, 14), new(27, 13), new(27, 20), new(24, 18), new(22, 24), new(16, 23));
                    Line(Color.FromArgb(143, 123, 85), 1, new(4, 10), new(12, 20));
                    Line(Color.FromArgb(143, 123, 85), 1, new(28, 10), new(20, 20));
                    Ellipse(Gold, 10, 17, 13, 11);
                    Polygon(Ivory, new(12, 19), new(12, 9), new(16, 5), new(23, 7), new(23, 12), new(18, 17), new(19, 22));
                    Polygon(Gold, new(22, 8), new(29, 11), new(22, 14));
                    Ellipse(Edge, 18, 8, 2.5f, 2.5f, false);
                    Line(Gold, 2, new(12, 26), new(9, 30), new(14, 30));
                    Line(Gold, 2, new(20, 26), new(23, 30), new(18, 30));
                    if(symbol is MapPoiSymbol.UnlearnedGryphon or MapPoiSymbol.UnknownGryphon)
                    {
                        Ellipse(symbol==MapPoiSymbol.UnlearnedGryphon?Color.FromArgb(188,37,29):Color.FromArgb(80,85,90),19,19,13,13);
                        if(symbol==MapPoiSymbol.UnlearnedGryphon)
                        {
                            Line(Color.White,2,new(25.5f,21.5f),new(25.5f,26));
                            Ellipse(Color.White,24.5f,28,2,2,false);
                        }
                        else
                        {
                            using var hook=new GraphicsPath();
                            hook.AddBezier(23,23,23,19.5f,29,20.5f,28,24);
                            hook.AddBezier(28,24,27.5f,25.5f,25.5f,25,25.5f,27);
                            using var ink=new Pen(Color.White,1.8f){StartCap=LineCap.Round,EndCap=LineCap.Round};g.DrawPath(ink,hook);
                            Ellipse(Color.White,24.5f,28.5f,2,2,false);
                        }
                    }
                    break;
                case MapPoiSymbol.Ore:
                    Polygon(Stone, new(1, 26), new(5, 17), new(13, 12), new(24, 14), new(31, 26), new(23, 30), new(8, 30));
                    Polygon(tint, new(5, 22), new(7, 11), new(13, 7), new(17, 16), new(14, 26));
                    Polygon(tint, new(15, 23), new(17, 6), new(24, 3), new(27, 17), new(23, 27));
                    Line(ControlPaint.Light(tint), 1.2f, new(19, 9), new(20, 20));
                    Polygon(ControlPaint.Dark(Stone), new(4, 26), new(12, 23), new(16, 30), new(8, 30)); break;
                case MapPoiSymbol.Herb:
                    Line(Edge, 5, new(16, 29), new(16, 6));
                    Line(Color.FromArgb(102, 161, 47), 2.5f, new(16, 29), new(16, 6));
                    Leaf(new(16, 21), new(1, 8), new(16, 12), Color.FromArgb(95, 164, 44));
                    Leaf(new(16, 16), new(30, 3), new(18, 6), Color.FromArgb(130, 188, 57));
                    Leaf(new(16, 27), new(30, 16), new(27, 27), Color.FromArgb(84, 150, 39));
                    Ellipse(tint, 12, 1, 7, 6); break;
                case MapPoiSymbol.Hearthstone:
                    using (var stone = new GraphicsPath())
                    {
                        stone.AddBezier(5, 7, 12, -1, 28, 1, 29, 12);
                        stone.AddBezier(29, 12, 34, 27, 24, 32, 11, 30);
                        stone.AddBezier(11, 30, 0, 29, -1, 16, 5, 7); stone.CloseFigure(); Fill(stone, Ivory);
                    }
                    using (var spiral = new GraphicsPath())
                    {
                        spiral.AddBezier(10, 24, 31, 24, 29, 6, 16, 7);
                        spiral.AddBezier(16, 7, 5, 7, 5, 20, 15, 20);
                        spiral.AddBezier(15, 20, 22, 20, 23, 12, 16, 12);
                        using var blue = new Pen(Color.FromArgb(44, 136, 209), 3.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                        g.DrawPath(blue, spiral);
                    }
                    break;
                case MapPoiSymbol.Mailbox:
                    Polygon(Color.FromArgb(123, 78, 36), new(14, 18), new(20, 18), new(20, 31), new(14, 31));
                    using (var box = new GraphicsPath())
                    {
                        box.AddBezier(3, 13, 3, 1, 22, 1, 22, 13);
                        box.AddLines([new(22, 13), new(29, 13), new(29, 24), new(3, 24), new(3, 13)]);
                        box.CloseFigure(); Fill(box, Color.FromArgb(88, 139, 175));
                    }
                    Polygon(Ivory, new(5, 15), new(20, 15), new(20, 23), new(5, 23));
                    Line(Color.FromArgb(139, 98, 55), 1, new(5, 15), new(12, 20), new(20, 15));
                    Line(Edge, 3, new(25, 16), new(25, 3));
                    Polygon(Color.FromArgb(213, 66, 44), new(25, 3), new(32, 3), new(32, 9), new(25, 9)); break;
                case MapPoiSymbol.Coins:
                    for (var i = 0; i < 3; i++)
                    { Ellipse(Gold, 2, 20 - i * 5, 18, 9); Line(Color.FromArgb(255, 224, 110), 1, new(5, 24 - i * 5), new(15, 24 - i * 5)); }
                    Ellipse(Gold, 17, 14, 13, 16); Ellipse(Color.FromArgb(189, 124, 20), 20, 17, 7, 10); break;
                case MapPoiSymbol.Book:
                    Polygon(Color.FromArgb(137, 65, 36), new(2, 7), new(16, 10), new(30, 7), new(30, 28), new(16, 31), new(2, 28));
                    Polygon(Ivory, new(4, 3), new(16, 6), new(28, 3), new(28, 25), new(16, 28), new(4, 25));
                    Line(Color.FromArgb(151, 109, 54), 1.5f, new(16, 7), new(16, 26));
                    for (var i = 0; i < 3; i++)
                    { Line(Color.FromArgb(151, 109, 54), 1, new(7, 10 + i * 5), new(12, 11 + i * 5)); Line(Color.FromArgb(151, 109, 54), 1, new(20, 11 + i * 5), new(25, 10 + i * 5)); }
                    break;
                case MapPoiSymbol.Portal:
                    Ellipse(Stone, 3, 1, 26, 30); Ellipse(Color.FromArgb(87, 44, 137), 8, 5, 16, 25);
                    using (var portal = new Pen(Color.FromArgb(201, 140, 249), 2)) g.DrawArc(portal, 11, 8, 10, 18, 60, 285);
                    Line(Edge, 1.5f, new(4, 14), new(8, 14)); Line(Edge, 1.5f, new(24, 14), new(28, 14));
                    Line(Edge, 1.5f, new(16, 2), new(16, 5)); break;
                case MapPoiSymbol.DungeonEntrance:
                    Polygon(Stone, new(2, 31), new(2, 12), new(7, 4), new(16, 1), new(25, 4), new(30, 12), new(30, 31));
                    Polygon(Edge, new(9, 31), new(9, 14), new(12, 9), new(20, 9), new(23, 14), new(23, 31));
                    Line(ControlPaint.Dark(Stone), 1.5f, new(3, 14), new(8, 15));
                    Line(ControlPaint.Dark(Stone), 1.5f, new(24, 15), new(29, 14));
                    Line(ControlPaint.Dark(Stone), 1.5f, new(4, 23), new(8, 23));
                    Line(ControlPaint.Dark(Stone), 1.5f, new(24, 23), new(28, 23));
                    Line(ControlPaint.Dark(Stone), 1.5f, new(16, 2), new(16, 7));
                    Ellipse(Color.OrangeRed, 3, 16, 4, 6, false); Ellipse(Color.OrangeRed, 25, 16, 4, 6, false);
                    Line(Stone, 2, new(8, 31), new(24, 31)); break;
                case MapPoiSymbol.Boat:
                    Line(Edge, 3, new(15, 2), new(15, 25));
                    Polygon(Ivory, new(13, 3), new(3, 20), new(13, 19));
                    Polygon(Ivory, new(17, 5), new(27, 19), new(17, 19));
                    Polygon(Color.FromArgb(158, 97, 41), new(1, 23), new(31, 23), new(25, 30), new(7, 30));
                    Line(Color.FromArgb(84, 181, 210), 1.5f, new(2, 31), new(9, 32), new(16, 31), new(23, 32), new(30, 31)); break;
                case MapPoiSymbol.Zeppelin:
                    Line(Edge, 2, new(9, 15), new(12, 26)); Line(Edge, 2, new(24, 15), new(21, 26));
                    Polygon(Color.FromArgb(140, 92, 45), new(10, 24), new(24, 24), new(21, 30), new(12, 30));
                    Polygon(Color.FromArgb(170, 77, 52), new(23, 7), new(31, 1), new(30, 21), new(23, 17));
                    Ellipse(Color.FromArgb(219, 178, 98), 1, 3, 29, 18);
                    Line(Color.FromArgb(137, 99, 51), 1, new(2, 12), new(28, 12));
                    using (var seam = new Pen(Color.FromArgb(137, 99, 51), 1)) g.DrawArc(seam, 7, 3, 16, 18, 85, 190);
                    break;
                case MapPoiSymbol.Tram:
                    Line(Stone, 2.5f, new(5, 31), new(11, 17));
                    Line(Stone, 2.5f, new(27, 31), new(21, 17));
                    Line(Gold, 2, new(8, 27), new(24, 27));
                    Polygon(Gold, new(7, 3), new(25, 3), new(28, 22), new(4, 22));
                    Polygon(Color.FromArgb(57, 108, 137), new(10, 6), new(22, 6), new(24, 15), new(8, 15));
                    Ellipse(Ivory, 8, 17, 5, 5); Ellipse(Ivory, 19, 17, 5, 5); break;
                case MapPoiSymbol.Tower:
                    Polygon(Stone, new(4, 3), new(10, 3), new(10, 8), new(14, 8), new(14, 3), new(19, 3), new(19, 8), new(23, 8), new(23, 3), new(28, 3), new(27, 13), new(24, 13), new(26, 30), new(6, 30), new(8, 13), new(5, 13));
                    Polygon(Edge, new(12, 30), new(12, 22), new(16, 18), new(20, 22), new(20, 30));
                    Line(ControlPaint.Light(Stone), 1, new(10, 15), new(22, 15)); break;
                default:
                    Polygon(tint, new(10, 16), new(22, 16), new(16, 31));
                    Ellipse(tint, 6, 1, 20, 21); Ellipse(Ivory, 12, 7, 8, 8); break;
            }
        }
        private void Leaf(PointF root, PointF tip, PointF outer, Color color)
        {
            using var leaf = new GraphicsPath();
            leaf.AddBezier(root, new(tip.X, root.Y), tip, tip);
            leaf.AddBezier(tip, outer, outer, root); leaf.CloseFigure(); Fill(leaf, color);
            Line(Color.FromArgb(180, 211, 102), 1, root, tip);
        }
    }
}
