using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class ChatCodeBlockTests
{
    private const string Code = "local item = 'item:12345'\r\n  print('|cffffffff|Hitem:12345|h[Fixture Sash]|h|r')\r\n"
        + "-- https://example.org/a?x=1&y=2 [Fixture Sash] (Sash) **literal** 🛡️\r\n";

    [Fact]
    public async Task ExplicitChatAllowsTextSnippetsWithoutEnablingExecutionOrChangingThePlan()
    {
        var reply = "Review this snippet:\n```lua\n" + Code + "```";
        var rpc = new ChatGptAdvisorTests.FakeRpc { Response = JsonSerializer.Serialize(new { text = reply, sources = Array.Empty<object>() }) };
        var update = ContextTests.Update() with { Purpose = RequestPurpose.Chat, Question = "Show me a permitted script." };
        var state = ContextMerger.Apply(null, ContextTests.Update());
        var answer = await new ChatGptAdvisor(rpc, "fixture", "fixture").RecommendAsync(state, update, default);
        Assert.Equal(reply, answer.Text); Assert.Null(answer.Advice); Assert.Null(answer.PlannedQuestIds);
        var instructions = rpc.Calls.Single(call => call.Method == "thread/start").Parameters["baseInstructions"]!.GetValue<string>();
        if (EngineFixture.Official)
        {
            Assert.Contains("may provide permitted game scripts or macros as text", instructions);
            Assert.Contains("Never execute or stage code", instructions);
            Assert.Contains("exact client version/build using web search", instructions);
        }
        Assert.Contains("Bypassing Blizzard's EULA, cheating, botting and exploiting bugs are prohibited", instructions);
        Assert.DoesNotContain("Do not generate game scripts or macros", instructions);
        Assert.Equal(new[] { "account/read", "thread/start", "turn/start" }, rpc.Calls.Select(call => call.Method));
    }

    [Theory]
    [InlineData("```", "````")]
    [InlineData("~~~~", "~~~~")]
    [InlineData("```", "")]
    public void ProseCleanupPreservesCodeCharactersWhitespaceAndLineEndings(string opening, string closing)
    {
        var snippet = opening + "lua\r\n" + Code + closing;
        var source = "[Guide](https://example.org/guide)\r\n" + snippet;
        var formatted = ReferenceBrackets.Format(ItemCatalog.Empty.ResolveNames(source), ItemCatalog.Empty, QuestCatalog.Empty);
        Assert.Equal("Guide\r\n" + snippet, formatted);
        Assert.Equal(Code, Assert.Single(MarkdownCode.Blocks(formatted)).Content);
        Assert.Equal("`https://example.org/path |cffffffff item:12345`", AdviceFormat.DisplayText("`https://example.org/path |cffffffff item:12345`"));
    }

    [Fact]
    public void NativeCopyActionsKeepEachBlockLiteralAndIndependentOfMapLinksAndRerenders()
    {
        Sta(() =>
        {
            using var form = new Form { Opacity = 0, ShowInTaskbar = false, Size = new(850, 620) };
            using var log = Log(); form.Controls.Add(log); form.Show();
            var copied = new List<string>(); log.WriteCodeClipboard = copied.Add;
            MarkdownView.Append(log, "**Review the code**, then copy the snippet you need.\n```lua\r\n" + Code
                + "```\nSecond snippet:\n~~~text\n  second {value} \\ literal\n~~~\nAfter the snippets. 🛡️");
            var first = log.Text.IndexOf(ChatLogText.CopyCodeTag, StringComparison.Ordinal);
            var second = log.Text.IndexOf(ChatLogText.CopyCodeTag, first + ChatLogText.CopyCodeTag.Length, StringComparison.Ordinal);
            var route = log.TextLength; log.AppendMessageText(ChatLogText.DrawTag);
            var draws = 0; log.SetMapActions([(route, log.TextLength - route, "Fixture journey", true, () => draws++)]);
            log.Select(0, 0); Application.DoEvents();
            Assert.Empty(copied); Assert.Equal(2, log.EmojiCount);
            var literal = log.Text.IndexOf("local item", StringComparison.Ordinal);
            log.Select(literal, 1); Assert.Equal("Consolas", log.SelectionFont!.FontFamily.Name);
            var prose = log.Text.IndexOf("After the snippets", StringComparison.Ordinal);
            log.Select(prose, 1); Assert.Equal(log.Font.FontFamily.Name, log.SelectionFont!.FontFamily.Name);
            ChatEmojiTests.Click(log, first + 3);
            Assert.Equal(Code, Assert.Single(copied)); Assert.Equal("Code copied.", log.CodeCopyStatus);
            log.Select(second, ChatLogText.CopyCodeTag.Length);
            var key = Message.Create(log.Handle, 0x100, (IntPtr)Keys.Enter, IntPtr.Zero);
            Assert.True(log.PreProcessMessage(ref key), $"Second copy index {second}, selection {log.SelectionStart}: {log.Text}");
            Assert.Equal("  second {value} \\ literal\n", copied[1]);
            ChatEmojiTests.Click(log, route + 3); Assert.Equal(1, draws); Assert.Equal(2, copied.Count);
            form.Width = 430; log.ZoomFactor = 1.25f; Application.DoEvents();
            log.Select(first, ChatLogText.CopyCodeTag.Length); log.ScrollToCaret(); Application.DoEvents();
            ChatEmojiTests.Click(log, first + 3); Assert.Equal(Code, copied[2]);
            if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
            {
                Directory.CreateDirectory(preview); form.Width = 850; log.ZoomFactor = 1; log.Select(0, 0); log.ScrollToCaret(); Application.DoEvents();
                using var bitmap = new Bitmap(log.Width, log.Height);
                log.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size)); bitmap.Save(Path.Combine(preview, "chat-code-blocks.png"));
            }
            MarkdownView.Set(log, "New reply without code.");
            log.Select(first < log.TextLength ? first : 0, 0);
            Assert.False(log.PreProcessMessage(ref key)); Assert.Equal(3, copied.Count); Assert.Null(log.CodeCopyStatus);
        });
    }

    [Fact]
    public void ClipboardBusyShowsFailureAndCanBeRetriedWithoutLosingCode()
    {
        Sta(() =>
        {
            using var log = Log();
            MarkdownView.Set(log, "```lua\nprint('fixture')\n```");
            var anchor = log.Text.IndexOf(ChatLogText.CopyCodeTag, StringComparison.Ordinal);
            log.WriteCodeClipboard = _ => throw new ExternalException("Fixture clipboard busy");
            log.Select(anchor, ChatLogText.CopyCodeTag.Length);
            var key = Message.Create(log.Handle, 0x100, (IntPtr)Keys.Space, IntPtr.Zero);
            Assert.True(log.PreProcessMessage(ref key)); Assert.Equal("Could not copy code. Try again.", log.CodeCopyStatus);
            string? copied = null; log.WriteCodeClipboard = value => copied = value;
            Assert.True(log.PreProcessMessage(ref key)); Assert.Equal("print('fixture')\n", copied);
            Assert.Equal("Code copied.", log.CodeCopyStatus);
        });
    }

    [Fact]
    public void RestoredChatCopiesOriginalSnippetThroughTheCompleteNativePresentationPipeline()
    {
        Sta(() =>
        {
            var state = ContextMerger.Apply(null, ContextTests.Update()) with
            { Conversation = [new("Show a script", "```lua\r\n" + Code + "```", Purpose: RequestPurpose.Chat)] };
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [state], compact: true);
            using var form = new Form { Opacity = 0, ShowInTaskbar = false, Size = new(800, 700) };
            form.Controls.Add(view); form.Show(); view.SelectCharacter(state.CharacterId);
            var log = Children(view).OfType<ChatLogText>().Single();
            string? copied = null; log.WriteCodeClipboard = value => copied = value;
            var anchor = log.Text.IndexOf(ChatLogText.CopyCodeTag, StringComparison.Ordinal);
            log.Select(anchor, ChatLogText.CopyCodeTag.Length);
            var key = Message.Create(log.Handle, 0x100, (IntPtr)Keys.Enter, IntPtr.Zero);
            Assert.True(log.PreProcessMessage(ref key)); Assert.Equal(Code, copied);
            view.SelectCharacter(ObservationEngine.GeneralChat);
            Assert.DoesNotContain(ChatLogText.CopyCodeTag, log.Text);
            view.SelectCharacter(state.CharacterId);
            anchor = log.Text.IndexOf(ChatLogText.CopyCodeTag, StringComparison.Ordinal);
            log.Select(anchor, ChatLogText.CopyCodeTag.Length);
            Assert.True(log.PreProcessMessage(ref key)); Assert.Equal(Code, copied);
        });
    }

    private static ChatLogText Log() => new() { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10), DetectUrls = false,
        ReadOnly = true, BackColor = ChatSurface.Background, ForeColor = ChatSurface.ModelMessage, BorderStyle = BorderStyle.None };
    private static IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Children(child)));
    private static void Sta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Code block UI check timed out."); Assert.Null(failure);
    }
}
