using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class AdvicePanels : UserControl
{
    private static string ActionKey(string line)
    {
        var plain = System.Text.RegularExpressions.Regex.Replace(line.Trim(), @"^(?:\d+[.)]|[-*•])\s+", "");
        return System.Text.RegularExpressions.Regex.Replace(plain.Replace("**", ""), @"\s+", " ").TrimEnd(' ', '.');
    }

    internal event Action<string, string>? ActivityRequested;
    internal event Action<CharacterState>? FocusRequested;
    internal event Action<CharacterState>? RecommendationChosen;
    internal void HideSessionMenu(string id) => dismissedMenus.Add(id);
    // The map shell keeps this panel across character changes and game logins.
    private readonly HashSet<string> dismissedMenus = new(StringComparer.Ordinal);
    internal IReadOnlyList<InlineTextAction> ActivityActions { get; private set; } = [];
    internal event Action<string>? CancelStepRequested;
    internal IReadOnlyList<InlineTextAction> CancelStepActions { get; private set; } = [];
    private IReadOnlyList<RequestedStep> requests = [];
    internal event Action<string,bool>? StepCompletionRequested;
    internal event Action<ChatObjectiveContext>? StepQuestionRequested;
    private readonly List<(int Index,NextStepCheck Check)> checkboxes=[];
    internal IReadOnlyList<ExternalTextLink> StepInformationLinks { get; private set; } = [];
    internal IReadOnlyList<InlineTextAction> StepQuestionActions { get; private set; } = [];
    internal bool ActivateStepInformation(Point point) => itemLinks.ActivateAt(point);
    private void ToggleCheck(int index)
    {
        var item=checkboxes.FirstOrDefault(entry=>index>=entry.Index&&index<=entry.Index+1);
        if(item.Check is not null && item.Check.CompletionSource!="Observed")
            StepCompletionRequested?.Invoke(item.Check.Key,item.Check.CompletedAt is null);
    }
    private readonly RichTextBox briefing = new QuestBriefingText { Name = "QuestBriefing", AccessibleName = "Your next adventure",
        Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false, BorderStyle = BorderStyle.None,
        Font = QuestTypography.Body(), ScrollBars = RichTextBoxScrollBars.Vertical,
        TabStop = false, Cursor = Cursors.Arrow };
    private readonly Label provenance = new() { Dock = DockStyle.Fill, AutoEllipsis = true, Padding = new Padding(4), Font = new Font("Segoe UI", 8) };
    private readonly LinkLabel sourceButton = new() { Text = "Sources…", Dock = DockStyle.Right, Width = 70, TextAlign = ContentAlignment.MiddleCenter };
    private readonly LinkLabel startPlan = new() { Name = "PlanFirstSteps", Text = "Plan my first steps", Dock = DockStyle.Left,
        Width = 135, TextAlign = ContentAlignment.BottomLeft, Visible = false };
    private readonly LinkLabel strategyButton = new() { Name = "WhyThisPlan", Text = "Why this plan…", Dock = DockStyle.Right,
        Width = 110, TextAlign = ContentAlignment.MiddleCenter, Visible = false };
    private StrategicReview? strategy;
    private bool intentionsChanged;
    private readonly Panel sourceFooter;
    private readonly QuestBriefingPage page;
    internal void ShowUpdateGlow(bool show) => page.ShowUpdateGlow(show);
    private QuestBriefingActions? actions;
    private readonly TitleUpdateSpinner titleSpinner;
    internal void SetUpdating(bool updating) => titleSpinner.Updating = updating;
    internal void AddActions(Button button, Label age, Button sound)
    {
        actions = new(sound, age, button);
        sourceButton.Dock = DockStyle.Left;
        sourceButton.TextAlign = ContentAlignment.BottomLeft;
        actions.Details.Controls.Add(sourceButton);
        strategyButton.Dock = DockStyle.Left;
        strategyButton.TextAlign = ContentAlignment.BottomLeft;
        actions.Details.Controls.Add(strategyButton);
        actions.Details.Controls.Add(startPlan);
        startPlan.LinkClicked += (_, _) => button.PerformClick();
        button.EnabledChanged += (_, _) => startPlan.Enabled = button.Enabled;
        startPlan.Enabled = button.Enabled;
        // Keep the advice parchment free of status rows, including during errors and recovery.
        page.Controls.Add(actions);
        sourceFooter.Visible = false;
    }
    private IReadOnlyList<Citation> citations = [];
    private readonly ItemTextLinks itemLinks;
    internal void ConnectMap(MapNameLinks map) => itemLinks.MapLinks = map;
    private async void ShowSources()
    {
        using var dialog = CreateSourcesDialog();
        await dialog.ShowInsideAsync(this);
    }
    public AdvicePanels(bool compact = false, Action<Uri>? openReference = null)
    {
        itemLinks = new(briefing, openReference);
        briefing.TabStop=true;
        briefing.AccessibleDescription="Next steps checklist. Use Cancel to remove a requested step. Click a square to mark a step complete, or select its square and press Space. Checked steps distinguish game-confirmed and manual completion. Each trailing arrow opens step information in your browser; select an arrow and press Enter to open it. A search link is labelled on hover. The AI icon opens Chat with that objective attached; select it and press Enter to ask a question.";
        briefing.MouseClick+=(_,e)=>ToggleCheck(briefing.GetCharIndexFromPosition(e.Location));
        briefing.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Space){ToggleCheck(briefing.SelectionStart);e.Handled=true;e.SuppressKeyPress=true;}};
        briefing.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter&&itemLinks.ActivateSelection()){e.Handled=true;e.SuppressKeyPress=true;}};
        page = new QuestBriefingPage { Dock = DockStyle.Fill, Padding = new Padding(22, 20, 18, 18) };
        page.Controls.Add(new WowTextScrollPanel(briefing));
        titleSpinner = new(page, briefing, "Your next adventure", "AdviceTitleSpinner");
        sourceFooter = new Panel { Dock = DockStyle.Bottom, Height = compact ? 28 : 40 };
        provenance.Visible = !compact;
        sourceFooter.Controls.Add(provenance); sourceFooter.Controls.Add(sourceButton);
        sourceFooter.Controls.Add(strategyButton);
        sourceButton.LinkClicked += (_, _) => ShowSources();
        strategyButton.LinkClicked += async (_, _) => { using var dialog = CreateStrategyDialog(); await dialog.ShowInsideAsync(this); };
        Controls.Add(page); Controls.Add(sourceFooter);
        WowTheme.Apply(this);
        Display(null, []);
    }
    internal Form CreateSourcesDialog()
    {
        var dialog = new Form { Text = "Research sources", Size = new(650, 430), StartPosition = FormStartPosition.CenterParent };
        var links = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoScroll = true, Padding = new Padding(16), WrapContents = false };
        if (citations.Count == 0)
            links.Controls.Add(new Label { Text = "No public sources were attached to the displayed advice.", AutoSize = true,
                MaximumSize = new Size(580, 0), Margin = new Padding(3, 5, 3, 5) });
        foreach (var citation in citations)
        {
            var link = new LinkLabel { Text = citation.Title, AutoSize = true, MaximumSize = new Size(580, 0), Margin = new Padding(3, 5, 3, 5) };
            link.LinkClicked += (_, _) =>
            {
                if (Uri.TryCreate(citation.Url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true }); }
                    catch (Exception) { _ = EmbeddedDialogs.NotifyAsync(dialog, "The source could not be opened."); }
            };
            links.Controls.Add(link);
        }
        dialog.Controls.Add(links); WowTheme.Apply(dialog);
        return dialog;
    }
    internal Form CreateStrategyDialog()
    {
        var dialog = new Form { Text = "Why this plan", Size = new(720, 560), MinimumSize = new(480, 340),
            StartPosition = FormStartPosition.CenterParent };
        var paragraphs = new List<string> { "How your goals shape the displayed plan" };
        if (intentionsChanged) paragraphs.Add("Your intentions have changed since this plan was made. These are its original reasons.");
        foreach (var decision in strategy?.Goals ?? [])
        {
            var intention = strategy?.IntentSnapshot?.Intentions.FirstOrDefault(item => item.Id == decision.IntentionId);
            if (intention is null) continue;
            var status = decision.Disposition switch
            {
                "Advancing" => "Steps " + string.Join(", ", decision.AdviceSteps.Select(number => RequestedSteps.DisplayNumber(requests, number))),
                "Deferred" => "For later", "Blocked" => "Waiting", _ => "Session wish"
            };
            paragraphs.Add((intention.Scope == "session" ? "For this session: " : "Your goal: ") + intention.Text
                + "\r\n" + status + " — " + decision.Reason + "\r\nNext milestone: " + decision.NextMilestone
                + (string.IsNullOrWhiteSpace(decision.ReconsiderWhen) ? "" : "\r\nRevisit when: " + decision.ReconsiderWhen));
        }
        if (paragraphs.Count == 1) paragraphs.Add("No goal decisions were attached to this advice.");
        dialog.Controls.Add(new TextBox { Name = "StrategicPlanExplanation", Dock = DockStyle.Fill, Multiline = true,
            ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = new("Segoe UI", 11),
            Text = string.Join("\r\n\r\n", paragraphs), AccessibleName = "Reasons for the displayed plan" });
        WowTheme.Apply(dialog);
        return dialog;
    }
    private sealed record StepLocationLine(string Text, string Label, string Coordinates, MapPoi Source, MapPoi Target);

    internal static IEnumerable<string> FormatStepLocations(
        IEnumerable<(MapPoi Point, bool Approximate, AdviceLocationAvailability Availability)> points,
        Func<int, string> mapName, CharacterState? state = null) =>
        StepLocationLines(points, mapName, state).Select(line => line.Text);

    private static IEnumerable<StepLocationLine> StepLocationLines(
        IEnumerable<(MapPoi Point, bool Approximate, AdviceLocationAvailability Availability)> points,
        Func<int, string> mapName, CharacterState? state)
    {
        foreach (var group in points.GroupBy(location =>
            (location.Point.MapId, location.Point.X, location.Point.Y, location.Approximate,
                location.Availability, location.Point.QuestPhase)))
        {
            var (mapId, x, y, approximate, availability, _) = group.Key;
            var source = group.First().Point;
            var label = MainAdvice.LocationLabel(availability, approximate);
            var names = string.Join(" / ", group.Select(location => location.Point.Name).Distinct(StringComparer.OrdinalIgnoreCase));
            var precision = approximate ? "approx. " : "";
            var coordinates = FormattableString.Invariant($"({precision}{x * 100:0.0}, {y * 100:0.0})");
            yield return new($"**{label}**  {names} · {mapName(mapId)} {coordinates}", label, coordinates, source, source);
            if (state is null || !GameProduct.Retail(state) || approximate) continue;
            var atlas = RetailAtlas.For(state);
            foreach (var version in atlas.Versions(mapId))
            {
                if (atlas.ProjectAdviceLocation(state, source, version.MapId) is not { } target) continue;
                var location = FormattableString.Invariant($"({target.X * 100:0.0}, {target.Y * 100:0.0})");
                yield return new($"**Also on**  {mapName(version.MapId)} · {version.Label} {location}", "Also on", location,
                    source, source with { MapId = version.MapId, X = target.X, Y = target.Y });
                break;
            }
        }
    }

    private IEnumerable<InlineTextAction> LocationLinks(string text, int start, int end, int step,
        CharacterState owner, IEnumerable<StepLocationLine> notes)
    {
        foreach (var note in notes)
        {
            while (start < end)
            {
                var found = text.IndexOf('\n', start, end - start);
                var next = found < 0 ? end : found;
                var line = text.AsSpan(start, next - start).TrimEnd('\r');
                var offset = start + line.Length - note.Coordinates.Length;
                start = next + 1;
                // Resolve only the coordinate label of this step's generated location line.
                if (!line.StartsWith(note.Label + "  ", StringComparison.Ordinal) ||
                    !line.EndsWith(note.Coordinates, StringComparison.Ordinal)) continue;
                yield return new(offset, note.Coordinates.Length, note.Target.Name,
                    $"advice-location:{step}:{note.Source.Id}:{note.Source.QuestPhase}:{note.Target.MapId}",
                    () => itemLinks.MapLinks?.OpenAdviceLocation(owner, step, note.Source, note.Target),
                    "Show this step's location on the map.", TextLabel: true);
                break;
            }
        }
    }

    internal long? DisplayedFallbackPlanRevision { get; private set; }

    public void Display(AdviceSections? sections, IReadOnlyList<Citation> sources, ObjectivePlan? plan = null, CharacterState? state = null,
        NavigationPresentation? navigationPlan = null)
    {
        var presentation = BriefingPresentation.From(sections, state);
        requests = state?.RequestedSteps ?? [];
        if (state is { RequestedSteps.Count: > 0, Preferences.IsBankAlt:false })
        {
            sections = presentation.Advice with { NextSteps = RequestedSteps.Text(state) };
            presentation = presentation with { Advice = sections };
        }
        var items = ItemCatalog.From(state).WithNamedLinks(string.Join("\n", sections?.NextSteps, sections?.Quests, sections?.Professions, sections?.Gear, sections?.Inventory, sections?.Navigation));
        var quests = QuestCatalog.From(state).WithNamedLinks(string.Join("\n", sections?.NextSteps, sections?.Quests, sections?.Professions, sections?.Gear, sections?.Inventory, sections?.Navigation));
        var destinations = MapCatalog.Destinations(state, includeStepReferences: true);
        sections = presentation.Advice;
        strategy = sections.StrategicReview;
        if (state is not null && strategy?.IntentSnapshot?.CharacterId != state.CharacterId) strategy = null;
        var snapshot = strategy?.IntentSnapshot;
        strategyButton.Visible = snapshot is not null && strategy?.Goals.Count > 0
            && (state is null || snapshot.CharacterId == state.CharacterId);
        intentionsChanged = state is not null && snapshot is not null
            && snapshot.Revision != StrategicPlanning.Capture(state, DateTimeOffset.UtcNow.ToUnixTimeSeconds()).Revision;
        plan = state?.Preferences.IsBankAlt == true ? null : plan ?? state?.Plan;
        string Clean(string? value) => value?.Trim() == "[clear]" ? "" : AdviceFormat.DisplayText(items.ResolveNames(value ?? ""));
        var opening = Clean(QuestActions.NeutralAdvice(sections?.NextSteps ?? "", state));
        var requirements = "";
        DisplayedFallbackPlanRevision = null;
        if (opening.Length == 0 && plan?.Steps.Count > 0 &&
            (state is null || NextStepChecklist.UsesLocalPlan(state)))
        {
            if (state is null || state.AssessedAt == 0)
                requirements=string.Join("\n", plan.Steps.Where(step=>QuestActions.IsRequirementOnly(step,state)).Take(MainAdvice.Limit(state))
                    .Select(step=>"- "+QuestActions.StepLabel(step,state)));
            opening = string.Join("\n\n", plan.NumberedSteps(state).Select((step, i) =>
                $"{i + 1}. **{QuestActions.StepLabel(step, state)}**."));
            if (opening.Length > 0 || requirements.Length > 0) DisplayedFallbackPlanRevision = plan.UpdatedAt;
        }
        var steps = opening.Split('\n').Select(ActionKey).Where(key => key.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        string Additional(string text) => string.Join("\n", text.Split('\n').Where(line => !steps.Contains(ActionKey(line)))).Trim();
        requirements = Additional(Clean(requirements));
        var checks=state is null || state.Preferences.IsBankAlt ? [] : NextStepChecklist.Current(state,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var focus = checks.FirstOrDefault(check => check.CompletedAt is null);
        if(checks.Count>0) opening=System.Text.RegularExpressions.Regex.Replace(opening,@"(?m)^[ \t]*(\d+)[.)][ \t]+([^\r\n]*)",match=>
        {
            var number=int.Parse(match.Groups[1].Value);var check=checks.FirstOrDefault(item=>item.Number==number);
            var completed=state is null ? null : QuestActions.CompletedObjectiveLabel(state,check);
            return (check?.CompletedAt is null?"☐ ":"☑ ")+number+". "+(completed ?? match.Groups[2].Value);
        });
        opening = System.Text.RegularExpressions.Regex.Replace(opening, @"(?m)^(?:[☐☑] )?\d+[.)][^\r\n]+",
            match => match.Value.TrimEnd() + "\u00a0" + NextStepInformation.Icon + "\u00a0\u00a0" + NextStepInformation.AiIcon);
        var locationLines = new Dictionary<int, StepLocationLine[]>();
        if (state is not null)
        {
            var itinerary = ProgressionItineraries.For(state);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var locations = MainAdvice.StepLocations(state, now);
            var travel = TravelStepChecks.Checks(state, navigationPlan, now);
            var maps = locations.Count == 0 ? [] : MapCatalog.For(state);
            opening = System.Text.RegularExpressions.Regex.Replace(opening, @"(?m)^(?:[☐☑] )?(\d+)[.)][^\r\n]+", match =>
            {
                var number = int.Parse(match.Groups[1].Value);
                var action = itinerary.Actions.FirstOrDefault(action => action.Number == number);
                var notes = new List<string>();
                if (locations.TryGetValue(number, out var points))
                {
                    var lines = StepLocationLines(points,
                        mapId => maps.FirstOrDefault(candidate => candidate.Id == mapId)?.Name ?? "Unknown area", state).ToArray();
                    locationLines[number] = lines;
                    notes.AddRange(lines.Select(line => line.Text));
                }
                if (action is null) return match.Value + (notes.Count > 0 ? "\n\n" + string.Join("\n", notes) : "");
                if (checks.Any(check => check.Number == number && check.CompletedAt is not null)) return match.Value;
                var checkTravel = travel.TryGetValue(number, out var instruction) ? "  " + instruction : "";
                if (requests.Any(step => step.Id == action.Id))
                    return match.Value + "\u00a0\u00a0Cancel" + checkTravel + (notes.Count > 0 ? "\n\n" + string.Join("\n", notes) : "");
                if (focus?.Number == action.Number)
                {
                    if (!PriorityScheduling.ContextPending(state))
                    {
                        var progress = string.Join(" · ", QuestActions.Progress(state, action).Distinct().Take(3));
                        if (progress.Length > 0) notes.Add("**Progress**  " + progress);
                        foreach (var other in QuestActions.DeferredProgress(state).Take(2))
                            notes.Add("**Also progressed**  " + Clean(other));
                    }
                    var tip = Clean(action.Tip);
                    if (tip.Length > 0) notes.Add("**Tip**  " + tip);
                    if (!intentionsChanged && !PlayerObjectives.PlanChanged(state))
                    {
                        var outlook = Clean(action.Outlook);
                        if (outlook.Length > 0) notes.Add("**Looking ahead**  " + outlook);
                        else if (PlayerObjectives.StepGoals(state, action.Number).FirstOrDefault() is { } goal)
                            notes.Add("**Your goal**  " + Clean(goal));
                    }
                }
                if (action.Requirements.Any(requirement => requirement.Phase == "TurnIn") &&
                    !string.IsNullOrWhiteSpace(action.Condition) &&
                    !Clean(action.Text).Contains(Clean(action.Condition), StringComparison.OrdinalIgnoreCase))
                    notes.Insert(0, "**Before turning in**  " + Clean(action.Condition));
                notes.AddRange(action.Opportunities.Where(opportunity=>opportunity.RequiredSkillId==0||MapRelevance.HasProfession(state,opportunity.RequiredSkillId))
                    .Select(opportunity=>"Optional: "+Clean(opportunity.Text+" "+opportunity.Condition)));
                return match.Value+checkTravel+(notes.Count>0?"\n\n"+string.Join("\n",notes):"");
            });
        }
        var paragraphs = new List<string> { "# Your next adventure" };
        if (opening.Length > 0)
        {
            var heading = focus is null && checks.Count > 0 ? "Steps complete"
                : focus is not null && checks.Count > 1 ? $"Next steps · {focus.Number} of {checks.Count}" : "Next steps";
            paragraphs.Add("## " + heading + "\n\n" + opening);
        }
        if (sections?.Itinerary?.DeferredTravel is { Count: > 0 } deferred)
            paragraphs.Add("## Later, once the destination is verified\n\n"
                + string.Join("\n", deferred.Select(text => "- " + Clean(text))));
        foreach (var (heading, detail) in new[] {
            ("Quests", QuestActions.NeutralAdvice(sections?.Quests ?? "", state)),
            ("Professions", sections?.Professions), ("Gear", sections?.Gear), ("Inventory", sections?.Inventory) })
        {
            // Quest and profession notes explain selected actions and cannot stand in for a plan.
            if ((opening.Length == 0 || DisplayedFallbackPlanRevision.HasValue)
                && state is { AssessedAt: > 0 } && heading is "Quests" or "Professions") continue;
            var text = Additional(Clean(detail));
            if(heading=="Quests" && requirements.Length>0)
                text="Required items:\n"+requirements+(text.Length>0 ? "\n\n"+text : "");
            if (text.Length > 0) paragraphs.Add("## " + heading + "\n\n" + text);
        }
        if (state?.Preferences.IsBankAlt == true)
        {
            paragraphs.Clear();
            paragraphs.Add("# Bank alt");
            paragraphs.Add(string.IsNullOrWhiteSpace(sections?.Inventory)
                ? "Use **ChatGPT → Update advice** to review your stock." : Clean(sections.Inventory));
        }
        var canStart = paragraphs.Count == 1 && actions is not null && state is { AssessedAt: 0, Preferences.NeedsOnboarding: false,
            Preferences.LlmRequestsEnabled: true, UncertainBatchId: null } && state.CharacterId != ObservationEngine.GeneralChat
            && state.Sections.Count > 0 && !PriorityScheduling.ContextPending(state) && state.Strategy.PendingPresentation is null;
        startPlan.Visible = canStart;
        if (paragraphs.Count == 1) paragraphs.Add(state is null || state.CharacterId == ObservationEngine.GeneralChat
            ? "Choose a character to plan your adventure. You can also ask a question in Chat."
            : state.Sections.Count == 0 ? FirstCharacterTips.Reminder
            : state.Preferences.NeedsOnboarding ? "Open **Character → Preferences** and describe the adventure you want."
            : !state.Preferences.LlmRequestsEnabled ? "AI requests are off for this character."
            : PriorityScheduling.ContextPending(state) ? "Keep the collector visible while your character updates arrive."
            : state.Strategy.PendingPresentation is not null ? "Your plan is ready and will appear when your companion settings allow."
            : state.AssessedAt > 0 ? "No further steps just now. Ask in **Chat** if you have something in mind."
            : canStart ? "Choose **Plan my first steps** to get advice for this character. For a change of pace tonight, tell your companion in **Chat**."
            : "Choose **ChatGPT → Update advice** to plan your next steps.");
        var markdown = ReferenceBrackets.Format(string.Join("\n\n", paragraphs), items, quests, destinations);
        var rows = new List<(AdventureChoice Choice, string Text)>();
        var intro = "";
        var askFocus = false;
        if (state is { Preferences.LlmRequestsEnabled: true, Preferences.NeedsOnboarding: false }
            && state.CharacterId != ObservationEngine.GeneralChat && opening.Length > 0
            && (checks.Count == 0 || focus is not null) && requests.Count == 0
            && !intentionsChanged && !PriorityScheduling.ContextPending(state)
            && sections is not null)
        {
            if (Additional(sections.SessionOpening) is { Length: > 0 } benefit) intro = "\n\n" + ReferenceBrackets.Format(benefit, items, quests, destinations);
        }
        if (state is { Preferences.LlmRequestsEnabled: true, Preferences.NeedsOnboarding: false,
                UncertainBatchId: null } && state.CharacterId != ObservationEngine.GeneralChat
            && !dismissedMenus.Contains(state.CharacterId)
            && !PriorityScheduling.ContextPending(state) && !state.Preferences.IsBankAlt)
        {
            askFocus = opening.Length == 0 && state.AssessedAt > 0 && state.Strategy.PendingPresentation is null
                && !PriorityScheduling.IsUnloadedSnapshot(state) && SessionActivity.Current(state) is null
                && requests.Count == 0 && !intentionsChanged;
            if (!askFocus && SessionMenu.IsOpening(state))
            {
                foreach (var choice in SessionMenu.Options(state))
                    rows.Add((choice, rows.Count == 0 ? choice.Label + " (Recommended)" : choice.Label));
            }
        }
        const string dismiss = "Dismiss";
        var prompt = SessionMenu.Prompt + "   " + dismiss;
        if (rows.Count > 0) intro += "\n\n" + prompt + "\n" + string.Join("\n", rows.Select(r => r.Text)) + "\nOther";
        if (askFocus) intro += "\n\n" + prompt + "\nChoose a focus";
        markdown = markdown.Insert(paragraphs[0].Length, intro);
        MarkdownView.Set(briefing, markdown, questDialog: true);
        var activities = new List<InlineTextAction>();
        var offset = 0;
        var used = new HashSet<MapPoiSymbol>();
        var goals = rows.Count > 0 && state is not null ? GameplayProgression.Planning(state).Goals : [];
        foreach (var (choice, label) in rows)
        {
            var start = briefing.Text.IndexOf("\n" + label + "\n", offset, StringComparison.Ordinal) + 1;
            if (start == 0 || state is null) break;
            offset = start + label.Length;
            var recommended = activities.Count == 0;
            var icon = Enum.Parse<MapPoiSymbol>(choice.Icon);
            if (!used.Add(icon))
            {
                icon = new[] { MapPoiSymbol.Objective, MapPoiSymbol.Book, MapPoiSymbol.Tower, MapPoiSymbol.Pin, MapPoiSymbol.Quest }
                    .First(candidate => !used.Contains(candidate));
                used.Add(icon);
            }
            var request = choice.Request(state);
            var description = recommended ? "See your next steps." : "Ask for a new plan for this session.";
            if (choice.GoalBenefits is { Count: > 0 } benefits)
            {
                var titles = benefits.Join(goals, benefit => benefit.GoalId, goal => goal.Id,
                    (benefit, goal) => new { goal.Title, Score = (long)goal.Weight * benefit.Value })
                    .OrderByDescending(item => item.Score).Select(item => item.Title).Distinct().Take(2).ToList();
                if (titles.Count > 0) description = "Supports " + string.Join(" · ", titles) + "\n" + description;
            }
            activities.Add(new(start, label.Length, label, request, () =>
            {
                if (!recommended) { ActivityRequested?.Invoke(state.CharacterId, request); return; }
                HideSessionMenu(state.CharacterId);
                RecommendationChosen?.Invoke(state);
                Display(state.Advice, sources, plan, state, navigationPlan);
                var steps = briefing.Text.IndexOf("Next steps", StringComparison.Ordinal);
                if (steps < 0) return;
                briefing.Select(steps, 0);
                briefing.ScrollToCaret();
            }, description, icon));
        }
        if (rows.Count > 0 && state is not null && briefing.Text.IndexOf("\nOther\n", offset, StringComparison.Ordinal) is >= 0 and var other)
            activities.Add(new(other + 1, 5, "Other", SessionActivity.Request(state, ""),
                () => FocusRequested?.Invoke(state), "Describe another focus for this session.", MapPoiSymbol.Pin));
        if (askFocus && state is not null && briefing.Text.IndexOf("\nChoose a focus", StringComparison.Ordinal) is >= 0 and var choose)
            activities.Add(new(choose + 1, "Choose a focus".Length, "Choose a focus", SessionActivity.Request(state, ""),
                () => FocusRequested?.Invoke(state), "Describe your focus for this session.", MapPoiSymbol.Pin));
        ActivityActions = activities;
        var menuLinks = new List<InlineTextAction>(activities);
        var promptIndex = briefing.Text.IndexOf(prompt, StringComparison.Ordinal);
        if ((rows.Count > 0 || askFocus) && state is not null && promptIndex >= 0)
            menuLinks.Add(new(promptIndex + prompt.Length - dismiss.Length, dismiss.Length, dismiss,
                "dismiss-session-menu:" + state.CharacterId, () =>
                {
                    dismissedMenus.Add(state.CharacterId);
                    Display(state.Advice, sources, plan, state, navigationPlan);
                }, "Let your companion decide. Hide this question for this character until AzerothAICompanion restarts."));
        var originalActions = MainAdvice.Actions(sections?.NextSteps ?? "");
        var information = new List<ExternalTextLink>();
        var questions = new List<InlineTextAction>();
        var cancellations = new List<InlineTextAction>();
        // Resolve ranges after Markdown and reference brackets have produced the final native text.
        var displayed = briefing.Text;
        var headings = System.Text.RegularExpressions.Regex.Matches(displayed,
            @"(?m)^(?:[☐☑] )?(\d+)[.)][^\r\n]+" + NextStepInformation.Icon);
        for (var index = 0; index < headings.Count; index++)
        {
            var match = headings[index];
            var number = int.Parse(match.Groups[1].Value);
            if (state is not null && itemLinks.MapLinks is not null && locationLines.TryGetValue(number, out var lines))
            {
                var end = index + 1 < headings.Count ? headings[index + 1].Index : displayed.Length;
                menuLinks.AddRange(LocationLinks(displayed, match.Index + match.Length, end, number, state, lines));
            }
            var original = originalActions.FirstOrDefault(action => action.Number == number).Text
                ?? match.Value[(match.Groups[1].Index - match.Index + match.Groups[1].Length + 1)..].Trim().TrimEnd(NextStepInformation.Icon[0]).Trim();
            information.Add(NextStepInformation.Resolve(match.Index + match.Length - NextStepInformation.Icon.Length,
                original, items, quests, destinations, sources, GameProduct.Retail(state)));
            var start = match.Index + match.Length + 2;
            if (checks.FirstOrDefault(check => check.Number == number)?.Key is { } id && requests.Any(step => step.Id == id))
            {
                var cancel = start + NextStepInformation.AiIcon.Length + 2;
                if (cancel <= briefing.TextLength && briefing.Text.AsSpan(cancel).StartsWith("Cancel"))
                    cancellations.Add(new(cancel, 6, "Cancel requested step", id, () => CancelStepRequested?.Invoke(id)));
            }
            var objective = new ChatObjectiveContext(state?.CharacterId ?? "", number, original,
                NavigationNetworks.Fingerprint(sections?.NextSteps ?? opening), state?.AssessedAt ?? 0,
                [.. (checks.FirstOrDefault(check => check.Number == number)?.Requirements ?? []).Where(requirement => requirement.QuestId > 0)]);
            questions.Add(new(start, NextStepInformation.AiIcon.Length, "Ask AI about step " + number,
                objective.CharacterId + ":" + objective.AdviceFingerprint + ":" + objective.AssessedAt + ":" + number,
                () => StepQuestionRequested?.Invoke(objective)));
        }
        StepInformationLinks = information;
        StepQuestionActions = questions;
        CancelStepActions = cancellations;
        itemLinks.Refresh(items, quests, destinations, information, [..menuLinks, ..questions, ..cancellations]);
        checkboxes.Clear();var search=0;
        foreach(var check in checks)
        {
            var glyph=check.CompletedAt is null?'☐':'☑';var index=briefing.Text.IndexOf(glyph,search);
            if(index<0)break;checkboxes.Add((index,check));search=index+1;
        }
        citations = sources.Concat(navigationPlan?.Sources ?? []).DistinctBy(s => s.Url).ToList();
        sourceFooter.Visible = actions is null;
        provenance.Text = sources.Count == 0 ? "Advice uses imported observations." : "Research: " + AdviceFormat.DisplayText(string.Join(" · ", sources.Select(s => s.Title).Distinct()));
    }
}

// Actions belong to the paper they update, leaving no shared row beneath the tabs.
internal sealed class QuestBriefingActions : Panel
{
    private readonly Button button;
    private readonly Button? trailingButton;
    private readonly Label age;
    internal Panel Details { get; } = new();

    internal QuestBriefingActions(Button button, Label age, Button? trailingButton = null)
    {
        this.button = button; this.age = age; this.trailingButton = trailingButton;
        Dock = DockStyle.Bottom; Height = 32;
        button.Dock = DockStyle.None;
        age.Dock = DockStyle.None;
        age.Padding = Padding.Empty;
        age.TextAlign = ContentAlignment.BottomRight;
        Controls.Add(Details); Controls.Add(age); Controls.Add(button);
        if (trailingButton is not null)
        {
            trailingButton.Dock = DockStyle.None;
            Controls.Add(trailingButton);
        }
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        var side = LogicalToDeviceUnits(32);
        var right = ClientSize.Width;
        var top = Math.Max(0, ClientSize.Height - side);
        if (trailingButton is not null)
        {
            trailingButton.Bounds = new(Math.Max(0, right - side), top, side, side);
            right = trailingButton.Left - LogicalToDeviceUnits(4);
        }
        button.Bounds = new(Math.Max(0, right - side), top, side, side);
        var ageRight = Math.Max(0, button.Left - LogicalToDeviceUnits(8));
        var ageWidth = Math.Min(ageRight, LogicalToDeviceUnits(160));
        var ageHeight = LogicalToDeviceUnits(22);
        age.Bounds = new(ageRight - ageWidth, Math.Max(0, ClientSize.Height - ageHeight), ageWidth, ageHeight);
        Details.Bounds = new(0, 0, Math.Max(0, age.Left - LogicalToDeviceUnits(12)), ClientSize.Height);
        base.OnLayout(e);
    }
}

// One continuous reading surface, with native text selection and scrolling rather than input frames.
internal sealed class QuestBriefingPage : Panel
{
    private readonly System.Windows.Forms.Timer glow = new() { Interval = 33 };
    private readonly System.Diagnostics.Stopwatch glowClock = new();
    internal int GlowDurationMilliseconds => 4000;
    internal bool Glowing { get; private set; }
    internal void ShowUpdateGlow(bool show)
    {
        if (!show && !Glowing) return;
        glow.Stop();
        glowClock.Reset();
        Glowing = show;
        InvalidateGlow();
    }
    private int GlowDepth => Math.Min(LogicalToDeviceUnits(54), Math.Min(Width, Height) / 2);
    private void InvalidateGlow()
    {
        using var edges = new Region(ClientRectangle);
        var center = Rectangle.Inflate(ClientRectangle, -GlowDepth, -GlowDepth);
        if (center.Width > 0 && center.Height > 0) edges.Exclude(center);
        Invalidate(edges, true);
    }
    // GDI+ images cannot be drawn concurrently by controls on different UI threads.
    private readonly Lazy<Image> parchment = new(() =>
    {
        using var stream = typeof(QuestBriefingPage).Assembly.GetManifestResourceStream("QuestStyle.Parchment.png")
            ?? throw new InvalidOperationException("The embedded parchment is missing.");
        using var image = Image.FromStream(stream);
        return new Bitmap(image);
    });
    public QuestBriefingPage()
    {
        glow.Tick += (_, _) =>
        {
            if (glowClock.ElapsedMilliseconds >= GlowDurationMilliseconds) ShowUpdateGlow(false);
            else InvalidateGlow();
        };
        DoubleBuffered = true;
        // The stretched paper and inset border both change across the entire page on resize.
        ResizeRedraw = true;
    }
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            // Buffer the native Rich Edit and scrollbar together with the paper. Panel.DoubleBuffered
            // only buffers this panel; transparent child windows would otherwise expose each repaint.
            parameters.ExStyle |= 0x02000000; // WS_EX_COMPOSITED, scoped to this reading surface.
            return parameters;
        }
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.DrawImage(parchment.Value, ClientRectangle);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var outer = new Pen(WowTheme.Gold, 2);
        using var inner = new Pen(Color.FromArgb(157, 122, 67));
        if (Width < 10 || Height < 10) return;
        e.Graphics.DrawRectangle(outer, 1, 1, Width - 3, Height - 3);
        e.Graphics.DrawRectangle(inner, 5, 5, Width - 11, Height - 11);
        if (Glowing && Width > 24 && Height > 24)
        {
            // Start the countdown only when the border can actually be painted.
            if (!glow.Enabled) { glowClock.Restart(); glow.Start(); }
            DrawGlow(e.Graphics, ClientSize, GlowDepth, glowClock.Elapsed.TotalMilliseconds / GlowDurationMilliseconds);
        }
    }
    internal static void DrawGlow(Graphics graphics, Size size, int depth, double progress)
    {
        if (progress <= 0 || progress >= 1) return;
        // Three smooth pulses. Keep a faint violet rim between peaks and fade fully at both ends.
        var pulse = .5 - .5 * Math.Cos(3 * Math.Tau * progress);
        var fade = Math.Min(1, Math.Min(progress, 1 - progress) * 9);
        var intensity = (.2 + .8 * pulse) * fade;
        var radius = depth * (.45 + .55 * pulse);
        using var pen = new Pen(Color.Transparent);
        for (var i = 0; i < radius; i++)
        {
            var x = i / radius;
            var core = Math.Exp(-Math.Pow((x - .055) / .037, 2));
            var alpha = intensity * Math.Min(1, 1.25 * (1 - x) * (1 - x));
            pen.Color = Color.FromArgb((int)(255 * alpha), (int)(136 + 109 * core),
                (int)(16 + 183 * core), 255);
            graphics.DrawRectangle(pen, i, i, size.Width - 2 * i - 1, size.Height - 2 * i - 1);
        }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            glow.Dispose();
            if (parchment.IsValueCreated) parchment.Value.Dispose();
        }
        base.Dispose(disposing);
    }
}

// Native Rich Edit transparency retains selection, copying, accessibility and scrolling over the paper.
internal sealed class QuestBriefingText : RichTextBox
{
    internal event Action<Graphics>? PaintChoices;
    internal void DrawChoices(Graphics graphics) => PaintChoices?.Invoke(graphics);
    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= 0x20; // WS_EX_TRANSPARENT: paint the underlying parchment first.
            return parameters;
        }
    }
    protected override void OnVScroll(EventArgs e)
    {
        base.OnVScroll(e);
        Parent?.Invalidate(Bounds, true);
    }
    protected override void OnTextChanged(EventArgs e)
    {
        base.OnTextChanged(e);
        Parent?.Invalidate(Bounds, true);
    }
}
