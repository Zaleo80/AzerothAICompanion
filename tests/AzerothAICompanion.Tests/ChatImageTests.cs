using System.Drawing;
using System.Drawing.Imaging;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[Collection("Desktop lifecycle")]
public sealed class ChatImageTests
{
    internal static ChatImage Fixture()
    {
        using var bitmap = new Bitmap(24, 16);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.Clear(Color.DarkOrange);
        using var stream = new MemoryStream(); bitmap.Save(stream, ImageFormat.Png);
        return new(Convert.ToBase64String(stream.ToArray()), bitmap.Width, bitmap.Height);
    }

    [Fact]
    public async Task SubscriptionReceivesActualImageContentAndNeverLogsOrReusesIt()
    {
        var image = Fixture();
        var update = ContextTests.Update() with { Purpose = RequestPurpose.Chat, Question = "Explain this", ChatImages = [image] };
        var state = ContextMerger.Apply(null, ContextTests.Update());
        var traffic = new List<LlmCommunication>();
        var rpc = new ChatGptAdvisorTests.FakeRpc();
        var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture", reportCommunication: traffic.Add);
        var result = await advisor.RecommendAsync(state, update, default);
        Assert.False(result.WebResearchPerformed); Assert.Null(result.Advice);
        var body = rpc.Calls.Last(call => call.Method == "turn/start").Parameters;
        Assert.Equal("image", body["input"]![1]!["type"]!.GetValue<string>());
        Assert.Equal(image.DataUrl, body["input"]![1]!["url"]!.GetValue<string>());
        if (EngineFixture.Official)
        {
            Assert.Contains("Attached images are player-supplied context", rpc.Calls.Single(call => call.Method == "thread/start").Parameters["baseInstructions"]!.GetValue<string>());
        }
        Assert.Contains(traffic, entry => entry.Detail.Contains("[Image data not retained]"));
        Assert.DoesNotContain(traffic, entry => entry.Detail.Contains(image.PngBase64));
        await advisor.RecommendAsync(state, update with { ChatImages = null, Question = "Follow-up" }, default);
        var nextBody = rpc.Calls.Last(call => call.Method == "turn/start").Parameters.ToJsonString();
        Assert.DoesNotContain(image.PngBase64, nextBody);
    }

    [Fact]
    public async Task ImageOnlyChatKeepsOnlyCountInHistoryAndCannotChangeThePlanOrCreateBackgroundWork()
    {
        var store = new Store(ContextMerger.Apply(null, ContextTests.Update()) with
            { Advice = new(NextSteps: "1. Existing plan"), PendingEvents = [new("session", new(1, "level_changed", "level", 1000))] });
        var before = store.State;
        var requests = new List<ContextUpdate>();
        var engine = new ObservationEngine(store, new Advisor((_, request) =>
        {
            requests.Add(request); return new("Image answer", [], "fake", Advice: new(NextSteps: "Do not apply"));
        }), TimeProvider.System);
        var image = Fixture();
        await engine.AskAsync(store.State.CharacterId, "", null, false, default, chat: true, images: [image]);
        var sent = Assert.Single(requests);
        Assert.Equal(image, Assert.Single(sent.ChatImages!)); Assert.Equal(ChatImages.ImageOnlyQuestion, sent.Question);
        Assert.Equal(1, Assert.Single(store.State.Conversation).ImageCount);
        Assert.Equal(before.Advice, store.State.Advice); Assert.Equal(before.PendingEvents, store.State.PendingEvents);
        Assert.Empty(store.State.BackgroundConversation); Assert.Empty(store.State.PlayerNotes);
        Assert.DoesNotContain(image.PngBase64, JsonSerializer.Serialize(store.State, Protocol.Json));
        Assert.DoesNotContain(image.PngBase64, JsonSerializer.Serialize(sent, Protocol.Json));
        await Assert.ThrowsAsync<ProtocolException>(() => engine.AskAsync(store.State.CharacterId, "Review", null, false, default, images: [image]));
        await Assert.ThrowsAsync<ProtocolException>(() => engine.AskAsync(store.State.CharacterId, "Review", null, true, default, chat: true, images: [image]));
        Assert.Single(requests);
    }

    [Fact]
    public void ImagesValidateCountSizeFormatAndDimensionsBeforeAnyRequest()
    {
        var image = Fixture();
        Assert.Throws<ProtocolException>(() => ChatImages.Capture([image, image, image, image, image], true));
        Assert.Throws<ProtocolException>(() => ChatImages.Capture([image with { Width = 9000 }], true));
        Assert.Throws<ProtocolException>(() => ChatImages.Capture([image with { PngBase64 = "invalid data" }], true));
        Assert.Throws<ProtocolException>(() => ChatImages.Capture([image with { PngBase64 = Convert.ToBase64String(new byte[ChatImages.MaximumImageBytes + 1]) }], true));
        Assert.Throws<ProtocolException>(() => ChatImages.Capture([image with { Width = 25 }], true));
        var bytes = Convert.FromBase64String(image.PngBase64);
        Array.Resize(ref bytes, 3_100_000);
        var large = image with { PngBase64 = Convert.ToBase64String(bytes) };
        Assert.Throws<ProtocolException>(() => ChatImages.Capture([large, large, large, large], true));
    }

    [Fact]
    public void PersistedDebugLogRedactsAllThreeProvidersImagePayloads()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-image-debug-" + Guid.NewGuid());
        try
        {
            var image = Fixture();
            var raw = JsonSerializer.Serialize(new { input = new object[] {
                new { type = "image", url = image.DataUrl }, new { type = "input_image", image_url = image.DataUrl },
                new { inlineData = new { mimeType = "image/png", data = image.PngBase64 } } } });
            new SqliteLlmDebugStore(directory).Record(new("fixture", "fixture", "fixture", "request", "Chat", "Request", raw));
            var entry = Assert.Single(new SqliteLlmDebugStore(directory).Read());
            Assert.DoesNotContain(image.PngBase64, entry.Detail);
            Assert.Contains("Image data not retained", entry.Detail);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NativePastePreviewsRemovesAndSendsImageOnlyOrRetainsFailedDraft(bool fail)
    {
        RunSta(() =>
        {
            ChatImage[]? sent = null; string? question = null; var calls = 0;
            using var view = new AdviceView(() => (null, "Fixture"), compact: true,
                sendChatImages: (_, text, _, images) =>
                {
                    calls++; question = text; sent = images.ToArray();
                    return fail ? Task.FromException<string>(new ProviderRejectedException("Fixture failure")) : Task.FromResult("request");
                }, readChatClipboardImage: () => new Bitmap(24, 16));
            using var host = new Form { Opacity = 0, ShowInTaskbar = false, Size = new(680, 650) };
            host.Controls.Add(view); host.Show();
            var input = Children(view).OfType<ChatComposerTextBox>().Single();
            var attachments = Children(view).OfType<ChatImageAttachments>().Single();
            input.Paste(); input.Paste();
            Assert.Equal(2, attachments.Snapshot().Length); Assert.Equal("", input.Text); Assert.Equal(0, calls);
            Assert.Equal(2, Children(attachments).OfType<PictureBox>().Count());
            Assert.True(input.GetType().GetMethod("ProcessCmdKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(input, [Message.Create(input.Handle, 0x100, IntPtr.Zero, IntPtr.Zero), Keys.Control | Keys.V]) is true);
            Assert.Equal(3, attachments.Snapshot().Length);
            Children(attachments).OfType<Button>().First().PerformClick();
            if (!fail && Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
            {
                Directory.CreateDirectory(preview);
                using var frame = new Bitmap(host.Width, host.Height);
                host.DrawToBitmap(frame, new(Point.Empty, frame.Size)); frame.Save(Path.Combine(preview, "chat-images.png"));
            }
            Children(attachments).OfType<Button>().First().PerformClick();
            Assert.Single(attachments.Snapshot());
            input.PressEnter();
            Assert.Equal(1, calls); Assert.Equal("", question); Assert.Single(sent!);
            Assert.Equal(fail ? 1 : 0, attachments.Snapshot().Length);
            Assert.Contains("1 attached image", Children(view).OfType<ChatLogText>().Single().Text);
            if (fail) Assert.Contains("Fixture failure", Children(view).OfType<Label>().Single(label => label.Name == "ChatStatus").Text);
        });
    }

    [Fact]
    public void ClipboardFailureIsVisibleAndImageDraftDoesNotLeakAcrossCharacters()
    {
        RunSta(() =>
        {
            var state = ContextMerger.Apply(null, ContextTests.Update());
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [state], compact: true,
                readChatClipboardImage: () => throw new System.Runtime.InteropServices.ExternalException());
            using var host = new Form { Opacity = 0, ShowInTaskbar = false };
            host.Controls.Add(view); host.Show();
            var input = Children(view).OfType<ChatComposerTextBox>().Single(); input.Paste();
            Assert.Contains("could not be pasted", Children(view).OfType<Label>().Single(label => label.Name == "ChatStatus").Text);
            input.ReadClipboardImage = () => new Bitmap(24, 16); input.Paste();
            var attachments = Children(view).OfType<ChatImageAttachments>().Single(); Assert.Single(attachments.Snapshot());
            view.SelectCharacter(state.CharacterId); Assert.Empty(attachments.Snapshot());
        });
    }

    private sealed class Store(CharacterState state) : ICharacterStore
    {
        internal CharacterState State = state;
        public Task<CharacterState?> LoadAsync(string id, CancellationToken token) => Task.FromResult<CharacterState?>(State);
        public Task SaveAsync(CharacterState value, CancellationToken token) { State = value; return Task.CompletedTask; }
    }
    private sealed class Advisor(Func<CharacterState, ContextUpdate, Recommendation> answer) : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState state, ContextUpdate update, CancellationToken token) => Task.FromResult(answer(state, update));
    }
    private static IEnumerable<Control> Children(Control root) => root.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Children(child)));
    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { action(); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Image attachment UI check did not finish."); Assert.Null(failure);
    }
}
