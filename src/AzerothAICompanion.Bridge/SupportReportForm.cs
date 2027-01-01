using AzerothAICompanion.Core;
using System.Text;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Bridge;

internal sealed class SupportReportForm : Form
{
    internal SupportReportForm(CharacterState? state, Action<string>? openBrowser, Action<string>? copyText = null,
        SqliteLlmDebugStore? history = null)
    {
        Text = "Anonymous support report";
        ClientSize = new(680, 610);
        Padding = new(14);
        var report = CreateReport(state, history);
        var preview = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill, Text = report, Name = "ReportPreview" };
        var notice = new Label { Dock = DockStyle.Top, Height = 66,
            Text = "Review this summary for the selected character. Only the text below is copied or saved. " +
                "Nothing is posted automatically. GitHub Discussions shows your GitHub username." };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, Padding = new(0, 8, 0, 0) };
        var copy = new Button { AutoSize = true, Text = "Copy report" };
        copy.Click += async (_, _) =>
        {
            try
            {
                (copyText ?? Clipboard.SetText)(report);
                copy.Text = "Copied";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                await EmbeddedDialogs.NotifyAsync(this, "Clipboard unavailable. Try again or save the report.");
            }
        };
        var save = new Button { AutoSize = true, Text = "Save as .txt…" };
        save.Click += async (_, _) =>
        {
            using var picker = new SaveFileDialog { FileName = "AzerothAICompanion-support.txt",
                Filter = "Text file (*.txt)|*.txt", RestoreDirectory = true };
            if (picker.ShowDialog(this) != DialogResult.OK) return;
            try { File.WriteAllText(picker.FileName, report); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                await EmbeddedDialogs.NotifyAsync(this, "Could not save the report. Choose another location.");
            }
        };
        var discuss = new Button { AutoSize = true, Text = "Open Help && Support on GitHub" };
        discuss.Click += (_, _) => HelpLinks.Open(this, HelpLinks.Support, openBrowser);
        actions.Controls.AddRange([copy, save, discuss]);
        Controls.AddRange([preview, notice, actions]);
        WowTheme.Apply(this);
    }

    // Public output is built from fixed labels and typed summaries only. Never dump a state or log.
    internal static string CreateReport(CharacterState? state, SqliteLlmDebugStore? history = null)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        string Age(long at) => at <= 0 ? "unknown" : at > now ? "clock ahead" : (now - at) switch
        {
            < 60 => $"{now - at}s ago", < 3600 => $"{(now - at) / 60}m ago",
            < 86400 => $"{(now - at) / 3600}h ago", _ => "1d or more ago"
        };
        var text = new StringBuilder();
        text.AppendLine("```text");
        text.AppendLine($"AzerothAICompanion {typeof(SupportReportForm).Assembly.GetName().Version}");
        text.AppendLine($"Intelligence installed: {IntelligenceClient.Available}");
        if (state is null || !GameProduct.IsPlayer(state.CharacterId))
            return text.AppendLine("No character selected").Append("```").ToString();

        var key = SqliteKnowledgeStore.ClientKey(state);
        if (key is null || !Regex.IsMatch(key, @"\A(?:Forever|Retail)/[0-9]{1,2}\.[0-9]{1,2}\.[0-9]{1,2}/[0-9]{4,6}\z"))
            text.AppendLine("Client: missing or invalid");
        else
            text.AppendLine($"Client: {key}");

        text.AppendLine().AppendLine("Context");
        foreach (var section in new[] { "character", "quests", "inventory", "equipment", "professions",
            "recipes", "progression", "travel", "location", "party", "instance" })
        {
            var status = state.Sections.GetValueOrDefault(section)?.Status switch
            {
                "available" => "available", "partial" => "partial", "stale" => "stale",
                "unavailable" => "unavailable", _ => "unknown"
            };
            text.AppendLine($"  {section}: {status} ({Age(state.Sections.GetValueOrDefault(section)?.ObservedAt ?? 0)})");
        }
        text.AppendLine($"Map observation present: {state.MapObservation != null}");
        text.AppendLine($"Collector export: {Age(state.ExportedAt)}");
        text.AppendLine($"Local import: {Age(state.ImportedAt)}");
        text.AppendLine($"Waiting for matching context: {PriorityScheduling.ContextPending(state)}");
        text.AppendLine($"Unloaded snapshot: {PriorityScheduling.IsUnloadedSnapshot(state)}");
        text.AppendLine($"Blocked at export: {state.BlockedAtExport}");
        text.AppendLine().AppendLine("Processing");
        text.AppendLine($"AI requests enabled: {state.Preferences.LlmRequestsEnabled}");
        text.AppendLine($"Playstyle configured: {state.Preferences.Playstyle != null}");
        text.AppendLine($"Pending events: {state.PendingEvents.Count}");
        foreach (var group in state.PendingEvents.Select(item => item.Event.Kind)
            .Where(PriorityScheduling.IsPriority).GroupBy(kind => kind))
            text.AppendLine($"  {group.Key}: {group.Count()}");
        text.AppendLine($"Priority notice: {state.PriorityNotice != null}");
        text.AppendLine($"Automatic refresh pending: {state.PendingAutomaticRefresh != null}");
        text.AppendLine($"Last pending change: {Age(state.LastPendingAt ?? 0)}");
        text.AppendLine($"Last assessment: {Age(state.AssessedAt)}");
        text.AppendLine($"Last automatic attempt: {Age(state.LastAutomaticAttemptAt)}");
        var attempts = state.AutomaticAttempts.Count(at => at > now - 3600 && at <= now);
        text.AppendLine($"Automatic attempts in last hour: {attempts}/{PriorityScheduling.RequestsPerHour}");
        text.AppendLine($"Retry delay active: {state.RetryAfter > now}");
        text.AppendLine($"Unresolved advice/navigation request: {state.UncertainBatchId != null}");
        text.AppendLine($"Unresolved chat request: {state.ChatUncertainBatchId != null}");
        text.AppendLine($"Failed batch unchanged: {PriorityScheduling.FailedBatchUnchanged(state)}");
        text.AppendLine($"Advice failure recorded: {state.FailedAdviceBatchFingerprint != null}");
        text.AppendLine($"Interrupted requests: {state.InterruptedRequests.Count}");
        text.AppendLine($"Next steps present: {!string.IsNullOrWhiteSpace(state.Advice.NextSteps)}");
        text.AppendLine($"Plan steps: {state.Plan.Steps.Count}");
        text.AppendLine($"Plan updated: {Age(state.Plan.UpdatedAt)}");
        text.AppendLine($"Awaiting destination: {state.AdviceAwaitingDestination}");
        text.AppendLine($"Navigation refresh pending: {state.NavigationRefresh != null}");
        text.AppendLine($"Navigation network present: {state.NavigationNetwork != null}");
        text.AppendLine($"Advice map pins: {state.AdviceMapPins.Count}");
        text.AppendLine().AppendLine("Recent AI stages (newest first, up to 20)");
        try
        {
            var stages = history?.RecentStages(state.CharacterId);
            if (stages is null) text.AppendLine("History unavailable");
            else if (stages.Count == 0) text.AppendLine("No retained entries");
            else foreach (var (at, activity, stage) in stages)
            {
                var area = activity switch
                {
                    "Chat" or "Bank chat" => "Chat", "Advice" or "Bank advice" => "Advice",
                    "Navigation" or "Map search" or "Chat route" or "Onboarding" => activity,
                    _ => "Other"
                };
                var step = stage switch
                {
                    "Instructions" or "Thread started" or "Context budget" or "Request" or "Accepted"
                    or "Receiving output" or "Response" or "Turn completed" or "Request outcome"
                    or "Error" or "Retry" or "Timeout" or "Interrupted" or "Rejected" or "Interrupt failed"
                    or "Advice coverage gaps" or "Knowledge" or "Usage" or "Model metrics" => stage,
                    _ => "Other"
                };
                text.AppendLine($"  {Age(at / 1000)} | {area} | {step}");
            }
        }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            text.AppendLine("History unavailable");
        }
        return text.Append("```").ToString();
    }
}
