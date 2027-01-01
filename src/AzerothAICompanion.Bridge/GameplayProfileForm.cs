using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class GameplayProfileForm : Form
{
    private CharacterState state;
    private string expected;
    private readonly Func<string, string, StrategyCommand, Task<CharacterState>> save;
    private readonly TextBox equipmentReview = Readonly("GameplayEquipmentReview");
    private readonly TextBox activities = Readonly("GameplayActivities");
    private readonly TextBox commitments = new() { Name = "SessionCommitments", Dock = DockStyle.Top, MaxLength = 1000,
        PlaceholderText = "Optional plans for this session, including friends, guild, roleplay and stopping time" };
    private readonly NumericUpDown sessionMinutes = new() { Name = "SessionMinutes", Minimum = 1, Maximum = 720, Value = 45 };
    private readonly TextBox production = Readonly("GameplayProduction");
    private readonly TextBox collections = Readonly("GameplayCollections");
    private readonly TextBox exploration = Readonly("GameplayExploration");
    private readonly TextBox progression = Readonly("GameplayProgression");
    private readonly GoalBalanceEditor balance = new();
    private readonly GoalSelectionEditor selection = new(false);
    private readonly ComboBox scope = new() { Name = "ProfileScope", DropDownStyle = ComboBoxStyle.DropDownList, DataSource = new[] { "character", "player" }, Width = 180 };
    private readonly ComboBox companion = new() { Name = "CompanionMode", DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
    private readonly ComboBox adaptation = new() { Name = "AdaptationMode", DropDownStyle = ComboBoxStyle.DropDownList, Width = 280 };
    private readonly TextBox constraints = new() { Name = "HardConstraints", Multiline = true, Height = 100, ScrollBars = ScrollBars.Vertical, Width = 650, MaxLength = 32000 };
    private readonly Label status = new() { Name = "GameplayProfileStatus", Dock = DockStyle.Bottom, AutoSize = true, Padding = new(8) };
    private readonly ListBox recommendations = new() { Name = "Recommendations", Dock = DockStyle.Left, Width = 340, DisplayMember = "Caption" };
    private readonly TextBox explanation = Readonly("RecommendationExplanation");
    private readonly ListBox proposals = new() { Name = "StrategyProposals", Dock = DockStyle.Left, Width = 340, DisplayMember = "Caption" };
    private readonly TextBox proposalDetail = Readonly("ProposalExplanation");
    private readonly ListBox reservations = new() { Name = "ResourceReservations", Dock = DockStyle.Left, Width = 340, DisplayMember = "Caption" };
    private readonly TextBox resources = Readonly("ResourceAvailability");
    private readonly TextBox roadmap = Readonly("DevelopmentRoadmap"), diagnostics = Readonly("StrategicDiagnostics");
    private readonly Dictionary<string, TextBox> development = [];
    private readonly ComboBox focus = new() { Name = "SessionFocus", DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Title", Width = 350 };
    private bool loading;
    private GoalPreferenceProfile Profile => scope.SelectedItem?.ToString() == "player" ? state.SharedStrategy?.Preferences ?? new() { Scope = "player" }
        : GoalPreferences.HasOwnBalance(state.Preferences.GoalPreferences) ? state.Preferences.GoalPreferences : GoalPreferences.Effective(state);
    private sealed record Choice(string Id, string Caption);
    internal GameplayProfileForm(CharacterState state, Func<string, string, StrategyCommand, Task<CharacterState>> save, Action<RecommendationRecord>? showDestination = null)
    {
        this.state = state; this.save = save; expected = StrategicOrchestrator.EditToken(state);
        companion.Items.AddRange(Enum.GetValues<CompanionMode>().Cast<object>().ToArray());
        adaptation.Items.AddRange(Enum.GetValues<PreferenceAdaptation>().Cast<object>().ToArray());
        PreferenceModeLabels.Apply(companion); PreferenceModeLabels.Apply(adaptation);
        Shown += (_, _) => Reload();
        Name = "GameplayProfile"; Text = "Gameplay profile — " + CharacterChoice.From(state).Label;
        Size = new(1120, 800); MinimumSize = new(900, 650); StartPosition = FormStartPosition.CenterParent; Font = new("Segoe UI", 10);
        var tabs = new TabControl { Dock = DockStyle.Fill };
        TabPage Page(string title) { var page = new TabPage(title); tabs.TabPages.Add(page); return page; }
        var balancePage = Page("Goals & balance"); balancePage.Controls.Add(balance);
        var goalPage = Page("Edit goal selection"); goalPage.Controls.Add(selection);
        var set = new Button { Name = "ApplyGoalSelection", Text = "Apply selection to balance draft", AutoSize = true, Dock = DockStyle.Bottom };
        set.Click += (_, _) =>
        {
            try
            {
                var rows = selection.Read().Concat(balance.Profile.Suggestions.Where(s => s.Kind == "Avoidance")).ToList();
                balance.LoadProfile(GoalSuggestions.Select(balance.Profile, rows, state.Preferences.Playstyle?.Goals ?? ""));
                status.Text = "Balance draft updated. Save profile to apply it.";
            }
            catch (Exception error) { status.Text = error.Message; }
        };
        goalPage.Controls.Add(set);
        Page("Progression").Controls.Add(progression);
        Page("Development review").Controls.Add(equipmentReview);
        Page("Exploration").Controls.Add(exploration);
        Page("Crafting & economy").Controls.Add(production);
        Page("Collections").Controls.Add(collections);
        var settings = Stack(); Page("Companion & adaptation").Controls.Add(settings);
        Label TextLabel(string text) => new() { Text = text, AutoSize = true, MaximumSize = new(850, 0), Margin = new(4, 10, 4, 6) };
        settings.Controls.Add(TextLabel("Companion behaviour")); settings.Controls.Add(companion);
        settings.Controls.Add(TextLabel("Adaptive intelligence: Manual, review suggestions, or small automatic adjustments to unlocked weights. Readiness and newly available activities do not establish changed preferences.")); settings.Controls.Add(adaptation);
        settings.Controls.Add(TextLabel("Hard constraints — one per line. These filter opportunities before weighted scoring.")); settings.Controls.Add(constraints);
        settings.Controls.Add(TextLabel("Character-only session focus. It expires with this session and never rewrites lasting weights.")); settings.Controls.Add(focus);
        var session = new FlowLayoutPanel { AutoSize = true };
        Button ActionButton(string name, string text, Func<Task> action, Control target)
        {
            var button = new Button { Name = name, Text = text, AutoSize = true }; button.Click += async (_, _) => { button.Enabled = false; try { await action(); } catch (Exception error) { status.Text = error.Message; } finally { button.Enabled = true; } }; target.Controls.Add(button); return button;
        }
        var activityPage = Page("Activities & session");
        var controls = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        controls.Controls.Add(new Label { Text = "Minutes from now", AutoSize = true, Padding = new(0,5,0,0) });
        controls.Controls.Add(sessionMinutes);
        ActionButton("SaveSessionWindow", "Set session", () => Run(new("SessionWindow", Text: commitments.Text, Amount: (long)sessionMinutes.Value)), controls);
        ActionButton("ClearSessionWindow", "Clear session", () => Run(new("SessionWindow")), controls);
        var refresh = new Button { Text = "Refresh locally", AutoSize = true };
        refresh.Click += (_, _) => activities.Text = ActivityReview.Describe(state, Now);
        controls.Controls.Add(refresh);
        activityPage.Controls.Add(activities);
        activityPage.Controls.Add(commitments);
        activityPage.Controls.Add(controls);
        ActionButton("SetSessionFocus", "Focus for this session", () => Run(new("Preference", Preference: new("Focus", (focus.SelectedItem as WeightedGoal)?.Id ?? "", Until: Now + 4 * 3600))), session);
        ActionButton("ClearSessionFocus", "Clear focus", () => Run(new("Preference", Preference: new("ClearFocus"))), session);
        ActionButton("MuteCompanion", "Mute for one hour", () => Run(new("Preference", Preference: new("Mute", Until: Now + 3600))), session);
        ActionButton("UnmuteCompanion", "Unmute", () => Run(new("Preference", Preference: new("Mute", Until: 0))), session); settings.Controls.Add(session);
        var dev = Stack(); Page("Development").Controls.Add(dev);
        foreach (var field in typeof(DevelopmentProfile).GetProperties())
        { dev.Controls.Add(TextLabel(System.Text.RegularExpressions.Regex.Replace(field.Name, "([a-z])([A-Z])", "$1 $2"))); var box = new TextBox { Name = "Development" + field.Name, Multiline = true, Height = 60, Width = 850, MaxLength = 2000, ScrollBars = ScrollBars.Vertical }; development.Add(field.Name, box); dev.Controls.Add(box); }
        ActionButton("SaveDevelopment", "Save development wishes", () => Run(new("Development", Development: new(development["DesiredCharacter"].Text, development["FutureRoles"].Text,
            development["FutureBuilds"].Text, development["ProfessionAmbitions"].Text, development["ReputationAmbitions"].Text, development["EconomicAmbitions"].Text, development["ServerRules"].Text))), dev);
        Page("Roadmap & gear").Controls.Add(roadmap);
        var rec = Page("Recommendations"); rec.Controls.Add(explanation); rec.Controls.Add(recommendations);
        var recActions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true }; rec.Controls.Add(recActions);
        string RecId() => (recommendations.SelectedItem as Choice)?.Id ?? throw new ProtocolException("Select a recommendation.");
        foreach (var action in new[] { "Accept", "Start", "Defer", "Dismiss", "Resolve", "ReportFailure" })
            ActionButton("Recommendation" + action, action == "Resolve" ? "Confirm complete" : action == "ReportFailure" ? "Report failed attempt" : action, () => Run(new("Recommendation." + action, RecId(), "Player selected " + action, Until: Now + 900)), recActions);
        ActionButton("RecommendationDestination", "Show destination", () => { var record = this.state.Strategy.Recommendations.Single(value => value.Id == RecId()); showDestination?.Invoke(record); return Task.CompletedTask; }, recActions);
        recommendations.SelectedIndexChanged += (_, _) =>
        {
            if (recommendations.SelectedItem is not Choice choice) return; var record = this.state.Strategy.Recommendations.Single(value => value.Id == choice.Id);
            explanation.Text = $"{record.Action}\r\n\r\nWhy: {record.Rationale}\r\n\r\nExpected result: {record.ExpectedOutcome}\r\nStatus: {record.Status}\r\nReason: {record.StateReason}\r\nPriority: {record.Priority}; urgency: {record.Severity}; confidence: {record.Confidence:0%}\r\nCreated: {Time(record.CreatedAt)}; expires: {Time(record.ExpiresAt)}\r\nGoals: {string.Join(", ", record.ObjectiveIds.Select(id => this.state.Objectives.Items.FirstOrDefault(value => value.Id == id)?.Definition.Title ?? id))}\r\n\r\nAlternatives considered:\r\n{string.Join("\r\n", record.AlternativeReasons)}\r\n\r\nSources:\r\n{string.Join("\r\n", record.Sources.Select(SourceText))}\r\n\r\nOutcome evidence:\r\n{JsonSerializer.Serialize(this.state.Strategy.Outcomes.Where(value => value.RecommendationId == record.Id), Protocol.Json)}";
        };
        var proposalPage = Page("Proposals"); proposalPage.Controls.Add(proposalDetail); proposalPage.Controls.Add(proposals);
        var proposalActions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true }; proposalPage.Controls.Add(proposalActions);
        foreach (var accept in new[] { true, false }) ActionButton(accept ? "AcceptProposal" : "RejectProposal", accept ? "Accept selected" : "Reject selected", () =>
        {
            var id = (proposals.SelectedItem as Choice)?.Id ?? throw new ProtocolException("Select a proposal.");
            var prefix = accept ? "Accept" : "Reject"; return Run(new(prefix + (id.StartsWith("preference:", StringComparison.Ordinal) ? "PreferenceProposal" : id.StartsWith("milestone:", StringComparison.Ordinal) ? "Milestone" : "Proposal"), id[(id.IndexOf(':') + 1)..], Scope: id.StartsWith("preference:", StringComparison.Ordinal) ? scope.SelectedItem!.ToString()! : "character"));
        }, proposalActions);
        proposals.SelectedIndexChanged += (_, _) => { if (proposals.SelectedItem is Choice choice) proposalDetail.Text = choice.Caption + "\r\n\r\n" + ProposalJson(choice.Id); };
        var reservePage = Page("Resources"); reservePage.Controls.Add(resources); reservePage.Controls.Add(reservations);
        var reserveActions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true }; reservePage.Controls.Add(reserveActions);
        var kind = new ComboBox { Name = "ReservationKind", DataSource = new[] { "Gold", "Item", "Gear" }, DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
        var item = new NumericUpDown { Name = "ReservationItemId", Minimum = 0, Maximum = int.MaxValue, Width = 110 };
        var amount = new NumericUpDown { Name = "ReservationAmount", Minimum = 1, Maximum = 1_000_000_000_000, Width = 130 };
        var purpose = new TextBox { Name = "ReservationPurpose", PlaceholderText = "Purpose (gold amounts in copper)", Width = 260, MaxLength = 2000 };
        reserveActions.Controls.Add(kind); reserveActions.Controls.Add(item); reserveActions.Controls.Add(amount); reserveActions.Controls.Add(purpose);
        ActionButton("AddReservation", "Reserve", () => Run(new("Reserve", "reserve:" + Guid.NewGuid().ToString("N"), purpose.Text, ItemId: (int)item.Value, Amount: (long)amount.Value, Kind: kind.SelectedItem!.ToString()!)), reserveActions);
        ActionButton("AcceptReservation", "Accept proposal", () => Run(new("AcceptReservation", (reservations.SelectedItem as Choice)?.Id ?? "")), reserveActions);
        ActionButton("ReleaseReservation", "Release", () => Run(new("ReleaseReservation", (reservations.SelectedItem as Choice)?.Id ?? "")), reserveActions);
        Page("Diagnostics").Controls.Add(diagnostics);
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new(8) };
        footer.Controls.Add(new Label { Text = "Profile scope", AutoSize = true }); footer.Controls.Add(scope);
        ActionButton("SaveGameplayProfile", "Save profile", () =>
        {
            var profile = balance.Profile with { Companion = (CompanionMode)companion.SelectedItem!, CompanionOverride = true,
                Adaptation = (PreferenceAdaptation)adaptation.SelectedItem!, AdaptationOverride = true,
                HardConstraints = constraints.Lines.Where(line => !string.IsNullOrWhiteSpace(line)).Select(line => line.Trim()).Distinct().ToList() };
            return Run(new("Profile", Profile: profile, Scope: scope.SelectedItem!.ToString()!));
        }, footer);
        ActionButton("UseSharedBalance", "Inherit shared balance", () => Run(new("UseSharedBalance")), footer);
        var close = new Button { Text = "Close", AutoSize = true, DialogResult = DialogResult.Cancel }; footer.Controls.Add(close); CancelButton = close;
        Controls.Add(tabs); Controls.Add(status); Controls.Add(footer);
        scope.SelectedIndexChanged += (_, _) => { if (!loading) Reload(); }; WowTheme.Apply(this); Reload();
    }
    private long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static string Time(long time) => time > 0 ? DateTimeOffset.FromUnixTimeSeconds(time).ToLocalTime().ToString("g") : "Unknown";
    private static string SourceText(StrategyProvenance source) => $"{source.Origin} · {Time(source.ObservedAt)} · applicable client context: {source.ClientKey}\r\n"
        + string.Join("\r\n", (source.Citations ?? []).Select(citation => citation.Title + ": " + citation.Url));
    private static TextBox Readonly(string name) => new() { Name = name, Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = true };
    private static FlowLayoutPanel Stack() => new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new(12) };
    private async Task Run(StrategyCommand command)
    {
        state = await save(state.CharacterId, expected, command); expected = StrategicOrchestrator.EditToken(state); Reload();
        status.Text = "Saved locally. Changes apply to the next requested assessment; no AI request was made.";
    }
    private string ProposalJson(string id)
    {
        if (id.StartsWith("preference:", StringComparison.Ordinal) && Profile.Proposals.FirstOrDefault(value => value.Id == id[11..]) is { } preference)
            return $"{preference.Reason}\r\nConfidence: {preference.Confidence:0%}\r\n\r\n" + string.Join("\r\n", preference.Weights.Select(pair =>
                $"{Profile.Goals.FirstOrDefault(goal => goal.Id == pair.Key)?.Title ?? pair.Key}: {Profile.Goals.FirstOrDefault(goal => goal.Id == pair.Key)?.Weight / 100m:0.00}% → {pair.Value / 100m:0.00}%"))
                + "\r\n\r\nEvidence:\r\n" + string.Join("\r\n", state.Strategy.Evidence.Where(value => preference.EvidenceIds.Contains(value.Id)).Select(value => $"{Time(value.ObservedAt)}: {value.Subject} — {value.Context}"));
        if (id.StartsWith("milestone:", StringComparison.Ordinal) && state.Strategy.Milestones.FirstOrDefault(value => value.Id == id[10..]) is { } milestone)
            return $"{milestone.Title}\r\n{milestone.Requirements}\r\nBenefit: {milestone.Benefit}\r\nReadiness: {StrategicDevelopment.Assess(state, milestone, Now).State}\r\n{milestone.Readiness}\r\nSource: {SourceText(milestone.Source)}";
        if (state.Strategy.Proposals.FirstOrDefault(value => value.Id == id[9..]) is not { } proposal) return "This proposal is no longer available.";
        if (proposal.Kind == "ObjectiveEdit" && JsonSerializer.Deserialize<ObjectiveCommand>(proposal.Description, Protocol.Json) is { } edit)
            return $"{edit.Action}: {edit.Definition?.Title ?? state.Objectives.Items.FirstOrDefault(value => value.Id == edit.ObjectiveId)?.Definition.Title}\r\n{edit.Definition?.Description}\r\n{proposal.Reason}\r\nAccepting applies this objective change locally; it does not request advice or perform a game action.";
        return proposal.Description + "\r\n\r\nWhy: " + proposal.Reason + "\r\nOriginal wording: " + proposal.SourceQuote;
    }
    private void Reload()
    {
        loading = true;
        try
        {
            var profile = Profile; balance.LoadProfile(profile); companion.SelectedItem = profile.Companion; adaptation.SelectedItem = profile.Adaptation;
            constraints.Text = string.Join(Environment.NewLine, profile.HardConstraints);
            selection.LoadSuggestions(profile.Goals.Select(goal => new GoalSuggestion(goal.Id, goal.Title, goal.OriginalText, "Goal", profile.Scope, goal.Origin,
                goal.OriginalText, "Current goal", false, goal.Rejected ? "Rejected" : "Selected") { Timing = goal.Timing, GoalType = goal.GoalType }));
            equipmentReview.Text = DevelopmentReview.Describe(state);
            exploration.Text = WorldProgress.Describe(state);
            production.Text = CompletionReview.Production(state, Now);
            collections.Text = CompletionReview.Collections(state);
            activities.Text = ActivityReview.Describe(state, Now);
            var activeSession = ActivityReview.Window(state, Now);
            commitments.Text = activeSession?.Commitments ?? "";
            sessionMinutes.Value = activeSession is null ? 45 : Math.Clamp((activeSession.EndsAt - Now + 59) / 60, 1, 720);
            var context = GameplayProgression.Context(state);
            var active = GoalPreferences.Effective(state);
            progression.Text = (context.Mode switch { "EndGame" => "End-game", "Levelling" => "Levelling", _ => "Waiting for a verified level cap" })
                + "\r\n\r\nCurrent planning priorities\r\n"
                + string.Join("\r\n", GameplayProgression.Balance(state).Select(row =>
                    active.Goals.First(g => g.Id == row.Id).Title + "  —  " + row.State
                    + (active.Goals.First(g => g.Id == row.Id).GoalType is { } type ? " · " + type : "")
                    + (row.RecordedOccurrences is int count ? $" · {count} recorded occurrences" : "")
                    + (row.State == "Active" ? $" ({row.PlanningWeight / 100m:0.##}%)" : "")))
                + "\r\n\r\nAutomatic adaptation can adjust unlocked goals after repeated play. Locked weights stay fixed. Set when to pursue a goal in Edit goal selection. "
                + "Both applies throughout the journey. Levelling pauses at the cap. ReachCap completes there. EndGame starts there. "
                + "Use Objectives for completion criteria, recurring goals and maintenance.\r\n" + ProgressionOverview.Trends(state, Now);
            focus.DataSource = GoalPreferences.Effective(state).Goals.Where(goal => !goal.Rejected).ToList();
            foreach (var field in typeof(DevelopmentProfile).GetProperties()) development[field.Name].Text = field.GetValue(state.Strategy.Development)?.ToString() ?? "";
            recommendations.DataSource = state.Strategy.Recommendations.OrderBy(record => RecommendationLifecycle.Terminal(record.Status)).ThenByDescending(record => record.CreatedAt)
                .Select(record => new Choice(record.Id, $"{record.Status} · {record.Action}")).ToList();
            proposals.DataSource = profile.Proposals.Select(value => new Choice("preference:" + value.Id, "Balance · " + value.Reason))
                .Concat(state.Strategy.Proposals.Where(value => value.Status == "Proposed").Select(value => new Choice("proposal:" + value.Id, value.Title)))
                .Concat(state.Strategy.Milestones.Where(value => value.Status == "Proposed").Select(value => new Choice("milestone:" + value.Id, "Milestone · " + value.Title))).ToList();
            reservations.DataSource = state.Strategy.Reservations.Select(value => new Choice(value.Id, $"{(value.Accepted ? "Reserved" : "Proposed")} · {value.Kind} {value.Amount} · {value.Purpose}")).ToList();
            var available = StrategicResources.Capture(state, Now); resources.Text = $"Carried copper: {available.CarriedCopper?.ToString() ?? "Unknown"}\r\nReserved: {available.GoldReserved}\r\nSpendable: {available.SpendableCopper?.ToString() ?? "Unknown"}\r\n\r\n" + string.Join("\r\n", available.Conflicts)
                + "\r\n\r\nCarried item availability:\r\n" + string.Join("\r\n", available.AvailableItems.Select(pair => $"Item {pair.Key}: {pair.Value} available; {available.ItemReservations.GetValueOrDefault(pair.Key)} reserved"));
            roadmap.Text = "Development milestones (forecasts are not current unlocks):\r\n\r\n" + string.Join("\r\n\r\n", state.Strategy.Milestones.Select(value => $"{value.Status}: {value.Title}\r\nRequirements: {value.Requirements}\r\nBenefit: {value.Benefit}\r\nReadiness: {value.Readiness}\r\nSource: {SourceText(value.Source)}"))
                + "\r\n\r\nPlanning horizons:\r\n" + string.Join("\r\n", state.Strategy.Plan?.Horizons.Select(value => $"{value.Horizon}: {value.Description} — {value.Condition}") ?? [])
                + "\r\n\r\nGear for current and future roles:\r\n" + string.Join("\r\n", state.Strategy.Gear.Select(value => $"Item {value.ItemId}: {value.Classification} ({value.Role}) — {value.Reason}"));
            diagnostics.Text = JsonSerializer.Serialize(new { state.Strategy.Metrics, state.Strategy.OpportunityDecisions, state.Strategy.Interventions, state.Strategy.Outcomes }, new JsonSerializerOptions(Protocol.Json) { WriteIndented = true });
        }
        finally { loading = false; }
    }
}
