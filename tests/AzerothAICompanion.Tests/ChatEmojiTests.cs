using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class ChatEmojiTests
{
    [Fact]
    public void AllUnicode17CatalogFormsHaveBundledPngArtworkAndWholeClusterMatching()
    {
        Assert.Equal(5225, ChatEmoji.Entries.Count);
        foreach (var entry in ChatEmoji.Entries)
        {
            Assert.Single(StringInfo.ParseCombiningCharacters(entry.Text));
            Assert.Contains("89504E470D0A1A0A", ChatEmoji.Picture(entry, 10));
        }
        Assert.False(ChatEmoji.TryGet("A", out _));
        Assert.False(ChatEmoji.TryGet("✏\uFE0E", out _));
        if (EngineFixture.Official)
        {
            Assert.Contains("Emoji 17.0", EngineFixture.Prompt("chat"));
            Assert.Contains("actual", EngineFixture.Prompt("chat"));
            Assert.Contains(":shortcodes:", EngineFixture.Prompt("chat"));
        }
    }

    [Fact]
    public void ColorPicturesPreserveUnicodeCopyAndSurroundingFormattingWithLiteralFallbacks()
    {
        Sta(() =>
        {
            using var log = Log();
            const string symbols = "🛡️ 👍🏽 🇳🇱 👩‍💻 👨‍👩‍👧‍👦 1️⃣ 🏳️‍🌈 🫪";
            MarkdownView.Set(log, "**Travel** " + symbols + "\nPlain ✏\uFE0E and `literal 🛡️` {text} \\ end.");
            Assert.Equal(8, log.EmojiCount);
            Assert.Equal("Travel " + symbols + "\nPlain ✏\uFE0E and literal 🛡️ {text} \\ end.", log.CopyText(0, log.TextLength));
            log.Select(0, 6); Assert.True(log.SelectionFont!.Bold);
            var literal = log.Text.LastIndexOf("literal", StringComparison.Ordinal);
            log.Select(literal, 1); Assert.Equal("Consolas", log.SelectionFont!.FontFamily.Name);
            var shield = log.Text.IndexOf("🛡️", StringComparison.Ordinal);
            Assert.Equal("🛡️", log.CopyText(shield + "🛡️".Length, 1));
            Assert.Contains("wzDescription", log.Rtf);
            Assert.Contains("shield", log.AccessibleDescription);
            Assert.True(log.ReadOnly);
            MarkdownView.Set(log, "Fresh message.");
            Assert.Equal(0, log.EmojiCount);
            Assert.DoesNotContain("shield", log.AccessibleDescription);
            Assert.Equal("Fresh message.", log.CopyText(0, log.TextLength));
            for (var attempt = 0; attempt < 20; attempt++)
            {
                log.Clear(); log.AppendMessageText(symbols);
                Assert.Equal(symbols, log.CopyText(0, log.TextLength));
            }
        });
    }

    [Fact]
    public void PencilTagsWrapAndActivateTheirOwnCallbacksViaNativeMouseAndKeyboard()
    {
        Sta(() =>
        {
            using var form = new Form { Opacity = 0, ShowInTaskbar = false, Size = new(420, 230) };
            using var log = Log(); log.Dock = DockStyle.Fill; form.Controls.Add(log); form.Show();
            MarkdownView.Append(log, "Follow the road. 🛡️ ");
            var first = log.TextLength; log.AppendMessageText(ChatLogText.DrawTag); var firstLength = log.TextLength - first;
            MarkdownView.Append(log, "\nAnother journey. ");
            var second = log.TextLength; log.AppendMessageText(ChatLogText.DrawTag); var secondLength = log.TextLength - second;
            var firstCalls = 0; var secondCalls = 0;
            log.SetMapActions([(first, firstLength, "First", true, () => firstCalls++),
                (second, secondLength, "Second", true, () => secondCalls++)]);
            Application.DoEvents();
            Click(log, first + firstLength - 4);
            Assert.Equal(1, firstCalls); Assert.Equal(0, secondCalls);
            Click(log, second + secondLength - 4);
            Assert.Equal(1, firstCalls); Assert.Equal(1, secondCalls);
            log.Select(first, firstLength);
            var key = Message.Create(log.Handle, 0x100, (IntPtr)Keys.Enter, IntPtr.Zero);
            Assert.True(log.PreProcessMessage(ref key));
            Assert.Equal(2, firstCalls);
            form.Width = 190; Application.DoEvents();
            Assert.Equal(log.GetLineFromCharIndex(first), log.GetLineFromCharIndex(first + firstLength - 1));
            Assert.DoesNotContain(log.Controls.Cast<Control>(), child => child is Button);
            log.SetMapActions([(first, firstLength, "First", false, () => firstCalls++)]);
            Click(log, first + firstLength - 4);
            Assert.Equal(2, firstCalls);
        });
    }

    [Fact]
    public void NativeRenderingDrawsColorArtworkAndScalesItWithZoom()
    {
        Sta(() =>
        {
            using var form = new Form { Opacity = 0, ShowInTaskbar = false, Size = new(650, 260) };
            using var log = Log(); log.Dock = DockStyle.Fill; form.Controls.Add(log); form.Show();
            MarkdownView.Append(log, "[You]: Show the route, please.\n[Assistant]: **Follow the road** to Stormwind. 🛡️\n"
                + "Emoji: 😀 👍🏽 🇳🇱 👩‍💻 👨‍👩‍👧‍👦 1️⃣ 🏳️‍🌈 🫪\nThe journey is ready. ");
            var anchor = log.TextLength; log.AppendMessageText(ChatLogText.DrawTag);
            log.SetMapActions([(anchor, log.TextLength - anchor, "Stormwind", true, () => { })]);
            log.Select(0, 0); Application.DoEvents();
            using var bitmap = new Bitmap(log.Width, log.Height);
            log.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size));
            if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
            {
                Directory.CreateDirectory(preview); bitmap.Save(Path.Combine(preview, "chat-emoji-inline-tag.png"));
                File.WriteAllText(Path.Combine(preview, "chat-emoji.rtf"), log.Rtf);
            }
            var yellow = 0;
            for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.R > 230 && pixel.G > 150 && pixel.G < 230 && pixel.B < 120) yellow++;
                }
            Assert.True(yellow > 20, "Expected the bundled color artwork, not monochrome font glyphs.");
            var before = log.GetPositionFromCharIndex(anchor).Y;
            log.ZoomFactor = 1.5f; Application.DoEvents();
            Assert.True(log.GetPositionFromCharIndex(anchor).Y > before);
            if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
            {
                Directory.CreateDirectory(output); bitmap.Save(Path.Combine(output, "chat-emoji-inline-tag.png"));
                log.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size));
                bitmap.Save(Path.Combine(output, "chat-emoji-inline-tag-zoom.png"));
            }
        });
    }

    private static ChatLogText Log() => new() { Font = new Font("Segoe UI", 10), DetectUrls = false,
        ReadOnly = true, BackColor = ChatSurface.Background, ForeColor = ChatSurface.ModelMessage, BorderStyle = BorderStyle.None };
    internal static void Click(ChatLogText log, int index)
    {
        var point = log.GetPositionFromCharIndex(index); point.Offset(2, log.Font.Height / 2);
        var position = (IntPtr)((point.Y << 16) | (point.X & 0xffff));
        SendMessage(log.Handle, 0x201, (IntPtr)1, position);
        SendMessage(log.Handle, 0x202, IntPtr.Zero, position);
        Application.DoEvents();
    }
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wparam, IntPtr lparam);
    private static void Sta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Chat rendering check timed out."); Assert.Null(failure);
    }
}
