using System.Drawing;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class TokenUsageTests
{
    [Fact]
    public void ReadsReportedTotalsWithoutAddingCachedReasoningOrToolTokensAgain()
    {
        var usage = TokenUsage.Read(JsonNode.Parse("""{"inputTokens":100,"outputTokens":30,"totalTokens":130,"cachedInputTokens":60,"reasoningOutputTokens":10}"""));
        Assert.Equal(new(100, 30, 130, 60, 10), usage);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"inputTokens":100,"outputTokens":30}""")]
    [InlineData("""{"inputTokens":100,"outputTokens":30,"totalTokens":-1}""")]
    [InlineData("""{"inputTokens":"unknown","outputTokens":30,"totalTokens":130}""")]
    public void MissingOrMalformedCountsAreUnknownInsteadOfEstimated(string json) =>
        Assert.Null(TokenUsage.Read(JsonNode.Parse(json)));

    [Fact]
    public void CumulativeReportsDeduplicatePersistAndResolveUnknownRequestsAcrossProviders()
    {
        WithStore((directory, store) =>
        {
            Assert.Equal(0, store.Read().Usage.TotalTokens);
            store.Record(new("chatgpt", "turn:1", null));
            Assert.Equal(1, store.Read().UnreportedRequests);
            store.Record(new("chatgpt", "thread:1", new(100, 30, 130, 60, 10), "turn:1"));
            store.Record(new("chatgpt", "thread:1", new(100, 30, 130, 60, 10)));
            store.Record(new("chatgpt", "thread:1", new(200, 70, 270, 120, 20)));
            store.Record(new("chatgpt", "thread:1", new(100, 30, 130))); // Late older notification.
            store.Record(new("openai-api", "response:1", new(10, 5, 15)));
            store.Record(new("gemini-api", "response:1", new(20, 10, 35)));
            store.Record(new("openai-api", "response:1", null)); // Missing metadata cannot erase a known count.
            store.Record(new("gemini-api", "interrupted", null));
            var snapshot = new SqliteTokenUsageStore(directory).Read();
            Assert.Equal(new(230, 85, 320, 120, 20), snapshot.Usage);
            Assert.Equal(1, snapshot.UnreportedRequests);
            Assert.NotNull(snapshot.Since);
        });
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task SubscriptionUsesCumulativeThreadTotalsAndRetainsFailureConsumption(bool failed, bool hasUsage)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-usage-" + Guid.NewGuid());
        try
        {
            var store = new SqliteTokenUsageStore(directory);
            var rpc = new UsageRpc(failed, hasUsage);
            var advisor = new ChatGptAdvisor(rpc, "fixture", "fixture", reportUsage: store.Record);
            var update = ContextTests.Update();
            var state = ContextMerger.Apply(null, update);
            if (failed) await Assert.ThrowsAsync<ProtocolException>(() => advisor.RecommendAsync(state, update, default));
            else
            {
                var answer = await advisor.RecommendAsync(state, update, default);
                var delta = ContextTests.Update("delta", 1, 2, "usage-delta") with { Sections = new() };
                state = ContextMerger.Apply(state with { ProviderResponseId = answer.ProviderResponseId, RequestsSinceRefresh = 1 }, delta);
                await advisor.RecommendAsync(state, delta, default);
            }
            var snapshot = store.Read();
            Assert.Equal(hasUsage ? failed ? 130 : 260 : 0, snapshot.Usage.TotalTokens);
            Assert.Equal(hasUsage ? 0 : 2, snapshot.UnreportedRequests);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void StatusCounterStaysRightAlignedBelowTheMapAndRefreshesLocallyInFullScreen()
    {
        WithStore((directory, store) =>
        {
            Exception? failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    SubscriptionUsageStatus? subscription = null;
                    using var companion = new AdviceView(() => (null, "Fixture"), compact: true);
                    using var shell = new MapForm(() => [], directory, ObservationEngine.GeneralChat, companion: companion,
                        readSubscriptionUsage: () => subscription)
                        { ShowInTaskbar = false, Opacity = 0 };
                    shell.Show(); shell.PerformLayout();
                    var status = shell.Controls.Find("MapStatus", true).Single();
                    var label = Assert.IsType<Label>(shell.Controls.Find("TokenUsage", true).Single());
                    Assert.Equal("LLM tokens: 0", label.Text);
                    Assert.Equal(DockStyle.Right, label.Dock);
                    var mapPanel = shell.Controls.Find("MapPanel", true).Single();
                    Assert.Same(mapPanel, status.Parent);
                    Assert.Equal(shell.Canvas.Bottom, status.Top);
                    Assert.Equal(mapPanel.ClientSize.Height, status.Bottom);
                    Assert.Equal(shell.ClientSize.Height, companion.Bottom);
                    Assert.Equal(status.Width, label.Right);
                    store.Record(new("chatgpt", "fixture", new(10000, 2345, 12345)));
                    shell.SelectCharacter(ObservationEngine.GeneralChat);
                    Assert.Equal($"LLM tokens: {12345:N0}", label.Text);
                    store.Record(new("chatgpt", "pending", null));
                    shell.SelectCharacter(ObservationEngine.GeneralChat);
                    Assert.Equal($"LLM tokens: ≥{12345:N0}", label.Text);
                    subscription = new(new([new("codex", 84, 300, null), new("codex", 45, 10080, null)]), "fixture", 1000);
                    shell.SelectCharacter(ObservationEngine.GeneralChat);
                    Assert.Equal("Plan 5h: 84% used", label.Text);
                    Assert.Equal("Subscription plan usage", label.AccessibleName);
                    if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } normalPreview)
                    {
                        Directory.CreateDirectory(normalPreview);
                        using var bitmap = new Bitmap(shell.Width, shell.Height);
                        shell.DrawToBitmap(bitmap, new Rectangle(Point.Empty, shell.Size));
                        bitmap.Save(Path.Combine(normalPreview, "plan-usage-window.png"));
                    }
                    var map = shell.ViewItem("Map");
                    map.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Full screen (F11)").PerformClick();
                    Assert.True(label.Visible);
                    Assert.Equal(status.Width, label.Right);
                    Assert.Equal(shell.ClientSize.Height, companion.Bottom);
                    Assert.Equal(mapPanel.ClientSize.Width, status.Width);
                    Assert.Equal(shell.Canvas.Bottom, status.Top);
                    if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
                    {
                        Directory.CreateDirectory(preview);
                        using var bitmap = new Bitmap(shell.Width, shell.Height);
                        shell.DrawToBitmap(bitmap, new Rectangle(Point.Empty, shell.Size));
                        bitmap.Save(Path.Combine(preview, "token-usage.png"));
                    }
                    shell.Close();
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
            Assert.Null(failure);
        });
    }

    private static void WithStore(Action<string, SqliteTokenUsageStore> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-usage-" + Guid.NewGuid());
        try { action(directory, new(directory)); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private sealed class UsageRpc(bool failed, bool hasUsage) : ICodexRpc
    {
        private int turn;
        private JsonNode? turnRequest;
        private JsonObject StartTurn(object parameters)
        {
            turnRequest = System.Text.Json.JsonSerializer.SerializeToNode(parameters, Protocol.Json);
            return new JsonObject { ["turn"] = new JsonObject { ["id"] = "usage-turn-" + ++turn } };
        }
        public Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken token) => Task.FromResult(method switch
        {
            "account/read" => JsonNode.Parse("""{"account":{"type":"chatgpt"}}""")!.AsObject(),
            "thread/start" => JsonNode.Parse("""{"thread":{"id":"usage-thread"}}""")!.AsObject(),
            "turn/start" => StartTurn(parameters),
            _ => throw new InvalidOperationException(method)
        });
        public async IAsyncEnumerable<JsonObject> Notifications([EnumeratorCancellation] CancellationToken token)
        {
            await Task.Yield();
            JsonObject Usage(string threadId, string turnId) => new()
            {
                ["method"] = "thread/tokenUsage/updated", ["params"] = new JsonObject
                {
                    ["threadId"] = threadId, ["turnId"] = turnId,
                    ["tokenUsage"] = new JsonObject { ["total"] = new JsonObject
                        { ["inputTokens"] = 100 * turn, ["outputTokens"] = 30 * turn, ["totalTokens"] = 130 * turn } }
                }
            };
            yield return Usage("other-thread", "usage-turn-" + turn);
            yield return Usage("usage-thread", "other-turn");
            if (hasUsage)
            {
                yield return Usage("usage-thread", "usage-turn-" + turn);
                yield return Usage("usage-thread", "usage-turn-" + turn);
            }
            yield return new JsonObject { ["method"] = "item/completed", ["params"] = new JsonObject
                { ["threadId"] = "usage-thread", ["turnId"] = "usage-turn-" + turn,
                  ["item"] = new JsonObject { ["type"] = "agentMessage", ["text"] = ChatGptAdvisorTests.CompleteStrategicResponse(
                      "{\"text\":\"Fixture\",\"questAdvice\":\"\",\"professionAdvice\":\"\",\"gearAdvice\":\"\",\"sources\":[]}", turnRequest!) } } };
            yield return new JsonObject { ["method"] = "turn/completed", ["params"] = new JsonObject
                { ["threadId"] = "usage-thread", ["turn"] = new JsonObject { ["id"] = "usage-turn-" + turn, ["status"] = failed ? "failed" : "completed" } } };
        }
    }
}
