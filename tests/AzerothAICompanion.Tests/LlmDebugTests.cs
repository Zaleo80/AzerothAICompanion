using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using System.Text.Json;
using System.Windows.Forms;

namespace AzerothAICompanion.Tests;

public sealed class LlmDebugTests
{
    [Fact]
    public void DebugDistinguishesRequestsSharingTheChatAndAdviceLanes()
    {
        var state = RetailTests.State();
        var bank = state with { Preferences = state.Preferences with { IsBankAlt = true } };
        Assert.Equal("Onboarding", LlmCommunication.ActivityFor(bank, true, false, true, false, null));
        Assert.Equal("Map search", LlmCommunication.ActivityFor(bank, true, false, false, true, "fixture"));
        Assert.Equal("Chat route", LlmCommunication.ActivityFor(bank, true, false, false, false, "/nav fixture"));
        Assert.Equal("Navigation", LlmCommunication.ActivityFor(bank, false, true, false, false, null));
        Assert.Equal("Bank chat", LlmCommunication.ActivityFor(bank, true, false, false, false, null));
        Assert.Equal("Bank advice", LlmCommunication.ActivityFor(bank, false, false, false, false, null));
        Assert.Equal("Advice", LlmCommunication.ActivityFor(state, false, false, false, false, null));
        Assert.Equal("Chat", LlmCommunication.ActivityFor(state, true, false, false, false, null));
    }

    [Fact]
    public void LocalLogPersistsTrafficWithCorrelationAndExcludesSecretsReasoningAndTransientLocation()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-debug-" + Guid.NewGuid());
        try
        {
            var log = new SqliteLlmDebugStore(directory);
            var nested = JsonSerializer.Serialize(new { currentLocation = new { x = .123456789, source = "Visible location observation captured for this Chat request" }, question = "Show the trainer" });
            var raw = JsonSerializer.Serialize(new { authorization = "secret-bearer", api_key = "secret-key", access_token = "secret-token",
                input = nested, output = new object[] { new { type = "reasoning", text = "private-reasoning" }, new { type = "message", text = "Visible answer" }, new { thought = true, text = "private-thought" } } });
            log.Record(new("chatgpt", "fixture-model", "Player-fixture", "request-one", "Chat", "Response", raw));
            var entry = Assert.Single(new SqliteLlmDebugStore(directory).Read());
            Assert.Equal("request-one", entry.RequestId); Assert.Equal("fixture-model", entry.Model); Assert.True(entry.RecordedAt > 0);
            Assert.Contains("Visible answer", entry.Detail); Assert.Contains("Show the trainer", entry.Detail);
            foreach (var value in new[] { "secret-bearer", "secret-key", "secret-token", "private-reasoning", "private-thought", "0.123456789" })
                Assert.DoesNotContain(value, entry.Detail);
            log.Record(new("fixture", "model", "character", "request-two", "Advice", "Error", new string('x', 1_100_000)));
            Assert.Contains("truncated", log.Read()[0].Detail);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void HelpDebugOpensOneMonitoringWindowAndDisplaysSavedCommunicationWithoutInference()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-debug-ui-" + Guid.NewGuid());
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                new SqliteLlmDebugStore(directory).Record(new("chatgpt", "fixture-model", "Player-fixture", "request-one", "Chat", "Response", "Fixture response only"));
                using var shell = new MapForm(() => [], directory, ObservationEngine.GeneralChat) { Opacity = 0, ShowInTaskbar = false };
                shell.Show();
                var help = shell.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Help");
                var debugAction = help.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Debug");
                debugAction.PerformClick(); debugAction.PerformClick(); Application.DoEvents();
                var debug = Assert.Single(shell.Dialogs().OfType<LlmDebugForm>());
                static IEnumerable<Control> Children(Control parent) => parent.Controls.Cast<Control>().SelectMany(child => new[] { child }.Concat(Children(child)));
                var text = Children(debug).OfType<RichTextBox>().Single();
                Assert.Contains("Fixture response only", text.Text); Assert.Contains("fixture-model", text.Text);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
                {
                    Directory.CreateDirectory(preview);
                    using var frame = new System.Drawing.Bitmap(debug.Width, debug.Height);
                    debug.DrawToBitmap(frame, new(System.Drawing.Point.Empty, frame.Size)); frame.Save(Path.Combine(preview, "llm-debug.png"));
                }
                new SqliteLlmDebugStore(directory).Record(new("chatgpt","fixture-model","Player-fixture","request-two",
                    "Advice","Knowledge","{\"reportedReused\":2}"));
                Children(debug).OfType<ComboBox>().Single(c=>c.Name=="LlmDebugFilter").SelectedItem="Knowledge";
                Application.DoEvents();
                Assert.Contains("reportedReused",text.Text);
                Assert.Single(Children(debug).OfType<ListView>().Single().Items.Cast<ListViewItem>());
                var sample = ModelComparisonTests.Sample(1, "fixture-model", "request-three");
                var store = new SqliteLlmDebugStore(directory);
                store.Record(sample);
                store.Record(sample with { Stage = "Applied", Detail = "{}" });
                var filter = Children(debug).OfType<ComboBox>().Single(c => c.Name == "LlmDebugFilter");
                filter.SelectedItem = "Model comparison";
                Application.DoEvents();
                Assert.Contains("fixture-model", text.Text);
                Assert.Contains("Shared", text.Text);
                Assert.All(StrategicOpportunities.Domains, d => Assert.Contains(d, text.Text));
                filter.SelectedItem = "Knowledge";
                Application.DoEvents();
                Assert.Contains("reportedReused", text.Text);
                debug.Close(); Assert.True(debug.IsDisposed);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
