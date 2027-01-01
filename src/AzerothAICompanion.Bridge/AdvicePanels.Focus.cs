using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed partial class AdvicePanels
{
    internal event Action<CharacterState>? FocusReset;
    private sealed record FocusPage(string? DomainId = null, int Offset = 0);
    private readonly Dictionary<string, FocusPage> focusMenus = new(StringComparer.Ordinal);
    private readonly Button focusButton = new() { Name = "SessionFocusReminder", AutoEllipsis = true,
        UseMnemonic = false, Visible = false, Cursor = Cursors.Hand };
    internal ContextMenuStrip FocusMenu { get; } = new();
    internal void EnableFocusChanges(bool enabled)
    {
        focusButton.Enabled = enabled && openFocus is not null;
        if (!focusButton.Enabled && FocusMenu.Visible) FocusMenu.Close();
    }

    private Action? openFocus;
    private bool showFocusButton;

    private void InitializeFocusButton()
    {
        page.Controls.Add(focusButton);
        focusButton.BringToFront();
        FocusMenu.Items.Add("Reset focus", null, (_, _) => openFocus?.Invoke());
        focusButton.Click += (_, _) =>
        {
            if (focusButton.Tag is SessionActivity) FocusMenu.Show(focusButton, new Point(0, focusButton.Height));
            else openFocus?.Invoke();
        };
        page.SizeChanged += (_, _) => LayoutFocusButton();
        Disposed += (_, _) => FocusMenu.Dispose();
    }

    private void LayoutFocusButton()
    {
        var top = page.LogicalToDeviceUnits(showFocusButton ? 39 : 20);
        if (page.Padding.Top != top)
        {
            var padding = page.Padding;
            padding.Top = top;
            page.Padding = padding;
        }
        if (!showFocusButton) return;
        var width = Math.Min(Math.Max(0, page.ClientSize.Width - page.Padding.Horizontal),
            Math.Min(page.LogicalToDeviceUnits(320), focusButton.PreferredSize.Width + page.LogicalToDeviceUnits(10)));
        focusButton.Bounds = new(page.ClientSize.Width - page.Padding.Right - width, page.LogicalToDeviceUnits(9),
            width, page.LogicalToDeviceUnits(27));
    }

    private List<InlineTextAction> RenderFocusMenu(CharacterState? state, bool emptyPlan, IReadOnlyList<Citation> sources,
        ObjectivePlan? plan, NavigationPresentation? navigationPlan, string markdown, int insertAt)
    {
        var current = state is null ? null : SessionActivity.Current(state);
        var eligible = state is { Preferences.LlmRequestsEnabled: true, Preferences.NeedsOnboarding: false,
            Preferences.IsBankAlt: false } && state.CharacterId != ObservationEngine.GeneralChat;
        var ready = eligible && state!.UncertainBatchId is null && !PriorityScheduling.ContextPending(state)
            && !PriorityScheduling.IsUnloadedSnapshot(state);
        var id = state?.CharacterId ?? "";
        var browse = focusMenus.GetValueOrDefault(id);
        var ask = ready && current is null && !dismissedMenus.Contains(id) &&
            (browse is not null || emptyPlan || SessionMenu.IsOpening(state!));
        showFocusButton = eligible && !ask && (current is not null || dismissedMenus.Contains(id) || state!.AssessedAt > 0);
        if (FocusMenu.Visible && (!ready || !Equals(focusButton.Tag, state?.Activity))) FocusMenu.Close();
        focusButton.Tag = state?.Activity;
        focusButton.Text = current is null ? "Choose focus" : current + " ▾";
        focusButton.AccessibleName = current is null ? "Choose focus" : "Session focus: " + current + ". Show reset option.";
        if (actions is null) focusButton.Enabled = ready;
        focusButton.Visible = showFocusButton;
        LayoutFocusButton();
        openFocus = null;
        ActivityActions = [];
        if (state is null || !ready)
        {
            MarkdownView.Set(briefing, markdown, questDialog: true);
            return [];
        }

        void Redisplay(CharacterState latest)
        {
            Display(latest.Advice, sources, plan, latest, navigationPlan);
            briefing.Select(0, 0);
            briefing.ScrollToCaret();
        }
        openFocus = () =>
        {
            if (current is not null) FocusReset?.Invoke(state);
            dismissedMenus.Remove(id);
            focusMenus[id] = new();
            Redisplay(state with { Activity = null });
        };
        if (!ask)
        {
            MarkdownView.Set(briefing, markdown, questDialog: true);
            return [];
        }

        var rows = new List<(string Label, MapPoiSymbol Icon, string Hint, Action Click)>();
        void Navigate(FocusPage target)
        {
            focusMenus[id] = target;
            Redisplay(state);
        }
        void SelectFocus(string label) => ActivityRequested?.Invoke(id, SessionActivity.Request(state, label));
        var profile = GameplayProgression.Planning(state);
        var heading = SessionMenu.Prompt;
        if (browse?.DomainId is null)
        {
            var icons = new HashSet<MapPoiSymbol>();
            foreach (var choice in SessionMenu.Options(state))
            {
                var recommended = rows.Count == 0;
                var icon = Enum.Parse<MapPoiSymbol>(choice.Icon);
                if (!icons.Add(icon))
                {
                    icon = new[] { MapPoiSymbol.Objective, MapPoiSymbol.Book, MapPoiSymbol.Tower }.First(i => !icons.Contains(i));
                    icons.Add(icon);
                }
                var keepPlan = recommended && browse is null && SessionMenu.IsOpening(state);
                var hint = keepPlan ? "See your next steps." : "Ask for a new plan for this session.";
                if (choice.GoalBenefits is { Count: > 0 } benefits)
                {
                    var titles = benefits.Join(profile.Goals, b => b.GoalId, g => g.Id,
                        (b, g) => new { g.Title, Score = (long)g.Weight * b.Value })
                        .OrderByDescending(item => item.Score).Select(item => item.Title).Distinct().Take(2).ToList();
                    if (titles.Count > 0) hint = "Supports " + string.Join(" · ", titles) + "\n" + hint;
                }
                rows.Add((choice.Label + (recommended ? " (Recommended)" : ""), icon, hint, () =>
                {
                    if (!recommended) { ActivityRequested?.Invoke(id, choice.Request(state)); return; }
                    if (!keepPlan) { SelectFocus(choice.Label); return; }
                    HideSessionMenu(id);
                    RecommendationChosen?.Invoke(state);
                    Redisplay(state);
                    var steps = briefing.Text.IndexOf("Next steps", StringComparison.Ordinal);
                    if (steps >= 0) { briefing.Select(steps, 0); briefing.ScrollToCaret(); }
                }));
            }
            rows.Add(("Gameplay domains", MapPoiSymbol.Portal, "Browse domains and activities.", () => Navigate(new(""))));
            rows.Add(("Other", MapPoiSymbol.Pin, "Write your own focus.", () => FocusRequested?.Invoke(state)));
        }
        else
        {
            const int size = 5;
            var client = SqliteKnowledgeStore.ClientKey(state);
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var topics = GameplayCatalog.Elements.Where(e => e.ParentId is null &&
                !AdviceCoverage.Excluded(profile, e.ReviewKey) && GameplayCoverage.FocusTopic(client, e.Id, now))
                .ToLookup(e => e.DomainId);
            var domains = GameplayCatalog.Domains.Where(d => topics.Contains(d.Id)).ToList();
            var domain = domains.FirstOrDefault(d => d.Id == browse.DomainId);
            heading = domain?.Name ?? "Gameplay domains";
            var count = domain is null ? domains.Count : topics[domain.Id].Count();
            var offset = browse.Offset < count ? browse.Offset : 0;
            if (domain is null)
            {
                foreach (var item in domains.Skip(offset).Take(size))
                    rows.Add((item.Name, MapPoiSymbol.Book, "Choose an activity.", () => Navigate(new(item.Id))));
            }
            else
            {
                rows.Add(("Any activity", MapPoiSymbol.Objective, "Focus on " + domain.Name + ".", () => SelectFocus(domain.Name)));
                foreach (var topic in topics[domain.Id].Skip(offset).Take(size))
                {
                    var label = domain.Name + " — " + topic.Name;
                    rows.Add((topic.Name, MapPoiSymbol.Pin, "Update the plan for " + label + ".", () => SelectFocus(label)));
                }
            }
            if (offset + size < count)
                rows.Add(("More…", MapPoiSymbol.Portal, "Show more choices.", () => Navigate(browse with { Offset = offset + size })));
            var back = offset > 0 ? browse with { Offset = offset - size } : domain is null ? new FocusPage()
                : new FocusPage("", domains.IndexOf(domain) / size * size);
            rows.Add(("Back", MapPoiSymbol.Hearthstone, "Return to the previous list.", () => Navigate(back)));
        }

        const string dismiss = "Dismiss";
        var prompt = heading + "   " + dismiss;
        var menu = "\n\n" + prompt + "\n" + string.Join("\n", rows.Select(r => r.Label));
        MarkdownView.Set(briefing, markdown.Insert(insertAt, menu), questDialog: true);
        var text = briefing.Text;
        var start = text.IndexOf(prompt, StringComparison.Ordinal);
        if (start < 0) return [];
        var links = new List<InlineTextAction>();
        var next = start + prompt.Length;
        foreach (var row in rows)
        {
            var index = text.IndexOf("\n" + row.Label + "\n", next, StringComparison.Ordinal);
            if (index < 0) continue;
            links.Add(new(index + 1, row.Label.Length, row.Label, "session-focus:" + id + "/" + row.Label,
                row.Click, row.Hint, row.Icon));
            next = index + 1 + row.Label.Length;
        }
        ActivityActions = links;
        return [..links, new(start + prompt.Length - dismiss.Length, dismiss.Length, dismiss,
            "dismiss-session-menu:" + id, () => { HideSessionMenu(id); Redisplay(state); },
            "Hide these choices. Use Choose focus to bring them back.")];
    }
}
