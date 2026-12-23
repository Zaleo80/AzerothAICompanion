using System.Drawing;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ItemTextLinksTests
{
    [Theory]
    [InlineData(11)]
    [InlineData(16)]
    public void EntireLinkRectanglesIncludingSpacesAndPaddingHoverAndClick(float size)
    {
        OnUiThread(() =>
        {
            var state = LinkState();
            using var font = QuestTypography.Body(size);
            using var form = new Form { ClientSize = new(750, 300), Opacity = 0, ShowInTaskbar = false };
            using var box = new RichTextBox { Dock = DockStyle.Fill, Font = font, ReadOnly = true, DetectUrls = false };
            form.Controls.Add(box); form.Show();
            Uri? opened = null;
            using var links = new ItemTextLinks(box, uri => opened = uri);
            box.Text = "Bring [Fixture Cloak].\nTurn in [Fixture Story].";
            links.Refresh(ItemCatalog.From(state, 1001), QuestCatalog.From(state, 1001));
            using var graphics = box.CreateGraphics();
            var height = (int)Math.Ceiling(font.GetHeight(graphics));
            foreach (var (start, length, id, quest) in new[] {
                (links.Mentions.Single().Start, links.Mentions.Single().Length, 950001, false),
                (links.QuestMentions.Single().Start, links.QuestMentions.Single().Length, 950101, true) })
            {
                var left = box.GetPositionFromCharIndex(start);
                var right = box.GetPositionFromCharIndex(start + length);
                var nextLine = box.GetFirstCharIndexFromLine(box.GetLineFromCharIndex(start) + 1);
                var visibleHeight = nextLine < 0 ? height : Math.Min(height, box.GetPositionFromCharIndex(nextLine).Y - left.Y);
                // Sample the entire visual box, including inter-letter gaps, spaces and vertical whitespace.
                for (var x = left.X; x < right.X; x += 2)
                for (var y = left.Y; y < left.Y + visibleHeight; y += 2)
                {
                    var point = new Point(x, y);
                    var actual = quest ? links.QuestAt(point)?.QuestId : links.ItemAt(point)?.ItemId;
                    Assert.True(actual == id, $"Expected {id}, got {actual}: point {point}, start {left}, end {right}, height {visibleHeight}, DPI {box.DeviceDpi}");
                }
                var padded = new Point(left.X - 2, left.Y + height / 2);
                typeof(Control).GetMethod("OnMouseMove", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(box,
                    [new MouseEventArgs(MouseButtons.None, 0, padded.X, padded.Y, 0)]);
                Assert.Equal(id, quest ? links.HoveredQuest?.QuestId : links.HoveredItem?.ItemId);
                Assert.True(links.ActivateAt(padded));
                Assert.Equal($"https://www.wowhead.com/forever/{(quest ? "quest" : "item")}={id}", opened!.AbsoluteUri);
            }
            Assert.False(links.ActivateAt(new(650, 200)));
        });
    }

    [Fact]
    public void WrappedLinkHitboxesFollowResizeAndScrollWithoutCoveringUnrelatedText()
    {
        OnUiThread(() =>
        {
            var state = LinkState();
            using var form = new Form { ClientSize = new(105, 160), Opacity = 0, ShowInTaskbar = false };
            using var box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false,
                Font = new Font("Segoe UI", 14), WordWrap = true, ScrollBars = RichTextBoxScrollBars.Vertical };
            form.Controls.Add(box); form.Show();
            using var links = new ItemTextLinks(box, _ => { });
            box.Text = "Turn in [Fixture Story].\n" + string.Concat(Enumerable.Repeat("Unrelated text.\n", 30)) + "Bring [Fixture Cloak].";
            links.Refresh(ItemCatalog.From(state, 1001), QuestCatalog.From(state, 1001));
            var quest = links.QuestMentions.Single();
            var first = box.GetPositionFromCharIndex(quest.Start);
            var last = box.GetPositionFromCharIndex(quest.Start + quest.Length - 1);
            Assert.True(last.Y > first.Y, $"Expected wrap: start {first}, end {last}, client {box.ClientSize}, font {box.Font}");
            Assert.Equal(950101, links.QuestAt(new(first.X + 1, first.Y + 8))?.QuestId);
            Assert.Equal(950101, links.QuestAt(new(last.X + 1, last.Y + 8))?.QuestId);
            var prefix = box.GetPositionFromCharIndex(0);
            Assert.Null(links.QuestAt(new(prefix.X + 5, prefix.Y + 8)));
            form.ClientSize = new(700, 130);
            Application.DoEvents();
            last = box.GetPositionFromCharIndex(quest.Start + quest.Length - 1);
            first = box.GetPositionFromCharIndex(quest.Start);
            Assert.Equal(first.Y, last.Y);
            Assert.Equal(950101, links.QuestAt(new(last.X + 1, last.Y + 8))?.QuestId);
            Assert.Null(links.QuestAt(new(10, last.Y + 40)));
            box.Select(box.TextLength, 0); box.ScrollToCaret(); Application.DoEvents();
            var item = links.Mentions.Single();
            var point = box.GetPositionFromCharIndex(item.Start + 3); point.Offset(1, 8);
            Assert.Equal(950001, links.ItemAt(point)?.ItemId);
            box.Select(0, 0); box.ScrollToCaret(); Application.DoEvents();
            Assert.Null(links.ItemAt(point));
            first = box.GetPositionFromCharIndex(quest.Start);
            Assert.Equal(950101, links.QuestAt(new(first.X + 1, first.Y + 8))?.QuestId);
        });
    }

    private static CharacterState LinkState() => new() { Sections = new()
    {
        ["equipment"] = new("available", 1000, JsonNode.Parse("""{"slots":[{"itemId":950001,"name":"Fixture Cloak","quality":3}]}""")!.AsObject()),
        ["quests"] = new("available", 1000, JsonNode.Parse("""{"active":[{"id":950101,"title":"Fixture Story","objectives":[]}]}""")!.AsObject())
    } };

    private static void OnUiThread(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }

    [Fact]
    public void NativeItemMentionsHoverAndOpenTheCorrectForeverPageWithoutBrowserOrProviderRequests()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var state = new CharacterState { Sections = new() { ["equipment"] = new("available", 1000, JsonNode.Parse("""
                    {"slots":[{"itemId":950001,"name":"Fixture Cloak","quality":3,"tooltip":[
                    {"left":"Back"},{"left":"36 Armor"},{"left":"+11 Agility"},{"left":"Equip: A fixture effect.","leftColor":{"r":0.12,"g":1.0,"b":0.0}}]}]}
                    """)!.AsObject()) } };
                using var form = new Form { ClientSize = new(500, 300), Opacity = 0, ShowInTaskbar = false };
                using var box = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false };
                form.Controls.Add(box); form.Show();
                Uri? opened = null; using var links = new ItemTextLinks(box, uri => opened = uri);
                MarkdownView.Set(box, "Bring **Fixture Cloak**.\nLeave other equipment in place.");
                links.Refresh(ItemCatalog.From(state, 1001));
                Assert.Single(links.Mentions); Assert.DoesNotContain("https", box.Text);
                var mention = links.Mentions.Single(); var point = box.GetPositionFromCharIndex(mention.Start + 4);
                point.Offset(1, 3);
                typeof(Control).GetMethod("OnMouseMove", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(box,
                    [new MouseEventArgs(MouseButtons.None, 0, point.X, point.Y, 0)]);
                Assert.Equal(950001, links.HoveredItem!.ItemId); Assert.Null(opened);
                Assert.True(links.ActivateAt(point)); Assert.Equal("https://www.wowhead.com/forever/item=950001", opened!.AbsoluteUri);
                Assert.False(links.ActivateAt(new(470, 260)));
                using var bitmap = new Bitmap(420, 360); using var graphics = Graphics.FromImage(bitmap);
                var size = links.TooltipSize(graphics, mention.Item);
                links.DrawTooltip(graphics, new Rectangle(Point.Empty, size), mention.Item);
                Assert.Equal(Color.FromArgb(9, 13, 32).ToArgb(), bitmap.GetPixel(size.Width - 10, size.Height - 10).ToArgb());
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                { Directory.CreateDirectory(output); using var preview = bitmap.Clone(new Rectangle(Point.Empty, size), bitmap.PixelFormat);
                    preview.Save(Path.Combine(output, "native-item-tooltip.png")); }
                MarkdownView.Set(box, "No item references here."); links.Refresh(ItemCatalog.Empty);
                Assert.Empty(links.Mentions); Assert.Null(links.HoveredItem);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); Assert.Null(failure);
    }
}
