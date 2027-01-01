using System.Diagnostics;
using AzerothAICompanion.Core;
namespace AzerothAICompanion.Bridge;

// Shared conversation surface; the production shell hosts it beside the always-visible map.
internal sealed class AdviceView : UserControl
{
    private readonly Label context = new() { Dock = DockStyle.Top, Height = 100, Padding = new Padding(18, 10, 18, 0) };
    private readonly WowReloadButton reloadAdvice = new() { Name = "ReloadAdvice", Dock = DockStyle.Right, Enabled = false };
    private readonly WowSpeakerButton sound = new() { Name = "AdviceSound", Dock = DockStyle.Right, Enabled = false };
    internal event Action<string, bool>? AdviceMuteChanged;
    internal event Action? NewAdviceSound;
    internal event Action<CharacterState>? RecommendationChosen;
    internal event Action<CharacterState>? FocusReset;

    internal void SetAdviceMuted(bool muted)
    {
        sound.Muted = muted;
        sound.AccessibleName = muted ? "Unmute advice sound" : "Mute advice sound";
        reloadTip.SetToolTip(sound, sound.AccessibleName + " for this character");
        sound.Invalidate();
    }
    private readonly WowReloadButton researchNavigation = new() { Name = "ResearchNavigation", Dock = DockStyle.Right,
        AccessibleName = "Research best navigation path",
        AccessibleDescription = "Researches a sourced navigation path for the current next steps using the selected provider.",
        Enabled = false, Visible = false };
    private readonly Label updateAge = new() { Name = "AdviceUpdateAge", AccessibleName = "Last advice update", Dock = DockStyle.Right,
        Width = 90, TextAlign = ContentAlignment.MiddleRight, Padding = new Padding(0, 0, 8, 0), AutoEllipsis = true };
    private readonly Label navigationAge = new() { Name = "NavigationUpdateAge", AccessibleName = "Last navigation update", AutoEllipsis = true };
    private readonly ToolTip reloadTip = new();
    private readonly TimeProvider clock;
    private readonly AdvicePanels panels;
    private readonly ItemTextLinks chatItems;
    private readonly ItemTextLinks navigationLinks;
    internal void ConnectMap(MapNameLinks map)
    {
        panels.ConnectMap(map);
        chatItems.MapLinks = navigationLinks.MapLinks = map;
        renderedMessages = renderedNavigation = null;
    }
    private ItemCatalog itemCatalog = ItemCatalog.Empty;
    private QuestCatalog questCatalog = QuestCatalog.Empty;
    private DestinationCatalog destinationCatalog = DestinationCatalog.Empty;
    private readonly ChatLogText advice = new() { Name = "GeneralChat", Dock = DockStyle.Fill, ReadOnly = true, DetectUrls = false,
        BorderStyle = BorderStyle.None, Font = new Font("Segoe UI", 10) };
    private bool showIntro = true;
    private const string ChatHelp = """
            ChatGPT help
            - /s or /say <message>   Tell the selected model (default)
            - /keep <message>   Save the original text as a note and send it
            - /update or /advice   Update advice
            - /nav or /navigation   Research navigation
            - /nav destination   Ask for a route in Chat
            - /recover or /recovery   Review recovery
            - /clear, /cls or /new   Clear this chat and keep notes
            - /create <name>   Open and switch to a new tab
            - /rename <name>   Rename this tab
            - /close or /exit   Close this tab
            - Right-click a tab to create a new window
            - /h or /help   Show this help
            Up and Down cycle through this tab's messages, commands and draft.
            Enter sends. Ctrl+Enter adds a line. Ctrl+V pastes an image.
            """;
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 1000 };
    private readonly CancellationTokenSource lifetime = new();
    private readonly System.Windows.Forms.Timer chatTyping = new() { Interval = 30 };
    private bool resourcesDisposed;
    private readonly ComboBox characters = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
    private readonly long openedAt;
    private Receipt? displayed;
    private sealed record DisplayedUpdate(string Revision, long AvailableAt);
    private readonly Dictionary<string, DisplayedUpdate> displayedAdviceUpdates = [];
    private readonly Dictionary<string, DisplayedUpdate> displayedNavigationUpdates = [];
    private sealed record ChatMessage(bool FromPlayer, string Text, bool SavedNote = false, ChatJourney? Journey = null,
        int ImageCount = 0, ChatObjectiveContext? Objective = null, bool NoteRequested = false, bool Local = false);
    private CharacterState? chatCharacterContext;
    internal event Action<ChatJourney>? ChatRouteRequested;
    internal Func<MapStopHelp, Task>? AskForStop { get; }
    private sealed record PendingChatNote(string CharacterId, ChatMessage Message, HashSet<string> ExistingNoteIds);
    private sealed class ChatSession
    {
        public readonly ChatWaitStatus Wait = new();
        public bool Sending;
        public string? WaitingFor;
        public string? Error;
        public ChatMessage? Pending;
        public PendingChatNote? Note;
        public bool Busy => Sending || WaitingFor is not null;
    }
    internal const string SavedNoteIndicator = "◆ Saved note";
    private readonly List<ChatMessage> messages = [];
    private readonly Func<string>? readModel;
    private readonly HashSet<string> seenReplies = [];
    private string selected = ObservationEngine.GeneralChat;
    private readonly Dictionary<(string Character, string Window), (string Text, string? Channel, ChatObjectiveContext? Objective, ChatImage[] Images)> drafts = [];
    private string? renderedHistory;
    private string? renderedMessages;
    private Action? refreshNow;
    internal PanelWorkspace? Workspace { get; }
    internal double ChatFraction => Workspace?.Current.SecondFraction ?? MapViewSettings.DefaultChatFraction;
    private Action<ToolStripMenuItem>? populateActions;
    private ToolStripMenuItem? researchAction;
    private Action? openSettings;
    internal event Action<string>? CharacterChanged;
    internal event Action? PanelLayoutChanged;
    private string? navigationCharacter;
    private NavigationPresentation? navigationPlan;
    private readonly WowDrawButton drawNavigation = new() { Name = "DrawNavigation" };
    internal event Action? NavigationRouteRequested;
    internal event Action<string,string>? CancelStepRequested;
    internal event Action<string,string,bool>? StepCompletionRequested;
    private readonly QuestBriefingPage? navigationPage;
    private readonly RichTextBox navigationText = new QuestBriefingText {Name="NavigationInstructions",Dock=DockStyle.Fill,ReadOnly=true,
        DetectUrls=false,BorderStyle=BorderStyle.None,Font=QuestTypography.Body(),TabStop=false};
    private string? renderedNavigation;
    private readonly TitleUpdateSpinner? navigationSpinner;
    private bool canResearch;
    internal void SetNavigation(string? characterId, NavigationPresentation plan,bool enabled=true,HearthstonePlanningContext? stone=null,
        bool canDrawProgression=false)
    {
        navigationCharacter=characterId; navigationPlan=plan;
        drawNavigation.Enabled=enabled && (plan.Paths.Count>0 || canDrawProgression)
            && characterId is not null && characterId!=ObservationEngine.GeneralChat;
        reloadTip.SetToolTip(drawNavigation, drawNavigation.Enabled ? "Draw on map — the progression route shown above."
            : plan.NeedsResearch ? "A verified road connection is missing. Research navigation to complete the map path."
            : "The map path is not available yet. Directions remain readable while navigation or position updates arrive.");
        if(Workspace is null) return;
        var visible=enabled && characterId is not null && characterId!=ObservationEngine.GeneralChat;
        researchNavigation.Enabled = visible && !plan.LocalOnly && selected == characterId && canResearch;
        if (visible) RenderNavigationReferences();
        UpdateNavigationAge();
    }
    private void RenderNavigationReferences()
    {
        if (navigationPlan is null || navigationCharacter != selected) return;
        var title = navigationPlan.Retained && !navigationPlan.DirectionsCurrent ? "Navigation (previous)" : "Navigation";
        var mapStatus = !navigationPlan.Retained && !navigationPlan.LocalOnly && !navigationPlan.Complete
            && !string.IsNullOrWhiteSpace(navigationPlan.Text)
            ? navigationPlan.Paths.Count == 0 ? "**Map path unavailable.**" : "**Map path incomplete.**" : "";
        var signature = navigationCharacter + ":" + title + ":" + mapStatus + ":" + navigationPlan.Text + ":" + destinationCatalog.Fingerprint
            + ":" + itemCatalog.Fingerprint + ":" + questCatalog.Fingerprint;
        if (renderedNavigation != signature)
        {
            if (navigationSpinner is not null) navigationSpinner.Title = title;
            MarkdownView.Set(navigationText, ReferenceBrackets.Format("# " + title + "\n\n"
                + (mapStatus.Length > 0 ? mapStatus + "\n\n" : "") + navigationPlan.Text,
                itemCatalog, questCatalog, destinationCatalog), questDialog: true);
            navigationLinks.Refresh(itemCatalog, questCatalog, destinationCatalog);
            renderedNavigation = signature;
        }
        if (!string.IsNullOrWhiteSpace(navigationPlan.Text))
            RecordDisplayed(displayedNavigationUpdates, selected, navigationPlan.UpdatedAt + ":" + navigationPlan.Text);
    }
    internal string SelectedCharacterId => selected;
    public AdviceView(Func<(Receipt? Recommendation, string Status)> read,
        Func<string, string, bool, Task<string>>? send = null, Func<string, DesktopReply?>? readReply = null,
        Func<List<CharacterState>>? states = null, Action? configure = null, Func<string, Task>? recover = null,
        Action<string>? showMap = null, bool compact = false,
        TimeProvider? timeProvider = null, Func<string, string, bool, Task<string>>? sendChat = null,
        Func<bool>? readWorkBusy = null, Func<AdviceWorkKind>? readWorkKind = null, Func<string?>? readWorkCharacter = null,
        Func<string>? readModel = null, Func<bool>? readAutomaticAdvice = null,
        Func<string, string, bool, IReadOnlyList<ChatImage>, Task<string>>? sendChatImages = null,
        Func<Image?>? readChatClipboardImage = null,
        Func<string, string, bool, IReadOnlyList<ChatImage>, ChatObjectiveContext?, Task<string>>? sendChatRequest = null, Func<string, ChatWindowCommand, Task>? changeWindow = null,
        Func<AdviceWorkKind, bool>? isRunning = null)
    {
        (string Character, string? Batch)? soundBaseline = null;
        clock = timeProvider ?? TimeProvider.System;
        openedAt = clock.GetUtcNow().ToUnixTimeSeconds();
        this.readModel = readModel;
        Dock = DockStyle.Fill;
        chatItems = new(advice);
        advice.AccessibleDescription = "Messages marked 'Saved note' are stored as persistent notes for the selected character and included in future advice, navigation research and Chat requests. Inline pencil Draw on map links restore that reply's journey locally. Select a link and press Enter to draw it.";
        navigationLinks = new(navigationText);
        panels = new(compact) { Dock = DockStyle.Fill };
        panels.CancelStepRequested += key => CancelStepRequested?.Invoke(selected,key);
        panels.StepCompletionRequested += (key,done) => StepCompletionRequested?.Invoke(selected,key,done);
        openSettings = configure;
        var toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, AutoSize = compact,
            Padding = new Padding(compact ? 6 : 14, 8, 6, 4) };
        characters.Items.Add(new CharacterChoice(ObservationEngine.GeneralChat, "General chat")); characters.SelectedIndex = 0;
        var settingsButton = new Button { Text = "Settings / Sign in", AutoSize = true };
        var update = new Button { Text = "Update Status", AutoSize = true };
        var recovery = new Button { Text = "Recovery…", AutoSize = true };
        var map = new Button { Text = "Map", AutoSize = true, Enabled = showMap is not null };
        toolbar.Controls.Add(characters); toolbar.Controls.Add(settingsButton); toolbar.Controls.Add(update); toolbar.Controls.Add(recovery);
        if (showMap is not null) toolbar.Controls.Add(map);
        else map.Dispose();
        map.Click += (_, _) => showMap?.Invoke(selected);
        settingsButton.Click += (_, _) => configure?.Invoke();
        var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18, 8, 18, 8) };
        var split = new SplitContainer { Dock = DockStyle.Fill, Size = new Size(1200, 500), SplitterDistance = 740,
            Panel1MinSize = 330, Panel2MinSize = 280 };
        var general = new ChatSurface { Name = "ChatLog", Dock = DockStyle.Fill, Padding = new Padding(3, 0, 2, 4) };
        var scrollRail = new ChatSurface { Dock = DockStyle.Right, Width = 18 };
        scrollRail.Controls.Add(new QuestScrollBar(advice, chat: true) { Dock = DockStyle.Fill });
        advice.ScrollBars = RichTextBoxScrollBars.None;
        general.Controls.Add(advice); general.Controls.Add(scrollRail);
        var chatNotice = new Label { Name = "ChatStatus", Dock = DockStyle.Bottom, Visible = false,
            AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft };
        general.Controls.Add(chatNotice);
        void ShowWait(ChatSession session, bool typingOnly = false)
        {
            var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
            chatNotice.Text = typingOnly ? session.Wait.Frame(now) : session.Wait.Text(now);
            chatTyping.Enabled = session.Wait.IsTyping;
        }

        split.Panel1.Controls.Add(general); split.Panel2.Controls.Add(panels); content.Controls.Add(split);
        var composerPanel = new ChatSurface { Dock = DockStyle.Bottom, Height = 32 };
        var composer = new ChatComposerTextBox { Name = "ChatInput", AccessibleName = "Message to AzerothAICompanion", Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.None,
            BorderStyle = BorderStyle.None, MaxLength = 20000, Font = new Font("Segoe UI", 10) };
        if (readChatClipboardImage is not null) composer.ReadClipboardImage = readChatClipboardImage;
        var attachments = new ChatImageAttachments();
        ChatObjectiveContext? objective = null;
        var objectiveAttachment = new ChatSurface { Name = "ChatObjectiveAttachment", Dock = DockStyle.Top, Height = 44, Visible = false };
        var objectiveLabel = new Label { Name = "ChatObjectiveLabel", Dock = DockStyle.Fill, AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft, Font = new Font("Segoe UI", 9) };
        var removeObjective = new Button { Name = "RemoveChatObjective", Text = "×", AccessibleName = "Remove objective from question",
            Dock = DockStyle.Right, Width = 28, FlatStyle = FlatStyle.Flat };
        objectiveAttachment.Controls.Add(objectiveLabel); objectiveAttachment.Controls.Add(removeObjective);
        var entry = new ChatSurface { Name = "ChatEntry", Framed = true, Dock = DockStyle.Fill, Padding = new Padding(10, 6, 10, 5) };
        // Keep the draft and caret stationary when the prefix appears under the pointer.
        var prefixSpace = new Panel { Dock = DockStyle.Left, Cursor = Cursors.IBeam };
        var channel = new Label { Name = "ChatChannel", Dock = DockStyle.Fill, Font = composer.Font, AutoEllipsis = true, Visible = false };
        prefixSpace.Controls.Add(channel);
        prefixSpace.Click += (_, _) => composer.Focus();
        channel.Click += (_, _) => composer.Focus();
        entry.Controls.Add(composer); entry.Controls.Add(prefixSpace);
        reloadTip.SetToolTip(composer, "Enter sends · Ctrl+Enter adds a line · Ctrl+V pastes images · /help lists commands");
        composerPanel.Controls.Add(entry); composerPanel.Controls.Add(objectiveAttachment); composerPanel.Controls.Add(attachments);
        void UpdateChannel()
        {
            var model = readModel?.Invoke() ?? "ChatGPT";
            channel.Text = composer.KeepNote ? "Keep note:" : $"Tell {model}:";
            prefixSpace.Width = Math.Min(Math.Max(0, entry.DisplayRectangle.Width / 2),
                TextRenderer.MeasureText(channel.Text, channel.Font).Width);
            channel.ForeColor = composer.ForeColor = composer.KeepNote ? ChatSurface.Note : ChatSurface.PlayerMessage;
            composer.AccessibleName = channel.Text;
            entry.Invalidate();
        }
        entry.SizeChanged += (_, _) => UpdateChannel();
        void RefreshPrefixVisibility(object? sender, EventArgs args)
        {
            channel.Visible = composer.TextLength > 0 || composer.Focused ||
                entry.ClientRectangle.Contains(entry.PointToClient(MousePosition));
            entry.Invalidate();
        }
        foreach (Control part in new Control[] { entry, prefixSpace, channel, composer })
        {
            part.MouseEnter += (_, _) => channel.Visible = true;
            part.MouseLeave += RefreshPrefixVisibility;
        }
        composer.GotFocus += RefreshPrefixVisibility;
        composer.LostFocus += RefreshPrefixVisibility;
        composer.TextChanged += RefreshPrefixVisibility;
        composer.CancelInput += () =>
        {
            composer.Channel = null;
            composer.Clear();
            UpdateChannel();
            advice.Focus();
        };
        void SizeComposer()
        {
            composerPanel.Height = entry.Padding.Vertical + composer.Font.Height * Math.Clamp(composer.GetLineFromCharIndex(composer.TextLength) + 1, 1, 4) + LogicalToDeviceUnits(2
                + (attachments.Snapshot().Length > 0 ? 68 : 0) + (objective is not null ? 44 : 0));
            composer.ScrollBars = composer.Lines.Length > 4 ? ScrollBars.Vertical : ScrollBars.None;
        }
        composer.TextChanged += (_, _) => { UpdateChannel(); SizeComposer(); };
        composer.Resize += (_, _) => SizeComposer();
        SizeComposer();
        attachments.VisibleChanged += (_, _) => SizeComposer();
        void SetObjective(ChatObjectiveContext? value)
        {
            objective = value;
            objectiveLabel.Text = value?.Label ?? "";
            objectiveLabel.AccessibleDescription = value?.Label;
            reloadTip.SetToolTip(objectiveLabel, value?.Label);
            objectiveAttachment.Visible = value is not null;
            SizeComposer();
        }
        removeObjective.Click += (_, _) => SetObjective(null);
        panels.StepQuestionRequested += value =>
        {
            if (value.CharacterId != selected || selected == ObservationEngine.GeneralChat) return;
            SetObjective(ChatObjectiveContext.Capture(value, selected, true));
            composer.Focus();
        };
        ChatHeader? header = null;
        var activeWindow = ChatWindow.Default.Id;
        if (compact)
        {
            navigationPage = new QuestBriefingPage { Dock = DockStyle.Fill, Padding = new Padding(22,20,18,18) };
            navigationPage.Controls.Add(new WowTextScrollPanel(navigationText));
            drawNavigation.Click += (_, _) => NavigationRouteRequested?.Invoke();
            reloadTip.SetToolTip(drawNavigation, "Draw on map — the progression route shown above.");
            panels.AddActions(reloadAdvice, updateAge, sound);
            var navigationActions = new QuestBriefingActions(researchNavigation, navigationAge, drawNavigation);
            navigationPage.Controls.Add(navigationActions);
            navigationSpinner = new(navigationPage, navigationText, "Navigation", "NavigationTitleSpinner");
            var chatPanel = new ChatSurface { Name = "ChatPanel", AccessibleName = "ChatGPT", Dock = DockStyle.Bottom };
            split.Panel1.Controls.Remove(general); split.Panel2.Controls.Remove(panels);
            content.Controls.Clear(); split.Dispose(); content.Dispose();
            chatPanel.Controls.Add(general);
            chatPanel.Controls.Add(composerPanel);
            context.Height = 86; context.Padding = new Padding(6, 5, 6, 0);
            context.Visible = false;
            toolbar.Visible = false;
            header = new ChatHeader { Dock = DockStyle.Top, Height = 26 };
            reloadTip.SetToolTip(header, "Right-click a tab to manage windows. Type /help for ChatGPT commands.");
            chatPanel.Controls.Add(header);
            Controls.Add(context); Controls.Add(toolbar);
            Workspace = new PanelWorkspace(this, panels, chatPanel,
                () => header.Height + composerPanel.Height + LogicalToDeviceUnits(76), reloadTip,
                () => PanelLayoutChanged?.Invoke());
            composerPanel.SizeChanged += (_, _) => Workspace.Arrange();
        }
        if (!compact)
        { Controls.Add(content); Controls.Add(composerPanel); Controls.Add(context); Controls.Add(toolbar); }
        Label? status = null;
        if (!compact)
        {
            var footer = new Panel { Name = "AdviceFooter", Dock = DockStyle.Bottom, Height = 55, Padding = new Padding(0, 3, 6, 3) };
            status = new Label { Name = "AdviceStatus", Dock = DockStyle.Fill, AutoEllipsis = true, Padding = new Padding(18, 10, 18, 5) };
            footer.Controls.Add(status); footer.Controls.Add(updateAge); footer.Controls.Add(sound); footer.Controls.Add(reloadAdvice); footer.Controls.Add(researchNavigation); Controls.Add(footer);
        }
        SetAdviceMuted(false);
        sound.Click += (_, _) =>
        {
            SetAdviceMuted(!sound.Muted);
            AdviceMuteChanged?.Invoke(selected, sound.Muted);
        };
        reloadTip.SetToolTip(reloadAdvice, "Update advice using the latest imported context");
        reloadTip.SetToolTip(researchNavigation, "Research the best navigation path for the current next steps");
        var waiting = new Dictionary<AdviceWorkKind, string>();
        var sending = new HashSet<AdviceWorkKind>();
        bool Running(AdviceWorkKind kind) => sending.Contains(kind) || (isRunning?.Invoke(kind)
            ?? (readWorkBusy?.Invoke() == true && (readWorkKind is null || readWorkKind() == kind)));
        bool Busy(AdviceWorkKind kind) => waiting.ContainsKey(kind) || Running(kind);
        var sessions = new Dictionary<(string Character, string Window), ChatSession>();
        ChatSession CurrentChat()
        {
            var key = (selected, activeWindow);
            if (!sessions.TryGetValue(key, out var session)) sessions.Add(key, session = new());
            return session;
        }
        string? lastError = null;
        string? lastNotice = null;
        ToolStripMenuItem? updateAction = null;
        bool reviewingRecovery = false;
        bool changingWindow = false;
        var histories = new Dictionary<(string Character, string Window), ChatInputHistory>();
        ChatInputHistory InputHistory()
        {
            var key = (selected, activeWindow);
            if (histories.TryGetValue(key, out var existing)) return existing;
            var history = new ChatInputHistory();
            foreach (var message in messages.Where(m => m.FromPlayer))
            {
                if (message.ImageCount > 0 && message.Text == ChatImages.ImageOnlyQuestion) continue;
                // Saved turns contain message bodies, so a literal slash must stay literal.
                history.Remember(new(message.Text, message.SavedNote ? "/keep" :
                    message.Text.StartsWith('/') ? "/say" : null));
            }
            histories.Add(key, history);
            return history;
        }
        string? sendingCharacter = null;
        composer.ImagePasted += image =>
        {
            if (CurrentChat().Sending) throw new ProtocolException("Wait for the current Chat reply before attaching another image.");
            attachments.AddImage(image); CurrentChat().Error = null; RefreshAdvice();
        };
        composer.PasteFailed += message => { CurrentChat().Error = message; RefreshAdvice(); };
        if (sendChatRequest is not null)
            AskForStop = stop => SubmitAsync(stop: stop);
        async Task SubmitAsync(string? question = null, MapStopHelp? stop = null)
        {
            var active = states?.Invoke().FirstOrDefault(state => state.CharacterId == selected);
            if (active?.Preferences.LlmRequestsEnabled == false) { RefreshAdvice(); return; }
            ChatObjectiveContext? find = null;
            if (stop is not null)
            {
                if (changingWindow || CurrentChat().Busy || active is null || active.ActiveChatWindow != activeWindow) return;
                find = stop.Resolve(active, clock.GetUtcNow().ToUnixTimeSeconds());
                if (find is null) return;
            }
            var chat = question is null;
            // A find request owns just the selected objective. Leave the entire composer draft in place.
            var fromComposer = chat && find is null;
            var text = stop?.Question(active!) ?? question ?? composer.Text;
            var sendingKind = NavigationRequests.IsNavigationOnly(question) ? AdviceWorkKind.Navigation : AdviceWorkKind.Advice;
            var handler = chat ? sendChat ?? send : send;
            if ((handler is null && (!chat || sendChatImages is null && sendChatRequest is null)) || (chat ? CurrentChat().Busy
                : reviewingRecovery || Busy(sendingKind))
                || string.IsNullOrWhiteSpace(text) && (!chat || attachments.Snapshot().Length == 0)) return;
            var requestCharacter = selected;
            var requestWindow = activeWindow;
            var images = fromComposer ? attachments.Snapshot() : [];
            var requestObjective = chat ? find ?? objective : null;
            var originalChannel = composer.Channel;
            var saveNote = fromComposer && composer.KeepNote && !string.IsNullOrWhiteSpace(text);
            var session = CurrentChat();
            if (chat) { session.Sending = true; session.Wait.Start(clock.GetUtcNow().ToUnixTimeMilliseconds()); }
            else { sendingCharacter = requestCharacter; reviewingRecovery = true; }
            characters.Enabled = false;
            if (chat) session.Error = null;
            else { lastNotice = null; lastError = null; }
            RefreshAdvice();
            try
            {
                if (requestObjective is not null && sendChatRequest is null)
                    throw new ProtocolException("Objective questions are unavailable in this viewer. Open the main application to ask about this step.");
                if (images.Length > 0 && sendChatImages is null && sendChatRequest is null)
                    throw new ProtocolException("Image attachments are unavailable in this viewer. Open the main application to send them.");
                if (!chat && question != ConversationHistory.UpdateAdviceQuestion && !Running(AdviceWorkKind.Advice)
                    && states?.Invoke().FirstOrDefault(s => s.CharacterId == requestCharacter)?.UncertainBatchId is not null)
                {
                    if (recover is not null) await recover(requestCharacter);
                    if (states?.Invoke().FirstOrDefault(s => s.CharacterId == requestCharacter)?.UncertainBatchId is not null)
                    {
                        if (selected == requestCharacter) lastError = "No new request was sent: recovery is still required. Pending changes are retained.";
                        return;
                    }
                }
                if (!chat) { reviewingRecovery = false; sending.Add(sendingKind); RefreshAdvice(); }
                if (chat)
                {
                    var message = new ChatMessage(true, text, NoteRequested: saveNote, ImageCount: images.Length, Objective: requestObjective);
                    session.Pending = message;
                    session.Note = saveNote ? new(requestCharacter, message,
                        states?.Invoke().FirstOrDefault(state => state.CharacterId == requestCharacter)?.PlayerNotes.Select(note => note.Id).ToHashSet()
                            ?? []) : null;
                    if (fromComposer) InputHistory().Remember(new(text, originalChannel));
                    messages.Add(message); RenderMessages();
                    if (fromComposer)
                    {
                        composer.Channel = null; composer.Clear(); UpdateChannel();
                        SetObjective(null);
                    }
                }
                var replyId = chat && sendChatRequest is not null
                    ? await sendChatRequest(requestCharacter, text, saveNote, images, requestObjective)
                    : chat && sendChatImages is not null
                    ? await sendChatImages(requestCharacter, text, saveNote, images)
                    : await handler!(requestCharacter, text, saveNote);
                if (chat)
                {
                    if (fromComposer && selected == requestCharacter && activeWindow == requestWindow)
                    {
                        attachments.ClearImages();
                        SizeComposer();
                    }
                    else if (fromComposer && drafts.TryGetValue((requestCharacter, requestWindow), out var draft))
                        drafts[(requestCharacter, requestWindow)] = draft with { Images = [] };
                    if ((selected != requestCharacter || activeWindow != requestWindow) &&
                        readReply?.Invoke(replyId) is { } completed)
                        session.Error = completed.Error;
                    else session.WaitingFor = replyId;
                }
                else if (selected != requestCharacter) return;
                else { waiting[sendingKind] = replyId; lastError = null; }
                if (question is not null) lastNotice = sendingKind == AdviceWorkKind.Navigation
                    ? "Navigation research requested. Waiting for the result…" : "Advice update requested. Waiting for the result…";
            }
            catch (Exception error)
            {
                if (selected != requestCharacter) return;
                if (chat)
                {
                    session.Error = error.Message;
                    if (!fromComposer) return;
                    if (activeWindow != requestWindow)
                    {
                        var key = (requestCharacter, requestWindow);
                        var draft = drafts.GetValueOrDefault(key);
                        if (string.IsNullOrEmpty(draft.Text) && draft.Channel is null)
                            drafts[key] = ("", null, draft.Objective ?? requestObjective, draft.Images ?? images);
                        return;
                    }
                    // Submitted text and channel are already available through Up in this tab.
                    if (composer.TextLength == 0 && composer.Channel is null && objective is null)
                        SetObjective(requestObjective);
                }
                else lastError = error is RecommendationRejectedException ? null : error.Message;
            }
            finally
            {
                if (chat)
                {
                    session.Sending = false;
                    session.Pending = null;
                }
                else { sending.Remove(sendingKind); reviewingRecovery = false; }
                if (!IsDisposed) { characters.Enabled = sending.Count == 0 && !sessions.Values.Any(s => s.Sending); RefreshAdvice(); }
            }
        }
        Task UpdateAdviceAsync() => SubmitAsync(ConversationHistory.UpdateAdviceQuestion);
        panels.RecommendationChosen += state => RecommendationChosen?.Invoke(state);
        panels.FocusReset += state => FocusReset?.Invoke(state);
        panels.ActivityRequested += async (id, request) =>
        {
            if (id != selected || !reloadAdvice.Enabled) return;
            panels.HideSessionMenu(id);
            await SubmitAsync(request);
        };
        panels.FocusRequested += async state =>
        {
            if (state.CharacterId != selected || !reloadAdvice.Enabled) return;
            using var dialog = new SessionFocusDialog(null, "What else would you like to focus on?");
            if (await dialog.ShowInsideAsync(this) == DialogResult.OK && selected == state.CharacterId && reloadAdvice.Enabled)
            {
                panels.HideSessionMenu(selected);
                await SubmitAsync(SessionActivity.Request(state, dialog.FocusText));
            }
        };
        update.Click += async (_, _) => await UpdateAdviceAsync();
        reloadAdvice.Click += async (_, _) => await UpdateAdviceAsync();
        researchNavigation.Click += async (_, _) => await SubmitAsync(NavigationRequests.Question);
        async Task RecoverAsync()
        {
            try { if (recover is not null) await recover(selected); lastError = null; }
            catch (Exception error) { lastError = error.Message; }
            if (!IsDisposed) RefreshAdvice();
        }
        recovery.Click += async (_, _) => await RecoverAsync();
        populateActions = menu =>
        {
            updateAction = new ToolStripMenuItem("Update advice", null, async (_, _) => await UpdateAdviceAsync())
                { Enabled = reloadAdvice.Enabled };
            menu.DropDownItems.Add(updateAction);
            researchAction=new ToolStripMenuItem("Research navigation", null,
                async (_, _) => await SubmitAsync(NavigationRequests.Question)) { Enabled = canResearch };
            menu.DropDownItems.Add(researchAction);
            menu.DropDownItems.Add("Recovery…", null, async (_, _) => await RecoverAsync());
        };
        void LocalMessage(string text)
        {
            messages.Add(new(false, text, Local: true));
            RenderMessages();
        }
        void SaveDraft(bool includeImages)
        {
            drafts[(selected, activeWindow)] = (composer.Text, composer.Channel, objective,
                includeImages ? attachments.Snapshot() : []);
        }
        void RestoreDraft()
        {
            var draft = drafts.GetValueOrDefault((selected, activeWindow));
            composer.Channel = draft.Channel;
            composer.Text = draft.Text ?? "";
            attachments.Restore(draft.Images ?? []);
            SetObjective(draft.Objective);
            UpdateChannel();
        }
        async Task ChangeWindowAsync(ChatWindowCommand command, bool fromInput = false)
        {
            if (changingWindow || command.Action is ChatWindowAction.Close or ChatWindowAction.Clear &&
                sessions.GetValueOrDefault((selected, command.Id))?.Busy == true)
            {
                LocalMessage("Wait for the current Chat action to finish before changing windows.");
                return;
            }
            if (changeWindow is null) { LocalMessage("Chat windows are unavailable in this viewer."); return; }
            var owner = selected;
            var previous = activeWindow;
            changingWindow = true;
            composer.ReadOnly = true;
            try
            {
                await changeWindow(owner, command);
                if (IsDisposed) return;
                if (command.Action is ChatWindowAction.Close or ChatWindowAction.Clear)
                {
                    drafts.Remove((owner, command.Id));
                    histories.Remove((owner, command.Id));
                    sessions.Remove((owner, command.Id));
                }
                if (owner != selected) return;
                if (fromInput) composer.Clear();
                if (command.Action == ChatWindowAction.Clear ||
                    command.Action == ChatWindowAction.Close && command.Id == previous)
                {
                    composer.Channel = null;
                    composer.Clear();
                    attachments.ClearImages();
                    SetObjective(null);
                    renderedHistory = null;
                    messages.Clear();
                }
                RefreshAdvice();
                if (command.Action == ChatWindowAction.Close) drafts.Remove((owner, command.Id));
                composer.Focus();
            }
            catch (Exception error)
            {
                if (!IsDisposed && owner == selected) LocalMessage(error.Message);
            }
            finally
            {
                changingWindow = false;
                if (!IsDisposed) composer.ReadOnly = false;
            }
        }
        if (header is not null) header.Requested += async command => await ChangeWindowAsync(command);
        composer.KeyDown += async (_, args) =>
        {
            if (args.KeyData is Keys.Up or Keys.Down)
            {
                if (changingWindow || InputHistory().Move(new(composer.Text, composer.Channel),
                    args.KeyCode == Keys.Up) is not { } entryText) return;
                args.SuppressKeyPress = true;
                composer.Channel = entryText.Channel;
                composer.Text = entryText.Text;
                composer.Select(composer.TextLength, 0);
                composer.ScrollToCaret();
                UpdateChannel();
                return;
            }
            if (args.KeyCode == Keys.Back && composer.TextLength == 0 && composer.Channel is not null)
            {
                args.SuppressKeyPress = true;
                composer.Channel = null;
                UpdateChannel();
                return;
            }
            if (args.KeyCode != Keys.Enter) return;
            args.SuppressKeyPress = true;
            if (changingWindow) return;
            if (args.Control) { composer.SelectedText = Environment.NewLine; return; }
            if (composer.Channel is not null || !composer.Text.StartsWith('/'))
            {
                if (composer.CanSend && (!composer.KeepNote || !string.IsNullOrWhiteSpace(composer.Text)))
                    await SubmitAsync();
                return;
            }
            InputHistory().Remember(new(composer.Text, null));
            var command = composer.Command;
            if (command is "/rename" or "/create")
            {
                var action = command == "/create" ? ChatWindowAction.Create : ChatWindowAction.Rename;
                await ChangeWindowAsync(new(action, activeWindow, composer.Text[command.Length..]), true);
                return;
            }
            if (NavigationRequests.HasChatDestination(composer.Text))
            {
                if (composer.CanSend) await SubmitAsync();
                return;
            }
            if (composer.Text.TrimEnd().Length != command.Length)
            {
                LocalMessage("Use /help for commands or /say to send literal text.");
                return;
            }
            switch (command)
            {
                case "/s": case "/say": case "/keep":
                    composer.Channel = command;
                    composer.Clear();
                    break;
                case "/h": case "/help":
                    composer.Clear();
                    LocalMessage(ChatHelp);
                    break;
                case "/clear": case "/cls": case "/new":
                    await ChangeWindowAsync(new(ChatWindowAction.Clear, activeWindow), true);
                    break;
                case "/close": case "/exit":
                    await ChangeWindowAsync(new(ChatWindowAction.Close, activeWindow), true);
                    break;
                case "/recover": case "/recovery":
                    composer.Clear();
                    await RecoverAsync();
                    break;
                case "/update": case "/advice": case "/nav": case "/navigation":
                    var navigation = command is "/nav" or "/navigation";
                    if (navigation ? !canResearch || selected == ObservationEngine.GeneralChat : !update.Enabled)
                    {
                        LocalMessage("This ChatGPT action is currently unavailable for this conversation.");
                        return;
                    }
                    composer.Clear();
                    if (navigation) await SubmitAsync(NavigationRequests.Question);
                    else await UpdateAdviceAsync();
                    break;
                default:
                    LocalMessage("Unknown command. Type /help for commands or /say to send literal text.");
                    break;
            }
        };
        characters.SelectedIndexChanged += (_, _) =>
        {
            var next = (characters.SelectedItem as CharacterChoice)?.Id ?? ObservationEngine.GeneralChat;
            if (next == selected) return; // A newly exported full name must not reset the conversation.
            SaveDraft(false);
            selected = next;
            soundBaseline = null;
            panels.ShowUpdateGlow(false);
            activeWindow = states?.Invoke().FirstOrDefault(s => s.CharacterId == selected)?.ActiveChatWindow ?? ChatWindow.Default.Id;
            RestoreDraft();
            waiting.Clear();
            messages.Clear(); displayed = null; seenReplies.Clear(); renderedHistory = null; renderedMessages = null; lastError = null; lastNotice = null;
            advice.Tag = null; showIntro = true;
            RefreshAdvice();
            CharacterChanged?.Invoke(selected);
        };
        void RefreshAdvice()
        {
            if (IsDisposed) return;
            var current = read();
            var known = states?.Invoke();
            CharacterState? activeState = null;
            if (known is not null)
            {
                foreach (var state in known.Where(s => s.CharacterId != ObservationEngine.GeneralChat))
                {
                    var choice = CharacterChoice.From(state);
                    var existing = characters.Items.Cast<CharacterChoice>().FirstOrDefault(item => item.Id == choice.Id);
                    if (existing is null) characters.Items.Add(choice);
                    else if (existing.Label != choice.Label) characters.Items[characters.Items.IndexOf(existing)] = choice;
                }
                var active = known.FirstOrDefault(s => s.CharacterId == selected);
                sound.Enabled = active is not null && selected != ObservationEngine.GeneralChat;
                header?.Display(active);
                if (active is not null && activeWindow != active.ActiveChatWindow)
                {
                    SaveDraft(true);
                    activeWindow = active.ActiveChatWindow;
                    RestoreDraft();
                    renderedHistory = null;
                    messages.Clear();
                }
                activeState = active;
                chatCharacterContext = active;
                if (active is not null)
                {
                    var updatedItems = ItemCatalog.From(active);
                    var updatedQuests = QuestCatalog.From(active);
                    var updatedDestinations = MapCatalog.Destinations(active);
                    var itemsChanged = itemCatalog.Fingerprint != updatedItems.Fingerprint || questCatalog.Fingerprint != updatedQuests.Fingerprint
                        || destinationCatalog.Fingerprint != updatedDestinations.Fingerprint;
                    itemCatalog = updatedItems;
                    questCatalog = updatedQuests;
                    destinationCatalog = updatedDestinations;
                    var last = active.LastAdviceBatchId is { } batch
                        ? active.Receipts.GetValueOrDefault(batch)?.Receipt
                        : active.Receipts.Values.Select(r => r.Receipt).Where(r => r.Advice is not null
                            && r.BatchId != active.Strategy.PendingPresentation?.BatchId)
                            .OrderByDescending(r => r.GeneratedAt).FirstOrDefault();
                    var chatHistory = ConversationHistory.Manual(active);
                    if (CurrentChat().Note is { } pending && pending.CharacterId == active.CharacterId
                        && active.PlayerNotes.Any(note => note.Text == pending.Message.Text && !pending.ExistingNoteIds.Contains(note.Id)))
                    {
                        var index = messages.FindIndex(message => ReferenceEquals(message, pending.Message));
                        var saved = pending.Message with { SavedNote = true };
                        if (CurrentChat().Pending == pending.Message) CurrentChat().Pending = saved;
                        if (index >= 0) { messages[index] = saved; RenderMessages(); }
                        CurrentChat().Note = null;
                    }
                    bool HasSavedNote(ConversationTurn turn) => turn.PlayerNoteId is not null
                        && active.PlayerNotes.Any(note => note.Id == turn.PlayerNoteId);
                    showIntro = !active.ChatHistoryCleared;
                    var signature = showIntro + ":" + PlayerSpeaker + ":" + readModel?.Invoke() + ":"
                        + System.Text.Json.JsonSerializer.Serialize(chatHistory.Select(turn => new { turn.Question,turn.Answer,
                            journeyId=turn.ChatJourney?.Id,savedNote = HasSavedNote(turn), turn.ImageCount, turn.ChatObjective,
                            routeEnabled=ChatJourneys.Current(active,turn.ChatJourney,clock.GetUtcNow().ToUnixTimeSeconds()) }), Protocol.Json);
                    if (signature != renderedHistory && (!CurrentChat().Sending || renderedHistory is null))
                    {
                        messages.Clear();
                        foreach (var turn in chatHistory)
                        {
                            messages.Add(new(true, turn.Question, HasSavedNote(turn), ImageCount: turn.ImageCount, Objective: turn.ChatObjective));
                            messages.Add(new(false, turn.Answer, Journey: turn.ChatJourney));
                        }
                        if (CurrentChat().Pending is { } pendingMessage) messages.Add(pendingMessage);
                        RenderMessages(); renderedHistory = signature; displayed = last;
                    }
                    // The durable intent marker also exists during a healthy in-flight request.
                    // Only the owning live work lane can suppress its recovery warning in this view.
                    var workOwnsCharacter = readWorkBusy?.Invoke() == true
                        && (readWorkCharacter is null || readWorkCharacter() == selected);
                    var displayedState = workOwnsCharacter || sending.Count > 0 && sendingCharacter == selected ? active with { UncertainBatchId = null } : active;
                    panels.Display(active.Advice, last?.Sources ?? [], active.Plan, displayedState,
                        navigationPlan: navigationCharacter == active.CharacterId ? navigationPlan : null);
                    if (active.AssessedAt > 0)
                        RecordDisplayed(displayedAdviceUpdates, selected, active.LastAdviceBatchId ?? active.AssessedAt.ToString(), active.AssessedAt);
                    else if (panels.DisplayedFallbackPlanRevision is { } revision)
                        RecordDisplayed(displayedAdviceUpdates, selected, $"local-plan:{revision}", revision);
                    // Track published batches even while muted. Restoring a character establishes a silent baseline.
                    var previous = soundBaseline;
                    soundBaseline = (selected, active.LastAdviceBatchId);
                    if (selected != ObservationEngine.GeneralChat && previous is { } prior && prior.Character == selected
                        && active.LastAdviceBatchId is { } published && published != prior.Batch)
                    {
                        panels.ShowUpdateGlow(true);
                        if (!sound.Muted) NewAdviceSound?.Invoke();
                    }
                    if (itemsChanged) { RenderMessages(); RenderNavigationReferences(); }
                    string Time(long value) => value == 0 ? "none" : DateTimeOffset.FromUnixTimeSeconds(value).ToLocalTime().ToString("g");
                    context.Text = (selected == ObservationEngine.GeneralChat ? "General chat — no character selected" : "Character: " + CharacterChoice.From(active).Label)
                        + "\nLast exported: " + Time(active.ExportedAt) + " • Imported: " + Time(active.ImportedAt)
                        + "\nLast AI assessment: " + Time(active.AssessedAt) + " • Context version: " + active.Version + " • Pending events: " + active.PendingEvents.Count
                        + "\n" + PriorityScheduling.Status(active, DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                        + (active.Telemetry is null ? "" : "\nAdvice uses saved context; current position is shown on the map.")
                        + ((active.UncertainBatchId is null || PriorityScheduling.DeferredLogout(active)) && active.ChatUncertainBatchId is null ? "" : " • Recovery required")
                        + (last is null ? "" : last.WebResearchPerformed ? " • Web research observed" : " • No web search observed for last reply");
                }
                else
                {
                    itemCatalog = ItemCatalog.Empty; questCatalog = QuestCatalog.Empty; destinationCatalog = DestinationCatalog.Empty;
                    chatItems.Refresh(itemCatalog, questCatalog, destinationCatalog);
                    panels.Display(null, []);
                    context.Text = selected == ObservationEngine.GeneralChat
                        ? "General chat — no character context required.\nChoose a character after importing a saved WoW export."
                        : "Waiting for saved character context.";
                }
            }
            else
            {
                if (current.Recommendation is { } receipt && receipt.BatchId != displayed?.BatchId) ShowRecommendation(receipt);
                if (displayed is null) context.Text = "General chat — character context is optional.";
            }
            if (renderedMessages is null) RenderMessages();
            foreach (var (sendingKind, waitingFor) in waiting.ToArray())
            {
                if (readReply?.Invoke(waitingFor) is not { } reply) continue;
                waiting.Remove(sendingKind); lastError = reply.Error;
                if (lastNotice is not null && reply.Error is null)
                {
                    var active = known?.FirstOrDefault(s => s.CharacterId == selected);
                    var completedNavigation = sendingKind == AdviceWorkKind.Navigation && active is not null
                        ? NavigationPlanner.Build(active, null, null, clock.GetUtcNow().ToUnixTimeSeconds()) : null;
                    lastNotice = reply.Recommendation is { Applied: false } stale ? stale.Text
                        : sendingKind == AdviceWorkKind.Navigation ? completedNavigation?.DirectionsCurrent == true
                            ? "Navigation advice updated for the current next steps."
                            : completedNavigation?.Complete == true
                            ? "Navigation updated for the captured next steps."
                            : navigationPlan?.Retained == true || completedNavigation?.Retained == true
                            ? "Navigation research returned; previous navigation is retained until a complete replacement is ready."
                            : "Navigation research returned; a complete map route is not yet available."
                        : active is not null && BriefingPresentation.From(active.Advice, active).AwaitingAssessment
                        ? "Advice updated for the captured context; newer changes are awaiting assessment."
                        : "Advice updated using the latest imported context.";
                }
                if (states is null && reply.Recommendation is not null) ShowRecommendation(reply.Recommendation);
            }
            var currentChat = CurrentChat();
            if (currentChat.WaitingFor is { } replyKey && readReply?.Invoke(replyKey) is { } chatReply)
            {
                currentChat.WaitingFor = null; currentChat.Error = chatReply.Error;
                if (states is null && chatReply.Recommendation is { } chatReceipt)
                { messages.Add(new(false, chatReceipt.Text, Journey: chatReceipt.ChatJourney)); RenderMessages(); }
            }
            var ownsWork = readWorkCharacter is null || readWorkCharacter() == selected;
            var sendingHere = sending.Count > 0 && sendingCharacter == selected;
            var reviewingHere = reviewingRecovery && sendingCharacter == selected;
            var workBusy = sendingHere || waiting.Count > 0 || readWorkBusy?.Invoke() == true && ownsWork;
            var chatting = currentChat.Busy;
            var chatError = currentChat.Error;
            var kind = readWorkKind?.Invoke() ?? AdviceWorkKind.None;
            if (kind == AdviceWorkKind.None && sendingCharacter == selected) kind = sending.Concat(waiting.Keys).FirstOrDefault();
            var activelyUpdating = !reviewingHere && (sendingHere || readWorkBusy?.Invoke() == true && ownsWork);
            // Durable intent is also present during a healthy request. Keep an unowned intent's
            // interruption/retry status visible after a failure or desktop restart.
            var backgroundRecovery = activeState?.UncertainBatchId is not null && !PriorityScheduling.DeferredLogout(activeState)
                && !reviewingHere && !sendingHere && waiting.Count == 0
                && !(readWorkBusy?.Invoke() == true && ownsWork);
            var chatRecovery = activeState?.ChatUncertainBatchId is not null && !chatting && !reviewingHere;
            var paused = activeState?.UncertainWorkKind == AdviceWorkKind.Navigation ? "Navigation" : "Advice";
            var llmEnabled = activeState?.Preferences.LlmRequestsEnabled != false;
            var reviewOnUpdate = llmEnabled && backgroundRecovery && readAutomaticAdvice?.Invoke() == true && !chatRecovery;
            var recoveryStatus = backgroundRecovery ? reviewOnUpdate
                ? paused + " interrupted · ChatGPT → " + (activeState!.UncertainWorkKind == AdviceWorkKind.Navigation ? "Research navigation" : "Update advice")
                : paused + " paused · ChatGPT → Recovery…" : null;
            panels.SetUpdating(activelyUpdating && Running(AdviceWorkKind.Advice));
            if (navigationSpinner is not null) navigationSpinner.Updating = activelyUpdating && Running(AdviceWorkKind.Navigation);
            var workText = AdviceWorkStatus.Text(kind);
            if (chatting && chatError is null) ShowWait(currentChat);
            else
            {
                chatTyping.Stop();
                chatNotice.Text = chatError ?? (chatRecovery ? "Chat paused · ChatGPT → Recovery…" : "");
            }
            chatNotice.Height = chatNotice.Font.Height * (chatError is null ? 1 : 2) + LogicalToDeviceUnits(4);
            chatNotice.ForeColor = chatError is null && !chatRecovery ? ChatSurface.Muted : WowTheme.Warning;
            chatNotice.Visible = chatNotice.Text.Length > 0;
            reloadTip.SetToolTip(chatNotice, chatting && chatError is null ? "Chat: Waiting for reply" : chatNotice.Text);
            if (status is not null)
            {
                var activity = reviewingHere ? "Reviewing recovery; no new request has been sent."
                    : workBusy ? workText : recoveryStatus ?? lastNotice ?? current.Status;
                if (recoveryStatus is not null && workBusy) activity += " · " + recoveryStatus;
                status.Text = !llmEnabled ? ObservationEngine.LlmDisabledMessage : lastError ?? activity;
                status.ForeColor = recoveryStatus is not null ? WowTheme.Warning : WowTheme.Text;
                status.AccessibleDescription = !llmEnabled || recoveryStatus is null ? status.Text : reviewOnUpdate
                    ? recoveryStatus + ". Previous guidance and pending changes are retained."
                    : paused + " is paused after an interrupted AI request. Choose ChatGPT → Recovery… to review the uncertain result before allowing another attempt. Pending game changes and previous advice are retained.";
                reloadTip.SetToolTip(status, status.AccessibleDescription);
            }
            UpdateChannel();
            composer.CanSend = llmEnabled && ((sendChat ?? send) is not null || sendChatImages is not null || sendChatRequest is not null) && !chatting;
            attachments.Enabled = !currentChat.Sending;
            var canRequest = llmEnabled && send is not null && !reviewingRecovery;
            update.Enabled = canRequest && !Busy(AdviceWorkKind.Advice);
            canResearch = canRequest && !Busy(AdviceWorkKind.Navigation);
            reloadAdvice.Enabled = update.Enabled;
            panels.EnableFocusChanges(update.Enabled);
            researchNavigation.Enabled = canResearch && navigationPlan?.LocalOnly != true
                && selected == navigationCharacter;
            if (updateAction is not null) updateAction.Enabled = update.Enabled;
            if (researchAction is not null) researchAction.Enabled = canResearch && selected!=ObservationEngine.GeneralChat;
            var showingAdvice = known is null || activeState is { AssessedAt: > 0 } || panels.DisplayedFallbackPlanRevision.HasValue;
            UpdateAge(updateAge, showingAdvice ? displayedAdviceUpdates.GetValueOrDefault(selected)?.AvailableAt ?? 0 : 0,
                "Last advice update");
            UpdateNavigationAge();
        }
        chatTyping.Tick += (_, _) =>
        {
            var session = CurrentChat();
            if (session.Busy && session.Error is null && session.Wait.IsTyping) ShowWait(session, typingOnly: true);
            else chatTyping.Stop();
        };
        refresh.Tick += (_, _) => RefreshAdvice();
        Load += (_, _) => RefreshAdvice();
        refreshNow = RefreshAdvice;
        refresh.Start();
        WowTheme.Apply(this);
        RefreshAdvice();
    }

    private void RecordDisplayed(Dictionary<string, DisplayedUpdate> updates, string characterId, string revision,
        long completedAt = 0)
    {
        if (updates.TryGetValue(characterId, out var previous) && previous.Revision == revision) return;

        // Restored advice predates this view. New results start aging when first rendered.
        var restored = previous is null && completedAt > 0 && completedAt < openedAt;
        updates[characterId] = new(revision, restored ? completedAt : clock.GetUtcNow().ToUnixTimeSeconds());
    }

    private void UpdateNavigationAge() => UpdateAge(navigationAge,
        navigationCharacter == selected && !string.IsNullOrWhiteSpace(navigationPlan?.Text)
            ? displayedNavigationUpdates.GetValueOrDefault(selected)?.AvailableAt ?? 0 : 0, "Navigation displayed since");

    private void UpdateAge(Label label, long assessedAt, string descriptionPrefix)
    {
        label.Text = (Workspace is null ? "Last update\n" : "Last update · ")
            + FormatAssessmentAge(assessedAt, clock.GetUtcNow().ToUnixTimeSeconds());
        var description = assessedAt is > 0 and <= 253402300799
            ? descriptionPrefix + ": " + TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(assessedAt), clock.LocalTimeZone).ToString("g")
            : "No completed update for this character.";
        label.AccessibleDescription = description;
        reloadTip.SetToolTip(label, description);
    }

    internal static string FormatAssessmentAge(long assessedAt, long now)
    {
        if (assessedAt is <= 0 or > 253402300799) return "Never";
        var seconds = Math.Max(0, now - assessedAt);
        return seconds < 5 ? "Just now" : DurationFormat.FromSeconds(seconds) + " ago";
    }

    internal void SelectCharacter(string id)
    {
        refreshNow?.Invoke();
        var choice = characters.Items.Cast<CharacterChoice>().FirstOrDefault(c => c.Id == id);
        if (choice is not null && choice.Id != selected) characters.SelectedItem = choice;
    }
    internal void PopulateActions(ToolStripMenuItem menu) => populateActions?.Invoke(menu);
    internal void OpenSettings() => openSettings?.Invoke();
    internal void ShowRecommendation(Receipt receipt)
    {
        if (!seenReplies.Add(receipt.CharacterId + ":" + receipt.SessionId + ":" + receipt.BatchId)) return;
        if (displayed is not null && displayed.CharacterId != receipt.CharacterId) messages.Clear();
        displayed = receipt;
        var label = characters.Items.Cast<CharacterChoice>().FirstOrDefault(item => item.Id == receipt.CharacterId)?.Label
            ?? (GameProduct.IsPlayer(receipt.CharacterId) ? "Character name unavailable" : receipt.CharacterId);
        context.Text = $"Character: {label} • Assessed context: {receipt.SnapshotVersion}\nGenerated {DateTimeOffset.FromUnixTimeSeconds(receipt.GeneratedAt).ToLocalTime():g}. In-game changes may be newer.";
        panels.Display(receipt.Advice, receipt.Sources);
        if (receipt.Applied && receipt.Purpose != RequestPurpose.Chat && receipt.Advice is not null)
            RecordDisplayed(displayedAdviceUpdates, receipt.CharacterId, receipt.BatchId, receipt.GeneratedAt);
        if (receipt.Purpose == RequestPurpose.Assessment) return;
        messages.Add(new(false, receipt.Text, Journey: receipt.ChatJourney));
        RenderMessages();
    }
    private string PlayerSpeaker => selected == ObservationEngine.GeneralChat ? "You"
        : characters.Items.Cast<CharacterChoice>().FirstOrDefault(item => item.Id == selected)?.Label ?? "Character name unavailable";

    private void RenderMessages()
    {
        while (messages.Count > 32) messages.RemoveAt(0);
        var text = string.Join("\n", messages.Select(message => message.Text));
        itemCatalog = itemCatalog.WithNamedLinks(text);
        questCatalog = questCatalog.WithNamedLinks(text);
        var signature = System.Text.Json.JsonSerializer.Serialize(new
        {
            showIntro, PlayerSpeaker, Model = readModel?.Invoke(), selected,
            Messages = messages.Select(message => new { message.FromPlayer, message.Text, message.SavedNote, message.NoteRequested, message.Local,
                message.ImageCount, message.Objective, Journey = message.Journey?.Id,
                RouteEnabled = message.Journey is { } journey && chatCharacterContext is { } state
                    && state.CharacterId == selected && ChatJourneys.Current(state, journey, clock.GetUtcNow().ToUnixTimeSeconds()) }),
            Items = itemCatalog.Fingerprint, Quests = questCatalog.Fingerprint, Destinations = destinationCatalog.Fingerprint
        }, Protocol.Json);
        if (signature == renderedMessages) return;
        advice.SuspendLayout();
        advice.Clear(); advice.Tag = null;
        var ranges = new List<(int Start, int Length, Color Color)>();
        var drawActions = new List<(int Anchor, int Length, string Title, bool Enabled, Action Apply)>();
        IEnumerable<ChatMessage> lines = showIntro ? messages.Prepend(new(false, ChatHelp, Local: true)) : messages;
        foreach (var message in lines)
        {
            if (advice.TextLength > 0) advice.AppendText("\n");
            if (message.FromPlayer && message.Objective is { } objective)
            {
                advice.SelectionColor = ChatSurface.Muted;
                advice.SelectionFont = advice.Font;
                advice.AppendText(objective.Label + "\n");
            }
            var start = advice.TextLength;
            if (message.Local)
            {
                advice.SelectionFont = advice.Font;
                advice.SelectionColor = Color.Yellow;
                advice.AppendText(message.Text);
                ranges.Add((start, advice.TextLength - start, Color.Yellow));
                continue;
            }
            var color = message.SavedNote || message.NoteRequested ? ChatSurface.Note : message.FromPlayer ? ChatSurface.PlayerMessage : ChatSurface.ModelMessage;
            advice.SelectionStart = advice.TextLength;
            advice.SelectionFont = advice.Font;
            advice.SelectionColor = color;
            var speaker = message.FromPlayer ? PlayerSpeaker : readModel?.Invoke();
            advice.AppendText($"[{(string.IsNullOrWhiteSpace(speaker) ? "Model" : speaker)}]: ");
            var body = message.FromPlayer ? message.Text : ReferenceBrackets.Format(itemCatalog.ResolveNames(message.Text),
                itemCatalog, questCatalog, destinationCatalog);
            MarkdownView.Append(advice, message.Journey is null ? body : body.TrimEnd(), color);
            if (message.FromPlayer && message.ImageCount > 0)
                advice.AppendText($"  [{message.ImageCount} attached image{(message.ImageCount == 1 ? "" : "s")}]");
            ranges.Add((start, advice.TextLength - start, color));
            if (message.FromPlayer && message.SavedNote)
            {
                var markerStart = advice.TextLength;
                using var markerFont = new Font(advice.Font.FontFamily, 8.5f);
                advice.SelectionFont = markerFont;
                advice.SelectionColor = WowTheme.Gold;
                advice.AppendText("  " + SavedNoteIndicator);
                ranges.Add((markerStart, advice.TextLength - markerStart, WowTheme.Gold));
            }
            if (!message.FromPlayer && message.Journey is { } journey)
            {
                advice.AppendText(" ");
                var anchor=advice.TextLength;
                advice.AppendMessageText(ChatLogText.DrawTag);
                drawActions.Add((anchor,advice.TextLength-anchor,journey.Title,chatCharacterContext is { } state
                    && state.CharacterId==selected && ChatJourneys.Current(state,journey,clock.GetUtcNow().ToUnixTimeSeconds()),
                    () => ChatRouteRequested?.Invoke(journey)));
            }
        }
        chatItems.Refresh(itemCatalog, questCatalog, destinationCatalog);
        foreach (var range in ranges)
        {
            advice.Select(range.Start, range.Length);
            advice.SelectionColor = range.Color;
        }
        advice.SelectionLength = 0;
        advice.SelectionStart = advice.TextLength; advice.ScrollToCaret();
        advice.SetMapActions(drawActions);
        if (showIntro && messages.Count == 0) { advice.Select(0, 0); advice.ScrollToCaret(); }
        advice.ResumeLayout();
        renderedMessages = signature;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !resourcesDisposed)
        {
            resourcesDisposed = true;
            lifetime.Cancel(); lifetime.Dispose(); refresh.Dispose(); chatTyping.Dispose(); reloadTip.Dispose();
            navigationPage?.Dispose();
            if(navigationAge.Parent is null) navigationAge.Dispose();
        }
        base.Dispose(disposing);
    }
}

