using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;

namespace AzerothAICompanion.Tests;

public sealed class QuestScrollBarTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ScrollbarReevaluatesOverflowWhenPreloadedHiddenContentIsRevealedAndResized(bool parchment)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new Form { ClientSize = new(410, 700), ShowInTaskbar = false, Opacity = 0 };
                RichTextBox text = parchment ? new QuestBriefingText() : new RichTextBox();
                text.ReadOnly = true;
                text.BorderStyle = BorderStyle.None;
                text.Font = new("Segoe UI", 11);
                var panel = new WowTextScrollPanel(text);
                using var tabs = new TabControl { Dock = DockStyle.Fill };
                var otherTab = new TabPage("Other");
                var readingTab = new TabPage("Reading");
                tabs.TabPages.Add(otherTab);
                tabs.TabPages.Add(readingTab);
                AddReadingSurface(readingTab, panel, parchment);
                form.Controls.Add(tabs);
                WowTheme.Apply(form);
                MarkdownView.Set(text, "# Briefing\n\n" + string.Join("\n", Enumerable.Range(1, 12).Select(i => $"Line {i}: details.")), questDialog: parchment);
                form.Show();
                tabs.SelectedTab = readingTab;
                Application.DoEvents();
                var bar = panel.Controls.OfType<QuestScrollBar>().Single();
                Assert.False(bar.Visible, "Preloaded content that fits must not retain an obsolete scrollbar from initial layout.");
                form.ClientSize = new(410, 170);
                Application.DoEvents();
                Assert.True(bar.Visible, "Shrinking the viewport must expose the scrollbar without replacing the text.");
                var point = text.PointToScreen(new Point(5, 5));
                SendMessage(text.Handle, 0x20A, (IntPtr)(-120 << 16), (IntPtr)((point.Y << 16) | (point.X & 0xffff)));
                Application.DoEvents();
                Assert.True(text.GetCharIndexFromPosition(Point.Empty) > 0);
                tabs.SelectedTab = otherTab;
                form.ClientSize = new(410, 700);
                tabs.SelectedTab = readingTab;
                Application.DoEvents();
                Assert.False(bar.Visible, "Growing a hidden viewport must remove the scrollbar when the content fits.");
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        Assert.Null(failure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WheelMessagesOverTextScrollWithoutMovingComposerFocus(bool parchment)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new Form { ClientSize = new(410, 500), ShowInTaskbar = false, Opacity = 0 };
                RichTextBox text = parchment ? new QuestBriefingText() : new RichTextBox();
                text.ReadOnly = true;
                text.TabStop = !parchment;
                text.BorderStyle = BorderStyle.None;
                text.Font = new("Segoe UI", 11);
                var panel = new WowTextScrollPanel(text);
                var composer = new TextBox { Dock = DockStyle.Bottom };
                AddReadingSurface(form, panel, parchment);
                form.Controls.Add(composer);
                WowTheme.Apply(form);
                form.Show();
                text.Text = string.Join("\n", Enumerable.Range(1, 160).Select(i => $"Line {i}: quest details."));
                Application.DoEvents();
                composer.Focus();
                var bar = panel.Controls.OfType<QuestScrollBar>().Single();
                var bubbled = 0;
                form.MouseWheel += (_, _) => bubbled++;
                void Wheel(Control target, int delta)
                {
                    var point = target.PointToScreen(new Point(5, 5));
                    SendMessage(target.Handle, 0x20A, (IntPtr)(delta << 16),
                        (IntPtr)((point.Y << 16) | (point.X & 0xffff))); // WM_MOUSEWHEEL
                }
                Wheel(text, -60);
                Assert.Equal(0, text.GetCharIndexFromPosition(Point.Empty));
                Wheel(text, -60);
                Assert.True(text.GetCharIndexFromPosition(Point.Empty) > 0);
                if (SystemInformation.MouseWheelScrollLines > 0)
                    Assert.Equal(SystemInformation.MouseWheelScrollLines,
                        text.GetLineFromCharIndex(text.GetCharIndexFromPosition(Point.Empty)));
                Wheel(text, 120);
                Assert.Equal(0, text.GetCharIndexFromPosition(Point.Empty));
                Wheel(bar, -120);
                Assert.True(text.GetCharIndexFromPosition(Point.Empty) > 0);
                Assert.Same(composer, form.ActiveControl);
                Assert.Equal(0, bubbled);
                text.Text = "A short briefing.";
                Application.DoEvents();
                Wheel(text, -120);
                Assert.Equal(0, text.GetCharIndexFromPosition(Point.Empty));
                Assert.False(bar.Visible);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        Assert.Null(failure);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ThemedScrollbarTracksNativeScrollingDraggingResizingAndContentReplacement(bool parchment)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new Form { ClientSize = new(410, 500), ShowInTaskbar = false, Opacity = 0 };
                RichTextBox text = parchment ? new QuestBriefingText() : new RichTextBox();
                text.ReadOnly = true;
                text.Font = new("Segoe UI", 11);
                text.BorderStyle = BorderStyle.None;
                var panel = new WowTextScrollPanel(text);
                AddReadingSurface(form, panel, parchment);
                WowTheme.Apply(form);
                form.Show();
                text.Text = string.Join("\n", Enumerable.Range(1, 160).Select(i => $"Line {i}: readable quest details."));
                Application.DoEvents();
                var bar = panel.Controls.OfType<QuestScrollBar>().Single();
                Assert.Equal(RichTextBoxScrollBars.None, text.ScrollBars);
                Assert.Equal(AccessibleRole.ScrollBar, bar.AccessibleRole);
                Assert.True(bar.Visible);
                Assert.False(bar.TabStop);

                void Mouse(string method, MouseButtons button, int y, int delta = 0) =>
                    typeof(QuestScrollBar).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!
                        .Invoke(bar, [new MouseEventArgs(button, 1, bar.Width / 2, y, delta)]);
                Rectangle Thumb()
                {
                    using var bitmap = new Bitmap(bar.Width, bar.Height);
                    bar.DrawToBitmap(bitmap, bar.ClientRectangle);
                    return (Rectangle)typeof(QuestScrollBar).GetField("thumb", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(bar)!;
                }
                void Click(int y)
                {
                    Mouse("OnMouseDown", MouseButtons.Left, y);
                    Mouse("OnMouseUp", MouseButtons.Left, y);
                }
                Assert.Equal(0, text.GetCharIndexFromPosition(Point.Empty));
                Click(bar.Height - 5);
                Assert.True(text.GetCharIndexFromPosition(Point.Empty) > 0);
                var afterArrow = text.GetCharIndexFromPosition(Point.Empty);
                Mouse("OnMouseWheel", MouseButtons.None, bar.Height / 2, -120);
                Assert.True(text.GetCharIndexFromPosition(Point.Empty) > afterArrow);
                var afterWheel = text.GetCharIndexFromPosition(Point.Empty);
                Click(bar.Height / 2);
                Assert.True(text.GetCharIndexFromPosition(Point.Empty) > afterWheel);
                var thumb = Thumb();
                Mouse("OnMouseDown", MouseButtons.Left, thumb.Top + thumb.Height / 2);
                Mouse("OnMouseMove", MouseButtons.Left, bar.Height - bar.Width);
                Mouse("OnMouseUp", MouseButtons.Left, bar.Height - bar.Width);
                Assert.True(text.GetCharIndexFromPosition(Point.Empty) > text.TextLength / 2);
                Assert.Contains("Line 160", text.Text[text.GetCharIndexFromPosition(new(0, text.ClientSize.Height - 1))..]);
                thumb = Thumb();
                Mouse("OnMouseDown", MouseButtons.Left, thumb.Top + thumb.Height / 2);
                Mouse("OnMouseMove", MouseButtons.Left, bar.Width);
                Mouse("OnMouseUp", MouseButtons.Left, bar.Width);
                Assert.Equal(0, text.GetCharIndexFromPosition(Point.Empty));

                form.ClientSize = new(300, 350);
                Application.DoEvents();
                Assert.Equal(panel.ClientSize.Height, text.Height);
                text.Text = "A short briefing.";
                Application.DoEvents();
                Click(bar.Height - 5);
                Assert.Equal(0, text.GetCharIndexFromPosition(Point.Empty));
                Assert.Equal(0, Thumb().Height);
                Assert.False(bar.Visible);
                Assert.Equal(panel.ClientSize.Width, text.Width);
                text.Text = string.Join("\n", Enumerable.Repeat("More quest details.", 100));
                Application.DoEvents();
                Assert.True(bar.Visible);
                Assert.Equal(panel.ClientSize.Width - bar.Width, text.Width);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        Assert.Null(failure);
    }

    private static void AddReadingSurface(Control owner, WowTextScrollPanel panel, bool parchment)
    {
        if (parchment)
        {
            var page = new QuestBriefingPage { Dock = DockStyle.Fill, Padding = new Padding(22, 20, 18, 18) };
            page.Controls.Add(panel);
            owner.Controls.Add(page);
        }
        else owner.Controls.Add(panel);
    }
}
