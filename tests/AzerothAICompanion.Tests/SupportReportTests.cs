using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using System.Windows.Forms;

namespace AzerothAICompanion.Tests;

public sealed class SupportReportTests
{
    [Theory]
    [InlineData(true, "Retail/12.1.7/71586")]
    [InlineData(false, "Forever/1.60.1/71542")]
    public void OnlyPublicSummarySurvivesPrivateFields(bool retail, string client)
    {
        const string secret = "PrivateFamily-PrivateRealm";
        var state = RetailTests.State(retail) with
        {
            SessionId = secret, Conversation = [new(secret, secret)], Advice = new(NextSteps: secret),
            Preferences = new() { BankAlt = new(true, secret) },
            PendingEvents = [new(secret, new(1, secret, secret, 123456789))],
            FailedAdviceBatchFingerprint = secret
        };
        state.Sections["character"].Data!["realm"] = secret;
        state.Sections[secret] = new("available", 123456789, new() { ["familyName"] = secret });
        state.Sections["travel"] = new(secret, 123456789, null, secret);
        var report = SupportReportForm.CreateReport(state);
        Assert.Contains(client, report);
        Assert.Contains("travel: unknown", report);
        Assert.Contains("Pending events: 1", report);
        Assert.Contains("Next steps present: True", report);
        Assert.Contains("Advice failure recorded: True", report);
        foreach (var value in new[] { "Private", "Aster", "Player-", "AAABBBCC", "123456789", "Example" })
            Assert.DoesNotContain(value, report);
    }

    [Fact]
    public void MissingMismatchedAndMalformedClientsNeverFallBackToPreviousSelection()
    {
        var state = RetailTests.State(false);
        Assert.Contains("Forever/", SupportReportForm.CreateReport(state));
        Assert.DoesNotContain("Forever/", SupportReportForm.CreateReport(RetailTests.State()));
        Assert.Contains("No character selected", SupportReportForm.CreateReport(null));
        Assert.Contains("missing or invalid", SupportReportForm.CreateReport(state with { CharacterId = RetailTests.State().CharacterId }));
        state.Sections["client"].Data!["version"] = "1.60.1\nPrivate";
        Assert.Contains("missing or invalid", SupportReportForm.CreateReport(state));
        state.Sections.Remove("client");
        Assert.Contains("missing or invalid", SupportReportForm.CreateReport(state));
    }

    [Fact]
    public void TimelineScopesAndFiltersStagesAndShowsSchedulingEvidence()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var history = new SqliteLlmDebugStore(directory.FullName);
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var state = RetailTests.State() with
            {
                ImportedAt = now - 130, QuestContextRevision = 3, CollectorRevision = 2,
                AutomaticAttempts = [now - 100, now - 4000], RetryAfter = now + 300,
                PendingEvents = [new("Private", new(1, "quest_accepted", "Private", now))]
            };
            foreach (var (id, activity, stage) in new[]
            {
                (state.CharacterId, "Advice", "Request"),
                (RetailTests.State(false).CharacterId, "Chat", "Rejected"),
                (state.CharacterId, "Private", "Private"),
                (state.CharacterId, "Advice", "Timeout")
            })
                history.Record(new("Private", "Private", id, "Private", activity, stage, "Private"));
            var report = SupportReportForm.CreateReport(state, history);
            Assert.Contains("Local import: 2m ago", report);
            Assert.Contains("Waiting for matching context: True", report);
            Assert.Contains("quest_accepted: 1", report);
            Assert.Contains("Automatic attempts in last hour: 1/20", report);
            Assert.Contains("Retry delay active: True", report);
            Assert.Contains("Advice | Timeout", report);
            Assert.Contains("Other | Other", report);
            Assert.Contains("Advice | Request", report);
            Assert.DoesNotContain("Rejected", report);
            Assert.DoesNotContain("Private", report);
            Assert.DoesNotContain(state.CharacterId, report);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void CopyUsesReviewedSnapshotAndLinkContainsNoReport()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                string? copied = null, url = null;
                var state = RetailTests.State();
                using var form = new SupportReportForm(state, value => url = value, value => copied = value)
                    { ShowInTaskbar = false, Opacity = 0 };
                form.Show();
                var preview = form.Controls.Find("ReportPreview", true).Single().Text;
                state.Sections.Clear();
                var buttons = form.Controls.OfType<FlowLayoutPanel>().Single().Controls.OfType<Button>();
                Assert.Null(copied);
                Assert.Null(url);
                buttons.Single(b => b.Text == "Copy report").PerformClick();
                Assert.Equal(preview, copied);
                Assert.Contains("Retail/", copied);
                buttons.Single(b => b.Text.Contains("GitHub")).PerformClick();
                Assert.Equal(HelpLinks.Support, url);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }
}
