using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed partial class MapForm : Form
{
    private readonly Func<List<CharacterState>> readStates;
    private readonly Func<string>? gameDirectory;
    private readonly Func<string?>? foreverArtworkDirectory;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action<string>? SelectInstallation { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Action? OpenWowSettings { get; set; }
    private readonly SqliteMapPreferencesStore preferences;
    private string? preferenceCharacter;
    private bool adviceMuted;
    private string? preferenceError;
    private string? artworkError;
    private string? retailArtworkBuild;
    private readonly Func<string, VisualLocationPacket?>? readVisual;
    private readonly Func<string>? visualStatus;
    private readonly Func<string,bool>? readGameDataReception;
    private readonly Func<string,VisualReceptionStatistics>? readReceptionStatistics;
    private readonly Func<string?>? readActiveCharacter;
    private readonly Func<string?>? takeLogin;
    private readonly Func<string, AdviceWorkKind>? readActiveWork;
    private readonly Func<bool>? readAutomaticAdvice;
    private readonly Func<string,string>? readWorkProgress;
    private string? lastDetectedCharacter;
    private readonly AdviceView? companion;
    private readonly Func<string, NavigationOptions, Task>? saveNavigationOptions;
    private readonly Func<string, CharacterPreferences, Task>? saveCharacterPreferences;
    private readonly Func<string, string, CharacterSetupContext, Task<Receipt>>? discussCharacterSetup;
    private readonly HashSet<string> setupOffered = [];
    private bool setupQueued;
    private bool setupOpen;
    private readonly ToolStripMenuItem characterMenu = new("Character");
    private readonly ComboBox characters = new() { Width = 190, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ComboBox maps = new() { Width = 210, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly ToolStripMenuItem follow = new("Follow player map") { Checked = true, CheckOnClick = true };
    private readonly MapCanvas canvas = new() { Dock = DockStyle.Fill };
    private readonly MapBreadcrumb breadcrumb = new();
    private readonly Dictionary<bool, string> lastMapCharacter = [];
    private readonly WowLocationButton playerLocation = new() { Visible = false, Name = "PlayerLocation", Dock = DockStyle.Right };
    private readonly Label mapTitle = new() { Dock = DockStyle.Left };
    private readonly Label mapReferenceNotice=new(){Name="PublicMapDataNotice",Dock=DockStyle.Bottom,Height=38,Padding=new(8,3,8,3),Visible=false};
    private MapHierarchy hierarchy = new([]);
    private readonly MapFollowObservation followObservation = new();
    private readonly AdvicePanels advice = new() { Dock = DockStyle.Fill };
    private readonly Label freshness = new() { Dock = DockStyle.Top, Height = 72, Padding = new Padding(12, 6, 12, 4) };
    private readonly Label coordinates = new() { Dock = DockStyle.Bottom, Height = 28, Padding = new Padding(2, 4, 10, 0) };
    private readonly Label gameDataIndicator = new GameDataReceptionIndicator { Name = "GameDataReception", Dock = DockStyle.Left,
        Width = 24, Padding = new(0,4,0,0),
        AccessibleName = "Game data reception", AccessibleRole = AccessibleRole.Indicator };
    private readonly Label tokenUsage = new() { Name = "TokenUsage", AutoSize = true, Dock = DockStyle.Right,
        Padding = new Padding(10, 4, 10, 0), TextAlign = ContentAlignment.TopRight, AccessibleName = "LLM token usage" };
    private readonly SqliteTokenUsageStore usageStore;
    private readonly Func<SubscriptionUsageStatus?>? readSubscriptionUsage;
    private readonly SelectedPoiView detail = new() { Dock = DockStyle.Fill };
    private readonly TextBox general = new() { Dock = DockStyle.Top, Height = 76, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None };
    private readonly Dictionary<string, ToolStripMenuItem> categories = [];
    private readonly Dictionary<string, ToolStripMenuItem> sources = [];
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    private readonly System.Windows.Forms.Timer visualPositionTimer = new() { Interval = 250 };
    private VisualLocationPacket? lastVisualPosition;
    private readonly System.Windows.Forms.Timer viewSaveTimer = new() { Interval = 400 };
    private readonly SplitContainer? split;
    private readonly Form poiDialog = new() { Name = "PoiDialog", Text = "Selected POI", ShowInTaskbar = false,
        StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, KeyPreview = true,
        ClientSize = new(490, 514), MinimumSize = new(340, 284) };
    private readonly Size defaultMinimumSize;
    private MapViewSettings? viewSettings;
    private MapViewSettings? defaultView;
    private bool viewReady;
    private List<MapPoi> allPoints = [];
    private PublicPoiSnapshot? publicPoiCache;
    private readonly string publicPoiDirectory;
    private readonly CancellationTokenSource publicPoiCancellation=new();
    private readonly ToolStripMenuItem updatePublicPois=new("Update maps and POIs from public sources…"){Name="UpdatePublicResources"};
    private readonly ToolStripMenuItem publicResourceStatus=new("Public resources: ready"){Name="PublicResourceStatus",Enabled=false};
    private readonly PublicResourceStartup? startupPublicResources;
    private readonly Func<PublicResourceComponent,CancellationToken,Task>? fetchStartupUpdate;
    private ComponentUpdatesForm? componentUpdates;
    private readonly QuestChainUpdates questUpdates;
    private readonly Func<HttpClient,CharacterState,IReadOnlyList<PublicPoiPage>,IProgress<string>,CancellationToken,Task<List<PublicComponentCheck>>>? checkPublicRevisions;
    private string assetRevision="Forever/" + PublicReferenceAssets.Revision;
    private readonly Dictionary<string,ToolStripMenuItem> instanceMenus=[];
    private readonly Func<HttpClient,CharacterState,IReadOnlyList<PublicPoiPage>,IProgress<string>,CancellationToken,Task<PublicMapUpdateCheck>>? checkPublicResources;
    private PlayerMapSnapshot snapshot = PlayerMapSnapshot.From(null);
    private CharacterState? character;
    private NavigationPresentation navigation = new(NavigationRoute.Empty(""), [], "", []);
    private readonly NavigationDisplay navigationDisplay;
    private readonly WowReloadButton refreshRoute = new(){Name="RefreshRoute",Dock=DockStyle.Right,AccessibleName="Refresh route locally"};
    private bool showingChatRoute;
    private readonly ToolStripMenuItem pathfinding = new("Enable pathfinding") { Checked=true };
    private bool savingNavigationStop;
    private readonly WowCloseButton fullScreenClose = new() { Name = "FullScreenClose", Visible = false };
    private int CloseButtonMargin => Math.Max(2, (int)Math.Round(3 * DeviceDpi / 96d));
    private readonly ToolTip closeTip = new();
    private bool updating;
    private bool fullScreen;
    private Rectangle normalBounds;
    private FormWindowState normalState;
    internal MapCanvas Canvas => canvas;
    internal string ConnectionDetails => freshness.Text + (preferenceError is null ? "" : "\n" + preferenceError);

    internal MapForm(Func<List<CharacterState>> readStates, string dataDirectory, string characterId,
        Func<string, VisualLocationPacket?>? readVisual = null, Func<string>? visualStatus = null, AdviceView? companion = null,
        Func<string,CharacterPreferences,Task>? saveCharacterPreferences = null,
        Func<string,NavigationOptions,Task>? saveNavigationOptions = null,
        Func<SubscriptionUsageStatus?>? readSubscriptionUsage = null,Func<string,bool>? readGameDataReception = null,
        Func<string?>? readActiveCharacter = null, Func<string,VisualReceptionStatistics>? readReceptionStatistics = null,
        bool useLocalRouting = true, Func<string, string, CharacterSetupContext, Task<Receipt>>? discussCharacterSetup = null,
        PublicResourceStartup? startupPublicResources=null,
        Func<HttpClient,CharacterState,IReadOnlyList<PublicPoiPage>,IProgress<string>,CancellationToken,Task<PublicMapUpdateCheck>>? checkPublicResources=null,
        Func<string,string,PlayerMemoryChange,Task>? saveMemoryReview=null,
        Func<HttpClient,CharacterState,IReadOnlyList<PublicPoiPage>,IProgress<string>,CancellationToken,Task<List<PublicComponentCheck>>>? checkPublicRevisions=null,
        Func<string, string, ObjectiveCommand, Task<CharacterState>>? saveObjective=null,
        Func<string, string, StrategyCommand, Task<CharacterState>>? saveStrategy=null,
        Func<string, AdviceWorkKind>? readActiveWork=null, Func<bool>? readAutomaticAdvice=null, Func<string,string>? readWorkProgress=null,
        Func<string?>? takeLogin=null, Func<string>? gameDirectory=null,
        Func<BridgeWorker.Registration>? beginRegistration=null,
        Func<PublicResourceComponent,CancellationToken,Task>? fetchStartupUpdate=null,
        Action<string>? openBrowser = null, Func<string?>? foreverArtworkDirectory = null)
    {
        this.gameDirectory = gameDirectory;
        this.foreverArtworkDirectory = foreverArtworkDirectory ?? gameDirectory;
        this.readStates = readStates; this.readVisual = readVisual; this.visualStatus = visualStatus; this.companion = companion;
        this.startupPublicResources=startupPublicResources;this.checkPublicResources=checkPublicResources;
        this.checkPublicRevisions=checkPublicRevisions;
        this.fetchStartupUpdate=fetchStartupUpdate;
        questUpdates=new(dataDirectory);
        publicPoiDirectory=dataDirectory;publicPoiCache=PublicNavigationData.Current?.Pois??PublicPoiUpdates.Load(dataDirectory);
        detail.PublicReferences=()=>GameProduct.Retail(character) ? [] : publicPoiCache?.Points??[];
        FormClosed+=(_,_)=>publicPoiCancellation.Cancel();
        navigationDisplay=new(useLocalRouting);
        this.readGameDataReception = readGameDataReception;
        this.readReceptionStatistics = readReceptionStatistics;
        this.readActiveCharacter = readActiveCharacter;
        this.takeLogin = takeLogin;
        this.readActiveWork = readActiveWork;
        this.readWorkProgress = readWorkProgress;
        this.readAutomaticAdvice = readAutomaticAdvice;
        RetiredMapPins.Clear(dataDirectory);
        preferences = new(dataDirectory);
        usageStore = new(dataDirectory);
        this.readSubscriptionUsage = readSubscriptionUsage;
        this.saveNavigationOptions = saveNavigationOptions;
        this.saveCharacterPreferences = saveCharacterPreferences;
        this.discussCharacterSetup = discussCharacterSetup;
        canvas.Gathering = pin => MapRelevance.Gathering(pin, character);
        canvas.Quest = pin => QuestDifficulty.Assess(pin, character);
        canvas.PoiTooltip = pin => MapPoiTooltip.Format(pin, character);
        Text = "AzerothAICompanion — World Map"; Size = new(1440, 920); MinimumSize = new(1050, 700);
        if (companion is not null) { Text = "AzerothAICompanion — Map & Chat"; Size = new(1520, 980); MinimumSize = new(1150, 760); }
        defaultMinimumSize = MinimumSize;
        Font = new("Segoe UI", 9); StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
        var menu = new MenuStrip { Dock = DockStyle.Top, Name = "MainMenu" }; MainMenuStrip = menu;
        var advancedActions = new ToolStripMenuItem();
        Disposed += (_, _) => advancedActions.Dispose();
        characterMenu.DropDownItems.Add(new ToolStripControlHost(characters));
        if (beginRegistration is not null)
            characterMenu.DropDownItems.Add("Add new character…", null, async (_, _) => await AddCharacterAsync(beginRegistration));
        if (saveCharacterPreferences is not null)
            characterMenu.DropDownItems.Add("Preferences…", null, (_, _) => OpenCharacterSetup());
        if(saveCharacterPreferences is not null) advancedActions.DropDownItems.Add("Character limits…",null,async (_,_)=>
        {
            if(character is null) return;
            var selected=character;
            using var dialog=new CharacterPreferencesDialog(selected);
            if(await dialog.ShowInsideAsync(this)!=DialogResult.OK) return;
            try {await saveCharacterPreferences(selected.CharacterId,dialog.Value); RefreshMap();}
            catch(Exception error) {_ = EmbeddedDialogs.NotifyAsync(this,error.Message,"Character preferences");}
        });
        var mapMenu = new ToolStripMenuItem("Map");
        advancedActions.DropDownItems.Add("Progression overview…", null, async (_, _) =>
        {
            if (character is null || character.CharacterId == ObservationEngine.GeneralChat) return;
            using var overview = new ProgressionOverviewForm(character, readStates);
            await overview.ShowInsideAsync(this);
        });
        if (saveStrategy is not null) advancedActions.DropDownItems.Add("Gameplay profile…", null, async (_, _) =>
        {
            if (character is null) return;
            using var dialog = new GameplayProfileForm(character, saveStrategy, record =>
            {
                var pin = ResearchMapPins.ForPlan(character, DateTimeOffset.UtcNow.ToUnixTimeSeconds())
                    .FirstOrDefault(pin => record.DestinationKeys.Contains(pin.Id) || record.DestinationKeys.Contains(pin.ItineraryKey ?? ""));
                if (pin is null) return;
                ShowMap(pin.MapId); canvas.FocusPoi(pin); detail.Display(pin, character); ShowPoiDialog();
            }); await dialog.ShowInsideAsync(this); RefreshMap();
        });
        if (saveObjective is not null) advancedActions.DropDownItems.Add("Objectives…", null, async (_, _) =>
        {
            if (character is null) return;
            using var dialog = new PlayerObjectivesForm(character, saveObjective); await dialog.ShowInsideAsync(this); RefreshMap();
        });
        if(saveMemoryReview is not null)advancedActions.DropDownItems.Add("Player memory…",null,async(_,_)=>
        {
            if(character is null)return;var selected=character;
            using var dialog=new PlayerMemoryReviewForm(selected);if(await dialog.ShowInsideAsync(this)!=DialogResult.OK||dialog.Change is null)return;
            try{await saveMemoryReview(selected.CharacterId,dialog.Expected,dialog.Change);RefreshMap();}
            catch(Exception error){_ = EmbeddedDialogs.NotifyAsync(this,error.Message,"Player memory");}
        });
        if (advancedActions.DropDownItems.Count > 0) characterMenu.DropDownItems.Add("Advanced settings…", null, async (_, _) =>
        {
            using var dialog = new AdvancedCharacterSettingsDialog(advancedActions.DropDownItems.Cast<ToolStripItem>().Select(item => item.Text ?? "").ToList());
            if (await dialog.ShowInsideAsync(this) == DialogResult.OK)
                advancedActions.DropDownItems.Cast<ToolStripItem>().Single(item => item.Text == dialog.SelectedAction).PerformClick();
        });
        mapMenu.DropDownItems.Add(new ToolStripControlHost(maps)); mapMenu.DropDownItems.Add(follow);
        foreach (var kind in new[] { "Dungeon", "Raid" })
        {
            var instances = new ToolStripMenuItem(kind == "Raid" ? "Raids" : "Dungeons");
            instanceMenus[kind]=instances;
            foreach (var group in InstanceMapCatalog.Maps.Where(m => m.Instance!.Kind == kind).GroupBy(m => m.Instance!.Slug)
                .OrderBy(g => g.First().Instance!.Name))
            {
                var first = group.OrderBy(m => m.Instance!.Floor).First();
                instances.DropDownItems.Add(first.Instance!.Name, null, (_, _) => ShowMap(first.Id));
            }
            mapMenu.DropDownItems.Add(instances);
        }
        var viewMenu = new ToolStripMenuItem("View");
        menu.Items.Add(characterMenu);
        menu.Items.Add(viewMenu);
        var wowMenu = new ToolStripMenuItem("WoW");
        wowMenu.DropDownItems.Add("Settings…", null, (_, _) => OpenWowSettings?.Invoke());
        menu.Items.Add(wowMenu);
        viewMenu.DropDownItems.Add(mapMenu);
        void Command(string text, Action action)
        {
            mapMenu.DropDownItems.Add(text, null, (_, _) => action());
        }
        Command("Reset zoom", canvas.ResetZoom); Command("Show player map", ShowPlayerLocation);
        Command("Fishing catch references…", async () =>
        {
            var owner = character?.CharacterId;
            using var dialog = new FishingCatalogueForm((maps.SelectedItem as MapDefinition)?.Id,
                id => { if (owner == character?.CharacterId) ShowMap(id); }, character,publicPoiDirectory);
            await dialog.ShowInsideAsync(this);
        });
        var roads = new ToolStripMenuItem("Preview Retail roads (Shift+click two points)") { CheckOnClick = true };
        mapMenu.DropDownItems.Add(roads);
        mapMenu.DropDownOpening += (_, _) =>
        {
            roads.Visible = RetailRoads.For(character, (maps.SelectedItem as MapDefinition)?.Id) != null;
            roads.Checked = canvas.RoadsVisible;
        };
        roads.Click += (_, _) => canvas.SetRoads(roads.Checked ? RetailRoads.For(character,
            (maps.SelectedItem as MapDefinition)?.Id) : null, character?.CharacterId);
        var materials = new ToolStripMenuItem("Retail gathering, fishing and vendors…");
        mapMenu.DropDownItems.Add(materials);
        mapMenu.DropDownOpening += (_, _) => materials.Visible = GameProduct.Retail(character);
        materials.Click += async (_, _) =>
        {
            if (!GameProduct.Retail(character)) return;
            var owner = character?.CharacterId;
            using var dialog = new RetailMaterialsForm(publicPoiDirectory,
                id => {
                    if (character!=null && owner==character.CharacterId && GameProduct.Retail(character)
                        && SqliteKnowledgeStore.ClientKey(character)==RetailAtlas.Client) ShowMap(id);
                }, openBrowser, character!=null && SqliteKnowledgeStore.ClientKey(character)==RetailAtlas.Client);
            await dialog.ShowInsideAsync(this);
            materialIndex = null;
            if (!IsDisposed && owner==character?.CharacterId) RefreshMap();
        };
        Command("Parent map (right-click)", ShowParentMap);
        mapMenu.DropDownItems.Add(updatePublicPois);updatePublicPois.Click+=async(_,_)=>await UpdatePublicPois();
        mapMenu.DropDownItems.Add(publicResourceStatus);
        mapMenu.DropDownItems.Add(pathfinding);
        pathfinding.Click += (_,_)=>TogglePathfinding();
        Command("Mark current navigation stop visited", CompleteNavigationStop);
        Command("Full screen (F11)", ToggleFullScreen);
        Command("Second screen", () =>
        {
            var screens = Screen.AllScreens; var current = Screen.FromControl(this);
            var next = screens.FirstOrDefault(s => s.DeviceName != current.DeviceName);
            if (next is null) return;
            if (fullScreen) ToggleFullScreen(); WindowState = FormWindowState.Normal;
            Bounds = next.WorkingArea; WindowState = FormWindowState.Maximized;
        });
        var filters = new ToolStripMenuItem("POI layers"); viewMenu.DropDownItems.Add(filters);
        var categoryMenu = new ToolStripMenuItem("Categories"); filters.DropDownItems.Add(categoryMenu);
        foreach (var category in AdviceFormat.MapCategories.Append("Boss"))
        {
            var box = new ToolStripMenuItem(category) { Checked = true, CheckOnClick = true };
            box.CheckedChanged += (_, _) => { Filter(); SavePreferences(); }; categories[category] = box; categoryMenu.DropDownItems.Add(box);
        }
        var sourceBar = new ToolStripMenuItem("Sources"); filters.DropDownItems.Add(sourceBar);
        foreach (var source in new[] { "Reference POIs", "Game POIs", "Research pins" })
        {
            var box = new ToolStripMenuItem(source) { Checked = true, CheckOnClick = true };
            box.CheckedChanged += (_, _) => { Filter(); SavePreferences(); }; sources[source] = box; sourceBar.DropDownItems.Add(box);
        }
        if (companion is not null)
        {
            var assistantMenu = new ToolStripMenuItem("ChatGPT"); companion.PopulateActions(assistantMenu);
            assistantMenu.DropDownItems.Add(new ToolStripSeparator());
            assistantMenu.DropDownItems.Add("Settings / Sign in…", null, (_, _) => companion.OpenSettings());
            menu.Items.Add(assistantMenu);
        }
        var help = new ToolStripMenuItem("Help"); menu.Items.Add(help);
        help.DropDownItems.Add("Feedback", null, (_, _) => HelpLinks.Open(this, HelpLinks.Feedback, openBrowser));
        help.DropDownItems.Add("Bug report", null, (_, _) => HelpLinks.Open(this, HelpLinks.BugReport, openBrowser));
        help.DropDownItems.Add("GitHub Sponsors", null, (_, _) => HelpLinks.Open(this, HelpLinks.Sponsors, openBrowser));
        help.DropDownItems.Add(new ToolStripSeparator());
        help.DropDownItems.Add("External updates…", null, (_, _) => ShowComponentUpdates());
        help.DropDownItems.Add("About…",null,async (_,_)=>
        {
            using var about=new AboutForm(openBrowser, () => character, new SqliteLlmDebugStore(dataDirectory));await about.ShowInsideAsync(this);
            if(about.UpdatesRequested)ShowComponentUpdates();
        });
        LlmDebugForm? debug = null;
        help.DropDownItems.Add("Debug", null, (_, _) =>
        {
            if (debug is null || debug.IsDisposed) debug = new LlmDebugForm(dataDirectory);
            _ = debug.ShowInsideAsync(this, modal: false);
        });
        var mapBar = new Panel { Dock = DockStyle.Top };
        Panel mapPanel;
        if (companion?.Workspace is { } workspace)
        {
            mapPanel = new Panel { Name = "MapPanel" };
            workspace.AttachMap(mapPanel, mapTitle, viewMenu, fullScreenClose);
        }
        else
        {
            split = new SplitContainer { Name = "MapAdviceSplit", Dock = DockStyle.Fill, Size = new(1480, 650),
                SplitterDistance = 456, Panel1MinSize = 300, Panel2MinSize = 450 };
            mapPanel = split.Panel2;
        }
        mapPanel.Controls.Add(canvas);
        AttachMapVersions();
        mapBar.Controls.Add(breadcrumb);
        breadcrumb.Navigate += ShowGeographicMap;
        breadcrumb.CanSelectClient = retail => readStates().Any(state =>
            state.CharacterId != ObservationEngine.GeneralChat && GameProduct.Retail(state) == retail);
        breadcrumb.SelectClient += SelectMapClient;
        var searchGap = new Panel { Dock = DockStyle.Right };
        mapBar.Controls.Add(mapTitle); mapBar.Controls.Add(searchBar); mapBar.Controls.Add(searchGap);
        mapBar.Controls.Add(playerLocation); mapBar.Controls.Add(refreshRoute); mapPanel.Controls.Add(mapBar);
        mapPanel.Controls.Add(mapReferenceNotice);
        AttachSearch(mapPanel);
        void SizeSearch() => searchBar.Width = Math.Clamp(mapBar.Width / 3, 110, 228 * DeviceDpi / 96);
        mapBar.SizeChanged += (_, _) => SizeSearch();
        SizeSearch();
        closeTip.SetToolTip(refreshRoute,"Recalculate and draw the next-steps route locally. No AI request.");
        refreshRoute.Click += (_, _) =>
        {
            if (character is { Preferences.IsBankAlt: true, ChatJourney: { } journey } && showingChatRoute)
                navigationDisplay.Replay(character, journey, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            else if (character is not null)
            {
                navigationDisplay.RefreshLocal(character.CharacterId);
                navigationDisplay.Select(character.CharacterId, false);
            }
            RefreshMap();
        };
        void SizeMapBar()
        {
            var scale = DeviceDpi / 96d;
            var gap = Math.Max(1, (int)Math.Round(2 * scale));
            searchGap.Width = gap * 4 - CloseButtonMargin;
            var right = fullScreen ? fullScreenClose.Width + CloseButtonMargin + searchGap.Width : gap * 2;
            mapBar.Padding = new(gap * 2, gap, right, gap);
            var side = Math.Max(mapTitle.Font.Height, (int)Math.Round(27 * scale));
            mapTitle.Width = companion?.Workspace is null ? 0 : (int)Math.Round(26 * scale);
            mapBar.Height = Math.Max(side, fullScreen ? fullScreenClose.Height + gap : 0) + gap * 2;
            playerLocation.Width = side;
            refreshRoute.Width = side;
        }
        mapTitle.FontChanged += (_, _) => SizeMapBar();
        mapBar.DpiChangedAfterParent += (_, _) => SizeMapBar();
        fullScreenClose.VisibleChanged += (_, _) => SizeMapBar();
        SizeMapBar();
        closeTip.SetToolTip(playerLocation, "Follow player and reset zoom");
        playerLocation.Click += (_, _) => ShowPlayerLocation();
        canvas.ParentMapRequested += ShowParentMap;
        if (companion?.AskForStop is { } ask) canvas.StopHelpRequested += async stop => await ask(stop);
        canvas.MapSelected += ShowMap;
        poiDialog.Controls.Add(detail);
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 34, Padding = new(3) };
        footer.Paint += (_, e) => WowWindowFrame.FillMetal(e.Graphics, footer.ClientRectangle);
        var goodbye = new WowDismissButton { Name = "PoiGoodbye", Text = "Goodbye", Dock = DockStyle.Right, Width = 96 };
        goodbye.Click += (_, _) => poiDialog.Close();
        footer.Controls.Add(goodbye);
        poiDialog.Controls.Add(footer);
        poiDialog.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; poiDialog.Hide(); }
        };
        poiDialog.FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            poiDialog.Hide();
        };
        WowTheme.Apply(poiDialog);
        footer.BackColor = WowTheme.Background;
        if (split is not null)
        {
            split.Panel1.Padding = new Padding(6);
            split.Panel1.Controls.Add(advice);
            split.Panel1.Controls.Add(general);
        }
        if (companion is not null)
        {
            if (split is null) { advice.Dispose(); general.Dispose(); }
            companion.AdviceMuteChanged += (id, muted) =>
            {
                if (id != preferenceCharacter) return;
                adviceMuted = muted;
                SavePreferences();
            };
            companion.CharacterChanged += id =>
            { if (id != ObservationEngine.GeneralChat && (characters.SelectedItem as CharacterChoice)?.Id != id) SelectCharacter(id); };
            companion.NavigationRouteRequested += () =>
            {
                if (character is null) return;
                navigationDisplay.Select(character.CharacterId, false);
                RefreshMap();
            };
            companion.ChatRouteRequested += journey =>
            {
                if (character is not null && navigationDisplay.Replay(character,journey,DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
                    RefreshMap();
            };
        }
        freshness.Visible = false;
        var status = new Panel { Dock = DockStyle.Bottom, Height = 28, Name = "MapStatus" };
        coordinates.Dock = DockStyle.Fill; coordinates.AutoEllipsis = true;
        status.Controls.Add(coordinates); status.Controls.Add(tokenUsage); status.Controls.Add(gameDataIndicator);
        mapPanel.Controls.Add(status);
        Controls.Add((Control?)split ?? companion!); Controls.Add(freshness); Controls.Add(menu);
        Controls.Add(fullScreenClose);
        fullScreenClose.Click += (_, _) => Close();
        closeTip.SetToolTip(fullScreenClose, "Close AzerothAICompanion");
        void PositionCloseButton()
        {
            var margin = CloseButtonMargin;
            fullScreenClose.Location = new(ClientSize.Width - fullScreenClose.Width - margin, margin);
        }
        SizeChanged += (_, _) => PositionCloseButton();
        PositionCloseButton();
        updating = true; foreach (var map in MapCatalog.Maps) maps.Items.Add(map); updating = false;
        ConnectMapNames();
        maps.SelectedIndexChanged += (_, _) =>
        {
            // Programmatic selections are rendered by RefreshMap after the character,
            // catalogue and saved view have all been restored.
            if (updating) return;
            follow.Checked = false;
            ChangeMap();
            SavePreferences();
        };
        characters.SelectedIndexChanged += (_, _) =>
        {
            if (!updating)
            {
                if (characters.SelectedItem is CharacterChoice choice) SelectInstallation?.Invoke(choice.Id);
                LoadPreferences(); RefreshMap();
                companion?.SelectCharacter((characters.SelectedItem as CharacterChoice)?.Id ?? ObservationEngine.GeneralChat);
            }
        };
        follow.CheckedChanged += (_, _) =>
        {
            canvas.FollowPlayer = follow.Checked;
            playerLocation.Visible = !follow.Checked;
            if (updating) return;
            if (follow.Checked) followObservation.Reset();
            RefreshMap();
            if (follow.Checked) canvas.CenterPlayer();
            SavePreferences();
        };
        canvas.PoiSelected += pin =>
        {
            var instances = InstanceGuideLinks.ForPoi(pin, character);
            if (pin.Category != "Boss" && instances.Count == 1) ShowMap(instances[0].Id);
            detail.Display(pin, character);
            ShowPoiDialog();
        };
        detail.InstanceRequested += ShowMap;
        detail.DestinationRequested += ShowTransportDestination;
        detail.TravelMapRequested += async origin =>
        {
            using var overview = new TravelMapForm(origin, character, detail.PublicReferences(),publicPoiDirectory);
            await overview.ShowInsideAsync(this);
        };
        KeyDown += (_, e) =>
        {
            if (this.HasModalPage()) return;
            if (e.KeyCode == Keys.Escape && (query.Focused || matches.Focused)) return;
            if (e.KeyCode == Keys.Escape && companion?.Workspace?.CancelDrag() == true)
            { e.SuppressKeyPress = true; return; }
            if (e.KeyCode == Keys.F11 || e.KeyCode == Keys.Escape && fullScreen) { ToggleFullScreen(); e.SuppressKeyPress = true; }
        };
        timer.Tick += async (_, _) => {RefreshMap();await CheckStartupPublicResources();};
        visualPositionTimer.Tick += (_, _) => RefreshVisualPosition();
        viewSaveTimer.Tick += (_, _) => { viewSaveTimer.Stop(); SavePreferences(); };
        if (split is not null) split.SplitterMoved += (_, _) => ScheduleViewSave();
        LocationChanged += (_, _) => ScheduleViewSave();
        SizeChanged += (_, _) => ScheduleViewSave();
        if (companion is not null)
        {
            companion.PanelLayoutChanged += ScheduleViewSave;
        }
        WowTheme.Apply(this); SelectCharacter(characterId); RefreshMap(); timer.Start(); visualPositionTimer.Start();
    }
    internal void SelectCharacter(string id)
    {
        var known = readStates().Where(s => s.CharacterId != ObservationEngine.GeneralChat).ToList();
        updating = true; characters.Items.Clear();
        foreach (var state in known) characters.Items.Add(CharacterChoice.From(state));
        characters.SelectedItem = characters.Items.Cast<CharacterChoice>().FirstOrDefault(c => c.Id == id)
            ?? characters.Items.Cast<CharacterChoice>().FirstOrDefault();
        updating = false; LoadPreferences(); RefreshMap();
        companion?.SelectCharacter((characters.SelectedItem as CharacterChoice)?.Id ?? ObservationEngine.GeneralChat);
    }

    private void SelectMapClient(bool retail)
    {
        var matches = readStates().Where(state =>
            state.CharacterId != ObservationEngine.GeneralChat && GameProduct.Retail(state) == retail).ToArray();
        var target = matches.FirstOrDefault(state => state.CharacterId == lastMapCharacter.GetValueOrDefault(retail))
            ?? matches.FirstOrDefault();
        if (target is null || target.CharacterId == character?.CharacterId) return;
        SelectInstallation?.Invoke(target.CharacterId);
        SelectCharacter(target.CharacterId);
    }

    private void LoadPreferences()
    {
        var id = (characters.SelectedItem as CharacterChoice)?.Id;
        if (id is null || id == preferenceCharacter) return;
        SavePreferences();
        poiDialog.Hide(); detail.Clear(); canvas.ClearCharacter(); lastVisualPosition = null;
        followObservation.Reset();
        viewSaveTimer.Stop();
        preferenceCharacter = id;
        character = readStates().FirstOrDefault(s => s.CharacterId == id);
        lastMapCharacter[GameProduct.RetailId(id)] = id;
        dungeonDiagram?.Image.Dispose();
        dungeonDiagram = null;
        showDungeonDiagram = false;
        localArtwork = null;
        triedLocalArtwork = false;
        RefreshAssetCatalogues();
        MapPreferences? saved = null;
        try { saved = preferences.Read(id); }
        catch (Microsoft.Data.Sqlite.SqliteException) { preferenceError = "Character map preferences could not be read."; }
        localArtwork = saved?.LocalArtwork;
        canvas.Tag = null;
        updating = true;
        try
        {
            foreach (var pair in categories) pair.Value.Checked = saved?.Categories.GetValueOrDefault(pair.Key, true) ?? true;
            foreach (var pair in sources) pair.Value.Checked = saved?.Sources.GetValueOrDefault(pair.Key, true) ?? true;
            follow.Checked = saved?.FollowPlayer ?? true;
            if (!follow.Checked && saved?.MapId is { } mapId)
                maps.SelectedItem = maps.Items.Cast<MapDefinition>().FirstOrDefault(m => m.Id == mapId);
            adviceMuted = saved?.AdviceMuted ?? false;
            companion?.SetAdviceMuted(adviceMuted);
            viewSettings = saved?.View;
            if (viewReady) RestoreView();
        }
        finally { updating = false; }
    }
    private void SavePreferences()
    {
        if (updating || preferenceCharacter is null || !GameFiles.Ready(character)) return;
        try
        {
            if (viewReady && WindowState != FormWindowState.Minimized) viewSettings = CaptureView();
            preferences.Save(preferenceCharacter, new(categories.ToDictionary(p => p.Key, p => p.Value.Checked),
                sources.ToDictionary(p => p.Key, p => p.Value.Checked), follow.Checked,
                (maps.SelectedItem as MapDefinition)?.Id, viewSettings, adviceMuted, localArtwork));
            preferenceError = null;
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { preferenceError = "Character map preferences could not be saved."; }
    }
    private void RefreshMap()
    {
        using var measurement=RuntimeMeasurements.Measure("Map refresh");
        if (IsDisposed) return;
        if (FollowActiveCharacter()) return;
        RefreshTokenUsage();
        var known = readStates().Where(s => s.CharacterId != ObservationEngine.GeneralChat).ToList();
        // WinForms can temporarily report no selection while its hosted list is open.
        // Refresh the advice without changing that control until the menu closes.
        var selectingCharacter = characterMenu.DropDown.Visible;
        if (!selectingCharacter)
        {
            foreach (var state in known)
                if (!characters.Items.Cast<CharacterChoice>().Any(c => c.Id == state.CharacterId)) characters.Items.Add(CharacterChoice.From(state));
            if (characters.SelectedItem is not CharacterChoice && characters.Items.Count > 0) characters.SelectedIndex = 0;
        }
        var selected = characters.SelectedItem as CharacterChoice;
        var selectedId = selected?.Id ?? (selectingCharacter ? preferenceCharacter : null);
        character = known.FirstOrDefault(s => s.CharacterId == selectedId);
        var characterLabel = selected?.Label ?? (character is null ? "No character" : CharacterChoice.From(character).Label);
        RefreshAssetCatalogues();
        var session = character is null ? null : character.CharacterId + "/" + character.SessionId + "/" + SqliteKnowledgeStore.ClientKey(character);
        if (session != searchSession) { ResetSearch(); searchSession = session; }
        detail.RefreshContext(character);
        OfferCharacterSetup();
        hierarchy = MapCatalog.Hierarchy(character);
        snapshot = PlayerMapSnapshot.From(character);
        var visual = character is null ? null : readVisual?.Invoke(character.CharacterId);
        if (visual is not null && snapshot.CanUseVisual(visual))
        {
            var mapMetadata = snapshot;
            // Temporary presentation only, so current-map POIs can be filtered against the visual map ID.
            snapshot = PlayerMapSnapshot.From(character! with { Telemetry = new("available", visual.ObservedAt,
                new() { ["mapId"] = (double)visual.MapId, ["x"] = visual.X, ["y"] = visual.Y, ["facing"] = visual.Facing }) });
            snapshot = snapshot with { Zone = MapCatalog.For(character).FirstOrDefault(m => m.Id == visual.MapId)?.Name ?? "Unknown area",
                MinimapMapId = mapMetadata.MinimapMapId, MinimapObservedAt = mapMetadata.MinimapObservedAt };
        }
        else visual = null;
        lastVisualPosition = visual;
        if (canvas.SearchPlace?.LostOffer(snapshot,DateTimeOffset.UtcNow.ToUnixTimeSeconds())==true)
            ClearSearchMarker();
        if (visual is not null) CheckSearchArrival(visual);
        var receiving = UpdateGameDataIndicator(visual);
        // Context pages can continue through a crossing without any position packet.
        // Keep the saved evidence for offline use, but do not follow it during the gap.
        var waitingForPosition = receiving && visual is null;
        if (waitingForPosition) snapshot = snapshot with { Position = null, Facing = null, WorldHeight = null, HeightWorld = null };
        var instanceMap = InstanceMapCatalog.PlayerMap(character, maps.SelectedItem as MapDefinition, snapshot, out var estimatedFrom);
        var followAt = visual is not null ? Math.Max(snapshot.MapObservedAt ?? 0, snapshot.ObservedAt) : snapshot.MapObservedAt ?? snapshot.ObservedAt;
        var minimapFloor = instanceMap?.Instance?.UiMapId is { } floorId && floorId == snapshot.MinimapMapId;
        if (instanceMap is not null) followAt = Math.Max(followAt, Math.Max(character?.Sections.GetValueOrDefault("progression")?.ObservedAt ?? 0,
            minimapFloor ? snapshot.MinimapObservedAt ?? 0 : estimatedFrom?.ObservedAt ?? 0));
        var zoneOnly = snapshot.MapId is null && instanceMap is null && !string.IsNullOrWhiteSpace(snapshot.Zone);
        var mayFollow = (snapshot.MapId is not null || instanceMap is not null || zoneOnly) && followObservation.Accept(character?.CharacterId,
            followAt, visual is not null || minimapFloor);
        var displayedRoutes = navigationDisplay.Update(character, snapshot, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), mayFollow, visual);
        // Chat and progression share the sidebar. Explicit map actions select the journey.
        showingChatRoute = displayedRoutes.ShowingChat;
        navigation = showingChatRoute ? displayedRoutes.Active : displayedRoutes.Progression;
        refreshRoute.Enabled=character is { NavigationOptions.Enabled:true };
        refreshRoute.AccessibleDescription="Recalculate locally. "+(navigation.Route.HasUnknownFare?"":navigation.Route.Status)+"\n"+navigation.Text
            + (navigation.LocalRouteNotice.Length > 0 ? "\n" + navigation.LocalRouteNotice : "");
        closeTip.SetToolTip(refreshRoute,refreshRoute.AccessibleDescription);
        pathfinding.Checked=character?.NavigationOptions.Enabled ?? true;
        pathfinding.Enabled=character is not null && saveNavigationOptions is not null;
        companion?.SetNavigation(character?.CharacterId, displayedRoutes.Progression,character?.NavigationOptions.Enabled==true,
            character is null ? null : TravelNavigation.HearthstoneContext(character,DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            canDrawProgression: displayedRoutes.CanDrawProgression);
        if (!showingChatRoute && mayFollow && !savingNavigationStop && navigation.NextStop is { Completion: "Arrival" } arrival && character?.NavigationNetwork is { } graph
            && graph.Nodes.FirstOrDefault(n => n.Id == arrival.NodeId) is { } arrivalNode
            && NavigationArrivalDisplay.IsNear(character,snapshot,arrivalNode.MapId,arrivalNode.Position,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),mayFollow)) CompleteNavigationStop();
        categories["Mining"].Visible = MapRelevance.HasProfession(character, 186);
        categories["Herbalism"].Visible = MapRelevance.HasProfession(character, 182);
        if (follow.Checked && mayFollow || maps.SelectedItem is null)
        {
            var wanted = instanceMap
                ?? (GameFiles.RetailRevealedMaps && GameProduct.Retail(character)
                    ? RetailAtlas.For(character).MinimapDisplayMap(character, snapshot) : null)
                ?? (snapshot.MapId is { } id ? maps.Items.Cast<MapDefinition>().FirstOrDefault(m => m.Id == id)
                : maps.Items.Cast<MapDefinition>().FirstOrDefault(m => m.Name.Equals(snapshot.Zone, StringComparison.OrdinalIgnoreCase)));
            if (wanted is null && snapshot.MapId is { } unsupported)
            {
                wanted = new(unsupported, snapshot.Zone ?? "Unknown area", "", "", "", []); maps.Items.Add(wanted);
            }
            wanted ??= maps.SelectedItem as MapDefinition ?? (GameProduct.Retail(character) ? null : MapCatalog.For(character).FirstOrDefault(m => m.Id == 1432)) ?? MapCatalog.For(character).FirstOrDefault();
            if (wanted is not null && (maps.SelectedItem as MapDefinition)?.Id != wanted.Id) { updating = true; maps.SelectedItem = wanted; updating = false; }
        }
        var map = maps.SelectedItem as MapDefinition;
        if ((int?)canvas.Tag != map?.Id) ChangeMap();
        var instanceArea = map?.Instance?.GameMapId == instanceMap?.Instance?.GameMapId
            ? InstanceMapCatalog.PlayerArea(character, instanceMap) : null;
        var age = snapshot.ObservedAt > 0 ? Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - snapshot.ObservedAt) : (long?)null;
        canvas.Stale = waitingForPosition || age is null || age > (visual is null ? 180 : 3) || visual is null && !mayFollow;
        UpdateCorpse(map);
        canvas.UpdatePlayer(VisiblePlayerPosition(map), snapshot.Facing, map?.Id,
            smooth: visual is not null && !canvas.Stale);
        canvas.UpdateRoom(follow.Checked && mayFollow && canvas.Player is null && map is not null
            && map.Id == instanceMap?.Id && map.ArtSha256 == instanceMap.ArtSha256
            ? InstanceMapCatalog.RoomOutline(map, instanceArea, snapshot, DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            : null);
        var saved = snapshot.ObservedAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(snapshot.ObservedAt).ToLocalTime().ToString("g") : "none";
        var position = snapshot.Position is null ? "Player position unavailable" : $"{(visual is null ? "Saved" : "Visual prototype")} player {snapshot.Position.X * 100:F1}, {snapshot.Position.Y * 100:F1}";
        freshness.Text = $"{characterLabel} · {position} · Facing {(snapshot.Facing is null ? "unavailable" : visual is null ? "exported" : "visual")}\n"
            + $"Location observed {saved}" + (age is null ? "" : $" · {DurationFormat.FromSeconds(age.Value)} old")
            + (visual is null ? " · Saved snapshot. " : " · Visual location capture. ")
            + (visualStatus?.Invoke() ?? "Visual prototype disabled.")
            + (instanceArea is null ? "" : $"\nInstance area: {instanceArea.Name} · Observed {DateTimeOffset.FromUnixTimeSeconds(instanceArea.ObservedAt).ToLocalTime():g}")
            + (character is { ExportedAt: > 0 } ? $"\nCharacter context exported {DateTimeOffset.FromUnixTimeSeconds(character.ExportedAt).ToLocalTime():g}"
                + $" · Imported {DateTimeOffset.FromUnixTimeSeconds(character.ImportedAt).ToLocalTime():g}" : "\nCharacter context has not been imported.");
        freshness.ForeColor = canvas.Stale ? WowTheme.Warning : WowTheme.Text;
        if (canvas.RoadsVisible && !canvas.MatchesRoads(RetailRoads.For(character,map?.Id),character?.CharacterId))
            canvas.SetRoads(null,null);
        var locationLabel = zoneOnly ? $"{snapshot.Zone} · Viewing {map?.Name}"
            : waitingForPosition && instanceMap is null ? $"Viewing {map?.Name}" : map?.Name;
        var statusText = $"{characterLabel} · {locationLabel}"
            + (visual?.Dead switch { true => " · Dead", false => " · Alive", _ => "" })
            + (visual?.Corpse is { } body ? $" · Corpse ({MapCatalog.For(character).FirstOrDefault(m => m.Id == body.MapId)?.Name ?? "Unknown area"}) {body.Position.X*100:F1}, {body.Position.Y*100:F1}" : "")
            + (navigation.Retained && navigation.Paths.Count > 0 ? " · Previous route" : "")
            + (showingChatRoute ? " · Chat journey" : "")
            + (estimatedFrom is not null && instanceMap?.Id == map?.Id ? " · Likely floor" : "")
            + (instanceArea is null ? "" : (canvas.RoomOutline is null ? " · Player area: " : " · Approximate area (gold): ") + instanceArea.Name)
            + (canvas.Player is { } point ? $" · {(visual is null?"Saved ":"")}{point.X * 100:F1}, {point.Y * 100:F1}" : "")
            + (map?.Instance is not null ? canvas.Player is null && canvas.RoomOutline is null ? " · Player position unavailable on this instance floor" : ""
                : waitingForPosition ? " · Awaiting fresh location"
                : zoneOnly ? " · Position unavailable"
                : visual is null ? !mayFollow ? " · Awaiting fresh location"
                : snapshot.Position is null ? " · Saved map; position unavailable" : " · Saved position" : "")
            + (character is {ExportedAt:>0} && DateTimeOffset.UtcNow.ToUnixTimeSeconds()-character.ExportedAt>120
                ? $" · Context {DurationFormat.FromSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()-character.ExportedAt)} old" : "");
        if (character is not null && PriorityScheduling.ContextPending(character))
        {
            var progress=readReceptionStatistics?.Invoke(character.CharacterId);
            statusText += progress is {TotalContextPages:>0} && progress.ReceivedContextPages<progress.TotalContextPages
                ? $" · Receiving context {progress.ReceivedContextPages}/{progress.TotalContextPages}"
                : " · " + PriorityScheduling.PendingContextStatus;
        }
        else if(character is not null)
        {
            var guidance=GuidanceStatus.For(character,navigation,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                readActiveWork?.Invoke(character.CharacterId) ?? AdviceWorkKind.None, readAutomaticAdvice?.Invoke() == true);
            // Keep the failure visible even when the location suffix is ellipsized.
            if (guidance == GuidanceStatus.AdviceFailed) statusText = guidance + " · " + statusText;
            else if(guidance.Length>0)statusText+=" · "+guidance;
            if (readWorkProgress?.Invoke(character.CharacterId) is {Length:>0} progress) statusText+=" · "+progress;
        }
        // A pending assessment can otherwise hide why the corrected destination has no path.
        if(navigation.Paths.Count==0 && navigation.LocalRouteNotice.Length>0
            && !statusText.Contains(navigation.LocalRouteNotice,StringComparison.Ordinal))
            statusText+=" · "+navigation.LocalRouteNotice;
        var mailing = BankAdvice.Nearby(character, visual, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        if (mailing.Length > 0) statusText = mailing + " · " + statusText;
        // Publish the complete status once so unchanged refreshes never remove and restore the suffix.
        if (coordinates.Text != statusText) coordinates.Text = statusText;
        var contextExplanation = character is not null && PriorityScheduling.ContextPending(character)
            ? PriorityScheduling.PendingContextExplanation : "";
        if (closeTip.GetToolTip(coordinates) != contextExplanation) closeTip.SetToolTip(coordinates, contextExplanation);
        coordinates.AccessibleDescription = contextExplanation;
        coordinates.ForeColor = canvas.Stale ? WowTheme.Warning : WowTheme.Text;
        var latest = character?.Receipts.Values.Select(r => r.Receipt).OrderByDescending(r => r.GeneratedAt).FirstOrDefault();
        if (companion is null)
        {
            general.Text = AdviceFormat.DisplayText(latest?.Text ?? "General advice appears after a successful assessment.");
            advice.Display(character?.Advice, latest?.Sources ?? [], state:character,
                navigationPlan: displayedRoutes.Progression);
        }
        RefreshPoints();
    }
    private void OfferCharacterSetup()
    {
        if (saveCharacterPreferences is null || setupQueued || setupOpen || !CanShowSetup()) return;
        if (character is null || !NeedsSetup(character)) return;
        var id = character.CharacterId;
        setupQueued = true;
        BeginInvoke(() =>
        {
            setupQueued = false;
            if (!CanShowSetup() || setupOpen) return;
            OpenCharacterSetup(id);
        });
    }

    private bool CanShowSetup() => !IsDisposed && IsHandleCreated && Visible && Enabled && WindowState != FormWindowState.Minimized
        && !this.HasModalPage();
    // Check both when scheduling and again on the UI callback. Imports, manual selection and
    // the last observed login can all outlive the receiver's fresh active character identity.
    private bool NeedsSetup(CharacterState state) => state.Preferences is { LlmRequestsEnabled: true, Playstyle: null }
        && !setupOffered.Contains(state.CharacterId) && !PriorityScheduling.IsUnloadedSnapshot(state)
        && !readStates().Any(s => s.CharacterId != ObservationEngine.GeneralChat && s.Preferences.Playstyle is not null)
        && state.CharacterId != ObservationEngine.GeneralChat
        && (characters.SelectedItem as CharacterChoice)?.Id == state.CharacterId
        && readActiveCharacter?.Invoke() == state.CharacterId;

    private async void OpenCharacterSetup(string? automaticId = null)
    {
        if (setupOpen || saveCharacterPreferences is null) return;
        var id = automaticId ?? character?.CharacterId;
        var state = readStates().FirstOrDefault(state => state.CharacterId == id);
        if (state is null || automaticId is not null && !NeedsSetup(state)) return;
        setupOpen = true; setupOffered.Add(state.CharacterId);
        try
        {
            using var wizard = new CharacterOnboardingWizard(state, preferences => saveCharacterPreferences(state.CharacterId, preferences),
                discussCharacterSetup is null ? null : (text, draft) => discussCharacterSetup(state.CharacterId, text, draft),
                readStates().Where(s => GameProduct.Retail(s) == GameProduct.Retail(state)).Select(CharacterChoice.From),
                gameDirectory?.Invoke() is {} dir && BridgeSettings.MatchesId(state.CharacterId, BundledAssets.Product(dir)) ? dir : null);
            await wizard.ShowInsideAsync(this);
        }
        finally { setupOpen = false; if (!IsDisposed) RefreshMap(); }
    }

    private void RefreshVisualPosition()
    {
        if (IsDisposed) return;
        if (FollowActiveCharacter()) return;
        if (character is null) { UpdateGameDataIndicator(null); return; }
        var visual=readVisual?.Invoke(character.CharacterId);
        if(visual is not null && !snapshot.CanUseVisual(visual))visual=null;
        UpdateGameDataIndicator(visual);
        visualPositionTimer.Interval=visual is null?250:Math.Max(50,1000/visual.UpdatesPerSecond);
        if (visual==lastVisualPosition) return;
        if (visual is null || visual.Dead != lastVisualPosition?.Dead || visual.Corpse != lastVisualPosition?.Corpse) { RefreshMap(); return; }
        lastVisualPosition=visual;
        CheckSearchArrival(visual);
        if (snapshot.MapId!=visual.MapId) { RefreshMap(); return; }
        // High-rate updates move the marker and viewport locally. The one-second refresh owns panels, POIs and navigation.
        snapshot=snapshot with {Position=new(visual.X,visual.Y),Facing=visual.Facing,ObservedAt=visual.ObservedAt,
            WorldHeight=null,HeightWorld=null};
        var map=maps.SelectedItem as MapDefinition;
        canvas.Stale=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-visual.ObservedAt>3;
        UpdateCorpse(map);
        canvas.UpdatePlayer(VisiblePlayerPosition(map),
            snapshot.Facing,map?.Id,smooth:!canvas.Stale);
    }
    private bool FollowActiveCharacter()
    {
        if (characterMenu.DropDown.Visible) return false;
        var login = takeLogin?.Invoke();
        var id = readActiveCharacter?.Invoke() ?? login;
        if (id is null || id == ObservationEngine.GeneralChat || (id == lastDetectedCharacter && login != id)) return false;
        // A newly discovered profile must finish the normal import before it can be selected.
        if (!readStates().Any(state => state.CharacterId == id)) return false;
        lastDetectedCharacter = id;
        // Manual browsing lasts until another character is observed or a new login is imported.
        if ((characters.SelectedItem as CharacterChoice)?.Id == id) return false;
        SelectCharacter(id);
        return true;
    }
    private bool UpdateGameDataIndicator(VisualLocationPacket? visual)
    {
        var receiving=character is not null && (readGameDataReception?.Invoke(character.CharacterId)
            ?? visual?.Fresh(DateTimeOffset.UtcNow.ToUnixTimeSeconds())==true);
        var description=receiving?visual is null?"Receiving game data; awaiting fresh position":"Receiving game data and position":"Disconnected for game";
        gameDataIndicator.ForeColor=receiving?Color.LimeGreen:Color.FromArgb(235,75,65);
        gameDataIndicator.AccessibleDescription=description;
        var statistics = character is null ? new VisualReceptionStatistics() : readReceptionStatistics?.Invoke(character.CharacterId)
            ?? new VisualReceptionStatistics(receiving ? visual?.UpdatesPerSecond ?? 0 : 0);
        var tooltip = (receiving ? statistics.Display + "\nAddon display rate and current context page.\n" : "") + description
            + ".\nGreen: fresh game data received within three seconds. Red: no fresh incoming data for this character.";
        if (closeTip.GetToolTip(gameDataIndicator) != tooltip) closeTip.SetToolTip(gameDataIndicator, tooltip);
        return receiving;
    }
    private void RefreshTokenUsage()
    {
        if (readSubscriptionUsage?.Invoke() is { } subscription)
        {
            var mostUsed = subscription.Usage?.MostUsed;
            tokenUsage.Text = mostUsed is null ? subscription.Message ?? "Plan usage unavailable"
                : $"Plan {mostUsed.DurationLabel.ToLowerInvariant()}: {mostUsed.UsedPercent:0.#}% used";
            tokenUsage.AccessibleName = "Subscription plan usage";
            tokenUsage.ForeColor = mostUsed is null ? WowTheme.Warning : WowTheme.Gold;
            var details = subscription.Usage?.Windows.Select(window => $"{window.Bucket} · {window.DurationLabel}: {window.UsedPercent:0.#}% used"
                + (window.ResetsAt is > 0 and <= 253402300799
                    ? $" · resets {DateTimeOffset.FromUnixTimeSeconds(window.ResetsAt.Value).ToLocalTime():g}" : " · reset time unavailable")) ?? [];
            closeTip.SetToolTip(tokenUsage, "Codex subscription allowance reported by the official helper.\n"
                + "Shows the applicable window with the highest percentage used; this includes account usage outside this app.\n"
                + string.Join("\n", details)
                + (subscription.ObservedAt > 0 ? $"\nChecked {DateTimeOffset.FromUnixTimeSeconds(subscription.ObservedAt).ToLocalTime():g}. Refreshes every minute." : "\n" + subscription.Message)
                + "\nReset times do not guarantee availability; the provider decides whether a request is allowed. Reading usage does not request AI.");
            return;
        }
        tokenUsage.AccessibleName = "LLM token usage";
        try
        {
            var snapshot = usageStore.Read();
            tokenUsage.Text = snapshot.UnreportedRequests > 0 && snapshot.Usage.TotalTokens == 0 ? "LLM tokens: unavailable"
                : $"LLM tokens: {(snapshot.UnreportedRequests > 0 ? "≥" : "")}{snapshot.Usage.TotalTokens:N0}";
            tokenUsage.ForeColor = WowTheme.Gold;
            var since = snapshot.Since is { } at ? DateTimeOffset.FromUnixTimeSeconds(at).ToLocalTime().ToString("g") : "the first request with this counter";
            closeTip.SetToolTip(tokenUsage, $"Provider-reported usage in this app across all characters and providers, since {since}.\n"
                + $"Input: {snapshot.Usage.InputTokens:N0} · Output: {snapshot.Usage.OutputTokens:N0}\n"
                + $"Cached input: {snapshot.Usage.CachedInputTokens:N0} · Reasoning: {snapshot.Usage.ReasoningOutputTokens:N0}\n"
                + "The total includes cached input, reasoning and any provider-reported tool tokens; do not add them again.\n"
                + (snapshot.UnreportedRequests > 0 ? $"{snapshot.UnreportedRequests:N0} request(s) pending or without reported usage; the total is a lower bound.\n" : "")
                + "Saved locally across restarts. Earlier requests and unreported usage are excluded. This is not your account allowance or a cost estimate.");
        }
        catch (Exception error) when (error is Microsoft.Data.Sqlite.SqliteException or IOException or UnauthorizedAccessException)
        {
            tokenUsage.Text = "LLM tokens: unavailable";
            tokenUsage.ForeColor = WowTheme.Warning;
            closeTip.SetToolTip(tokenUsage, "Local token usage could not be read.");
        }
    }
    private async void TogglePathfinding()
    {
        if (character is null || saveNavigationOptions is null) return;
        try { await saveNavigationOptions(character.CharacterId, character.NavigationOptions with{Enabled=!character.NavigationOptions.Enabled}); RefreshMap(); }
        catch (Exception error) { _ = EmbeddedDialogs.NotifyAsync(this, error.Message, "Pathfinding"); }
    }
    private async void CompleteNavigationStop()
    {
        if (showingChatRoute || character is null || saveNavigationOptions is null || navigation.CompletionKey is null || savingNavigationStop) return;
        savingNavigationStop = true;
        try
        {
            await saveNavigationOptions(character.CharacterId, character.NavigationOptions with
                { CompletedStops = [.. (character.NavigationOptions.CompletedStops ?? []).TakeLast(127), navigation.CompletionKey] });
            RefreshMap();
        }
        catch (Exception error) { _ = EmbeddedDialogs.NotifyAsync(this, error.Message, "Navigation"); }
        finally { savingNavigationStop = false; }
    }
    private void ShowPoiDialog()
    {
        if (!Visible) return;
        _ = poiDialog.ShowInsideAsync(this, modal: false);
    }

    private void ChangeMap()
    {
        var map = maps.SelectedItem as MapDefinition;
        var retail = GameProduct.Retail(character) ? RetailAtlas.For(character) : null;
        breadcrumb.Display(map, maps.Items.Cast<MapDefinition>(), retail?.Hierarchy,
            retail is null ? null : retail.GeographicMapId);
        UpdateMapVersions(map, retail);
        canvas.SetRoads(null, null);
        canvas.Tag = map?.Id;
        canvas.Neighbors = map is { Instance: null } ? new MapNeighbors(map.Id,character) : null;
        canvas.RetailTargets = retail is not null;
        canvas.RetailBaseLevels = retail is not null && character != null
            && retail.SourceClient == SqliteKnowledgeStore.ClientKey(character) ? retail.BaseLevels : null;
        artworkError = null;
        retailArtworkBuild = null;
        Bitmap? art = null;
        MapBounds? artworkMapFrame = null;
        var modelDetailsOnly = false;
        string? artworkName = null;
        (Bitmap Image, string Label)? regionalPreview = null;
        try
        {
            var usesMinimap = false;
            if (localDungeonArtwork && showDungeonDiagram && dungeonDiagram is { } diagram)
            {
                art = new Bitmap(diagram.Image);
                modelDetailsOnly = true;
                artworkName = diagram.Label;
                artworkError = diagram.Label;
            }
            else if (retail is not null && map is not null && retail.IsGnomereganHeritageArtwork(map.Id) &&
                RetailMapImage.TerrainArtworkBackground(character, map) is { } heritageArtwork)
            {
                art = heritageArtwork;
                retailArtworkBuild = retail.Build;
            }
            else if (retail is not null && map is not null &&
                RetailMapImage.ContinentArtworkBackground(character, map) is { } continentArtwork)
            {
                art = continentArtwork.Image;
                artworkName = continentArtwork.Label;
                retailArtworkBuild = retail.Build;
                artworkError = $"{artworkName} · {retail.Build}";
            }
            else
                art = canvas.RetailTargets
                    ? RetailMapImage.Create(map, publicPoiDirectory, out retailArtworkBuild, out usesMinimap, state: character)
                    : MapCatalog.Image(map, character);
            if (retail is not null && map is not null)
            {
                if (usesMinimap && RetailMapImage.ExpandedMinimap(character, map) is { } expanded)
                {
                    art?.Dispose();
                    art = expanded.Image;
                    artworkMapFrame = expanded.MapBounds;
                }
                if (retailArtworkBuild is null)
                {
                    var terrain = RetailMapImage.UnpositionedTerrainOverview(character, map);
                    var archived = terrain is null ? RetailMapImage.ArchivedWorldArtwork(character, map) : null;
                    var fragment = terrain is null && archived is null ? RetailMapImage.TerrainFallbackFragment(character, map) : null;
                    var positioned = terrain is null && archived is null && fragment is null &&
                        positionedMinimapChoices is [{ ModelPlacementId: not 0 } choice]
                        ? RetailMapImage.ModelDetail(character, map, choice, positioned: true) : null;
                    var model = terrain is null && archived is null && fragment is null && positioned is null
                        ? RetailMapImage.ModelLocalOverview(character, map) : null;
                    if ((terrain ?? archived?.Image ?? fragment ?? positioned ?? model ??
                        RetailMapImage.ModelDetailOverview(character, map)) is { } detailImage)
                    {
                        art?.Dispose();
                        art = detailImage;
                        modelDetailsOnly = true;
                        var label = terrain is not null ? "Client terrain overview" : archived is not null ? "Archived map artwork"
                            : fragment is not null ? "Terrain fragment" : positioned is not null ? "Floor artwork"
                            : model is not null ? "Model minimap" : "Minimap details";
                        artworkName = label;
                        artworkError = archived is { } historical ? $"{label} · {historical.SourceBuild}"
                            : terrain is not null ? $"{label} · {retail.Build}" : $"{label} · Partial imagery · {retail.Build}";
                    }
                    else if (RetailMapImage.RegionalPreview(character, map) is {} reference)
                    {
                        regionalPreview = reference;
                        artworkError = reference.Label;
                    }
                }
                artworkError ??= RetailMapImage.MapNotice(retail, map, usesMinimap ? retailArtworkBuild : null,
                    hasVerifiedArtwork: retailArtworkBuild is not null);
            }
            else if (art is not null)
                artworkError ??= InstanceMapCatalog.NativeFloorNotice(map);
            if (usesMinimap) retailArtworkBuild = null;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            // Never reuse the previous character's artwork or display unverified bytes.
            artworkError = $"Map artwork unavailable for {map?.Name}. See About → External updates.";
        }
        canvas.SetArt(art, modelDetailsOnly, artworkName, artworkMapFrame);
        canvas.RegionPreview = regionalPreview;
        if (regionalPreview is {} overview)
        {
            canvas.View.ContainArtwork = true;
            canvas.View.Aspect = (double)overview.Image.Width / overview.Image.Height;
        }
        UpdateCorpse(map);
        canvas.UpdatePlayer(VisiblePlayerPosition(map), snapshot.Facing, map?.Id, smooth: false);
        if (map?.Instance is null) poiDialog.Hide();
        detail.Clear(); RefreshPoints();
        if (map?.Instance is not null) detail.DisplayInstance(map, character);
    }
    private void UpdateCorpse(MapDefinition? map)
    {
        var body = lastVisualPosition?.Corpse;
        canvas.Corpse = body is null || map is null ? null
            : map.Instance is not null ? map.Instance.UiMapId == body.MapId ? body.Position : null
            : hierarchy.VisiblePosition(body.Position, body.MapId, map.Id);
    }

    private MapPoint? VisiblePlayerPosition(MapDefinition? map) => map is null ? null
        : map.Instance is not null ? InstanceMapCatalog.VisiblePosition(snapshot, map)
        : hierarchy.VisiblePosition(snapshot.Position, snapshot.MapId, map.Id);
    private void RefreshAssetCatalogues()
    {
        var revision = GameProduct.Retail(character) ? "Retail/" + RetailAtlas.For(character).Revision + GameFiles.RetailArtwork
            + GameFiles.RetailOverviews + GameFiles.RetailRevealedMaps + GameFiles.RetailPhaseArt + GameFiles.RetailMinimapArt
            + GameFiles.RetailTaleboundArt
            : "Forever/" + (character is null ? null : SqliteKnowledgeStore.ClientKey(character)) + "/"
                + GameFiles.Forever + PublicReferenceAssets.Revision;
        if (assetRevision == revision) return;
        var sameProduct = assetRevision?.StartsWith("Retail/", StringComparison.Ordinal) == GameProduct.Retail(character);
        assetRevision = revision;
        var selected = sameProduct ? (maps.SelectedItem as MapDefinition)?.Id : null;updating=true;maps.BeginUpdate();
        try
        {
            maps.Items.Clear();maps.Items.AddRange(MapCatalog.For(character).Cast<object>().ToArray());
            ConnectMapNames();
            maps.SelectedItem=maps.Items.Cast<MapDefinition>().FirstOrDefault(map=>map.Id==selected)??maps.Items.Cast<MapDefinition>().FirstOrDefault();
            foreach(var pair in instanceMenus)
            {
                pair.Value.DropDownItems.Clear();
                foreach(var group in (GameProduct.Retail(character)?RetailAtlas.For(character).Floors:InstanceMapCatalog.Maps).Where(map=>map.Instance!.Kind==pair.Key).GroupBy(map=>map.Instance!.Slug).OrderBy(group=>group.First().Instance!.Name))
                {
                    var first=group.OrderBy(map=>map.Instance!.Floor).First();pair.Value.DropDownItems.Add(first.Instance!.Name,null,(_,_)=>ShowMap(first.Id));
                }
            }
            canvas.Tag=null;
            if (maps.Items.Count == 0)
            {
                canvas.ClearCharacter();
                ChangeMap();
            }
        }
        finally{maps.EndUpdate();updating=false;}
    }
    private void ConnectMapNames()
    {
        var links = new MapNameLinks(maps.Items.Cast<MapDefinition>(), GameProduct.Retail(character) ? null : publicPoiCache,
            pin => maps.Items.Cast<MapDefinition>().Any(map => map.Id == pin.MapId) && IsVisiblePin(pin),
            (id, pin) =>
            {
                ShowMap(id);
                if (pin is null) { canvas.ResetZoom(); return; }
                var displayed = canvas.Points.FirstOrDefault(p => pin.AdviceAvailability.HasValue
                    ? MapNameLinks.SameAdvicePoint(p, pin) : p.Id == pin.Id && p.MapId == id);
                if (displayed is null) return;
                canvas.FocusPoi(displayed);
                detail.Display(displayed, character);
                ShowPoiDialog();
            }) { ReadCharacter = () => companion is null || companion.SelectedCharacterId == character?.CharacterId ? character : null };
        if (companion is not null) companion.ConnectMap(links);
        else advice.ConnectMap(links);
    }

    private void ShowMap(int mapId) => NavigateToMap(mapId, showInstanceDetails: true);

    private void ShowGeographicMap(int mapId)
    {
        if (maps.Items.Cast<MapDefinition>().FirstOrDefault(map => map.Id == mapId) is { } map)
            ShowMap(RetailMapImage.PreferredGeographicMap(character, map));
    }

    private void NavigateToMap(int mapId, bool showInstanceDetails)
    {
        var map = maps.Items.Cast<MapDefinition>().FirstOrDefault(m => m.Id == mapId);
        if (map is null) return;
        // Browsing is entirely local and stays put through periodic observation refreshes.
        updating = true;
        try { follow.Checked = false; maps.SelectedItem = map; }
        finally { updating = false; }
        RefreshMap(); SavePreferences();
        if (showInstanceDetails && map.Instance is not null) ShowPoiDialog();
    }
    private void ShowParentMap()
    {
        if (canvas.Tag is int id && MapCatalog.ParentMap(id, character) is { } parent) ShowMap(parent.Id);
    }
    private void ShowTransportDestination(MapPoi destination)
    {
        if(!TransportMapReferences.IsFixedMapPoint(destination,character)||!MapRelevance.Includes(destination,character)
            ||!maps.Items.Cast<MapDefinition>().Any(map=>map.Id==destination.MapId))return;
        ShowMap(destination.MapId);
        canvas.FocusPoi(destination);
        detail.Display(destination,character);
        ShowPoiDialog();
        SavePreferences();
    }
    private void ShowPlayerLocation()
    {
        if (snapshot.MapId is null && InstanceMapCatalog.PlayerMap(character, maps.SelectedItem as MapDefinition, snapshot) is null) return;
        followObservation.Reset();
        updating = true;
        try { follow.Checked = true; }
        finally { updating = false; }
        RefreshMap(); canvas.ResetZoom(); SavePreferences();
    }
    private void RefreshPoints()
    {
        if (maps.SelectedItem is not MapDefinition map) return;
        var travel=TransportDirections.For(navigation,character,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        canvas.TravelNotes = map.Instance is not null ? [] : TransportMapNotes.OnMap(travel,character,hierarchy,map.Id)
            .Select(note=>note.OpenMapId is {} target&&!MapCatalog.For(character).Any(candidate=>candidate.Id==target)?note with{OpenMapId=null}:note).ToList();
        canvas.AccessibleDescription=MapCanvas.ControlsDescription+" "+travel.Text;
        playerLocation.Enabled = snapshot.MapId is not null || InstanceMapCatalog.PlayerMap(character, map, snapshot) is not null;
        // Keep the workspace drag handle and its accessible name without a visible heading.
        mapTitle.AccessibleName = map.Instance is { } instance
            ? instance.Name + (InstanceMapCatalog.Floors(map).Skip(1).Any() ? " · " + instance.FloorName : "")
            : map.Name + (MapCatalog.ParentMap(map.Id, character) is { } parent ? "  ·  Right-click: " + parent.Name : "");
        var referenceNotice = artworkError ?? (GameProduct.Retail(character) ? "" : PublicReferenceVersions.MapNotice(character, PublicNavigationData.SourceClient));
        mapReferenceNotice.Text=referenceNotice;mapReferenceNotice.Visible=referenceNotice.Length>0;mapReferenceNotice.ForeColor=Color.Orange;
        var retail = canvas.RetailTargets ? RetailAtlas.For(character) : null;
        canvas.MapTargets = map.Instance is not null ? [] : retail is not null
            ? RetailMapImage.Targets(retail, map.Id, retailArtworkBuild == retail.Build) : hierarchy.Targets(map.Id)
            .Where(t => t.Kind is not ("Dungeon" or "Raid") && MapCatalog.Maps.Any(m => m.Id == t.MapId)).ToList();
        canvas.RouteJoin=map.Instance is null && navigation.Join is { } join ? hierarchy.VisiblePosition(join.Position, join.MapId, map.Id) : null;
        canvas.Hearthstone=map.Instance is null && navigation.Hearthstone is { } hearth
            && hierarchy.VisiblePosition(hearth.Position, hearth.MapId, map.Id) is { } cast
            ? hearth with { MapId=map.Id, Position=cast } : null;
        var publicPoiCache = GameProduct.Retail(character) ? null : this.publicPoiCache;
        var publicPoints=publicPoiCache?.Points??[];
        var currentMap=GameProduct.Retail(character) ? map : MapCatalog.DisplayMap(map,hierarchy);
        var mapReferences=publicPoiCache?.UpdatedMaps.Contains(map.Id)==true
            ?currentMap.Points.Where(point=>!point.Source.StartsWith("Forever reference · Undying",StringComparison.Ordinal)):currentMap.Points;
        if (GameProduct.Retail(character)) mapReferences=RetailAtlas.PreferObservedPoints(mapReferences,snapshot.Points);
        allPoints = map.Instance is not null ? [.. map.Points,
            .. (GameProduct.Retail(character) ? RetailAtlas.For(character).ObservedFlightPoints(character,snapshot.Points)
                .Where(point=>point.MapId==map.Id).ToArray() : []),
            .. InstanceMapCatalog.QuestPoints(character, map, DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            .. InstanceMapCatalog.ChatPoints(character, map, DateTimeOffset.UtcNow.ToUnixTimeSeconds())] : [.. mapReferences,
            ..publicPoints.Where(point=>point.MapId==map.Id&&point.Category is "Landmark" or "Dungeon"),
            ..MaterialPoints(map.Id),
            .. (GameProduct.Retail(character) ? RetailAtlas.For(character).ObservedFlightPoints(character, snapshot.Points)
                .Where(point => point.MapId == map.Id).ToArray() : TransportMapReferences.MapPoints(character, map.Id,publicPoints).ToArray()),
            .. QuestMapLocations.Combine(character,
                (character is null ? [] : ResearchMapPins.Resolve(character))
                    .Where(p => p.Valid && p.MapId == map.Id && p.Geometry != "Path"),
                snapshot.Points.Where(p => p.MapId == map.Id)),
            .. (character is { NavigationOptions.Enabled: true } && !showingChatRoute
                ? hierarchy.Routes(LocalNavigationPlanner.LaterGroundPaths(navigation, character.CharacterId), map.Id)
                : []),
            .. hierarchy.Routes(navigation.Paths, map.Id)];
        canvas.StepNumbers = MainAdvice.StepNumbers(character);
        canvas.StopTargets.Clear();
        canvas.Approach = null;
        if (character is not null && map.Instance is null)
            AddAdviceLocations(character, map.Id);
        allPoints=FlightDiscoveryDisplay.Project(allPoints,character);
        Filter();
    }

    private void AddAdviceLocations(CharacterState state, int selectedMap)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var help = showingChatRoute ? null : TravelStepChecks.MapTarget(state, navigation, now);
        var points = MainAdvice.StepLocations(state, now)
            .SelectMany(step => step.Value.Select(location => (Step: step.Key, location.Point, location.Availability, location.Approximate)))
            .OrderBy(location => location.Point.MapId != selectedMap);
        var atlas = GameProduct.Retail(state) ? RetailAtlas.For(state) : null;
        var presented = new Dictionary<string, MapPoi>(StringComparer.Ordinal);
        foreach (var (step, pin, availability, approximate) in points)
        {
            MapPoi point;
            if (pin.MapId == selectedMap)
                point = pin;
            else if (atlas?.ProjectAdviceLocation(state, pin, selectedMap) is { } position)
                point = pin with { MapId = selectedMap, X = position.X, Y = position.Y, AdviceSourceMapId = pin.MapId };
            else continue;
            if (presented.TryAdd(point.Id, point with { AdviceAvailability = availability }))
            {
                canvas.StepNumbers[point.Id] = step;
                if (help != (step, pin.Id)) continue;
                if (companion?.AskForStop is not null
                    && MapStopHelp.Capture(state, step, pin, availability, approximate) is { } stop)
                    canvas.StopTargets[point.Id] = stop;
                if (pin.MapId == selectedMap && TravelStepChecks.ApproachLeg(navigation, pin.Id) is {} leg)
                    canvas.Approach = MapApproach.Project(pin, leg, hierarchy,
                        navigation.TravelProgress?.AtAction == true || leg.AdviceStep != navigation.Route.Legs[0].AdviceStep,
                        navigation.FloorChangeAtStep == step);
            }
        }
        allPoints.RemoveAll(pin => presented.ContainsKey(pin.Id));
        allPoints.AddRange(presented.Values);
    }
    private async Task CheckStartupPublicResources()
    {
        if (startupPublicResources is not null && await EnsureGameData(false)) return;
        if (!GameFiles.Ready(character)) return;
        if (GameProduct.Retail(character)) { await CheckRetailStartup(); return; }
        if(startupPublicResources is not null&&!IsDisposed&&updatePublicPois.Enabled)
            await startupPublicResources.RunWhenReadyAsync(character,CheckStartupRevisions);
    }
    private List<PublicPoiPage> PublicRevisionPages()=>MapCatalog.WorldMaps.Select(map=>new PublicPoiPage(map.Id,map.Points.Select(pin=>pin.SourceUrl)
        .FirstOrDefault(url=>url?.StartsWith("https://undying.app/zones/",StringComparison.Ordinal)==true)??""))
        .Where(page=>page.Url.Length>0).ToList();
    private async Task CheckStartupRevisions()
    {
        if(character is null)return;var captured=character;updatePublicPois.Enabled=false;
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(publicPoiCancellation.Token);timeout.CancelAfter(TimeSpan.FromSeconds(90));
            using var http=PublicRevisionChecks.CreateClient();
            var progress=new Progress<string>(message=>{if(!IsDisposed)publicResourceStatus.Text=message;});
            var client=SqliteKnowledgeStore.ClientKey(captured);
            if(client is null)return;
            var questCheck=checkPublicRevisions is null ? questUpdates.CheckAsync(client,publicPoiCancellation.Token) : Task.FromResult(false);
            List<PublicComponentCheck> results;
            try
            {
                results=await (checkPublicRevisions is null?new PublicRevisionChecks(http,publicPoiDirectory,BundledPublicReferences.DirectoryFor(publicPoiDirectory)).CheckAllAsync(captured,PublicRevisionPages(),progress,timeout.Token)
                    :checkPublicRevisions(http,captured,PublicRevisionPages(),progress,timeout.Token));
            }
            catch(Exception e) when(e is IOException or HttpRequestException or OperationCanceledException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                results=[];
            }
            var questPending=await questCheck;
            if(IsDisposed)return;
            var pending=results.Where(check=>check.ClientKey==client&&check.State==PublicComponentState.UpdateAvailable)
                .DistinctBy(check=>check.Component).Select(check=>PublicComponentUpdates.Describe(check.Component,captured)).ToList();
            publicResourceStatus.Text=pending.Count>0||questPending?"Public revisions: updates available":results.Count==0||results.Any(check=>check.State is PublicComponentState.Failed or PublicComponentState.Unverified)
                ?"Public revisions: using saved data; some revisions unavailable":"Public revisions: unchanged";
            publicResourceStatus.ToolTipText="Checked once this launch. See Help → About → External updates for details.";
            bool SameClient()=>!IsDisposed&&!publicPoiCancellation.IsCancellationRequested&&character is not null&&SqliteKnowledgeStore.ClientKey(character)==client;
            if(pending.Count==0&&!questPending||!SameClient())return;
            // Terrain, map tables and zone points share one atomic generation. If more
            // than one changed, share the same attempt, including any failure.
            var maps=pending.Where(item=>!PublicReferenceAssets.Supports(item.Component)).Select(item=>item.Component).ToArray();
            Task? mapRefresh=null;
            async Task Fetch(PublicResourceComponent component,CancellationToken token)
            {
                if(fetchStartupUpdate is not null){await fetchStartupUpdate(component,token);return;}
                if(maps.Length>1&&maps.Contains(component))
                {
                    mapRefresh??=RunPublicResourceAction(null,true,true,cancellation:token,startup:true);
                    await mapRefresh;
                    return;
                }
                await RunPublicResourceAction(component,true,true,cancellation:token,startup:true);
            }
            using var dialog=new StartupUpdatesForm(pending,Fetch,SameClient,QuestChainUpdates.Name(client),
                questPending ? token=>questUpdates.FetchAsync(client,SameClient,token) : null);
            await dialog.ShowInsideAsync(this,modal:false);
            await dialog.Work;
            if(!IsDisposed)publicResourceStatus.Text=dialog.Failed?"Some public resources could not be updated":
                dialog.Skipped?"Public updates skipped":"Public resource updates complete";
        }
        catch(Exception error) when(error is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException or System.Text.Json.JsonException)
        {if(!IsDisposed)publicResourceStatus.Text="Public revisions: using saved data; check unavailable";}
        finally{if(!IsDisposed)updatePublicPois.Enabled=true;}
    }
    private async Task UpdatePublicPois(bool automatic=false)
    {
        await EnsureGameData(true);
        if (IsDisposed || downloadingGameData || !GameFiles.Ready(character) || character is null && ActiveProduct == "Retail") return;
        if (GameProduct.Retail(character)) { await RetailUpdates(true); return; }
        await RunPublicResourceAction(null,true,automatic);
    }
    private async void ShowComponentUpdates()
    {
        await EnsureGameData(true);
        if (IsDisposed || downloadingGameData || !GameFiles.Ready(character) || character is null && ActiveProduct == "Retail") return;
        if (GameProduct.Retail(character)) { _ = RetailUpdates(false); return; }
        if(componentUpdates is null||componentUpdates.IsDisposed)
        {
            componentUpdates=new ComponentUpdatesForm(()=>character,publicPoiDirectory,()=>!updatePublicPois.Enabled,
                (component,fetch,progress,token)=>RunPublicResourceAction(component,fetch,true,progress,token),questUpdates);
            componentUpdates.BatchFinished+=failure=>
            {
                if(IsDisposed||Disposing)return;
                publicResourceStatus.Text=failure is null?"Public resource updates complete":"Some public resources could not be updated";
                publicResourceStatus.ToolTipText=failure??"All selected updates completed.";
                if(failure is not null)_=EmbeddedDialogs.NotifyAsync(this,"Previous data retained for failed updates.\n\n"+failure,"Public resource updates");
            };
        }
        _ = componentUpdates.ShowInsideAsync(this, modal: false);
    }
    private async Task RunPublicResourceAction(PublicResourceComponent? component,bool fetch,bool automatic,
        IProgress<string>? observer=null,CancellationToken cancellation=default,bool startup=false)
    {
        if (GameProduct.Retail(character)) throw new InvalidOperationException("Reopen External updates for Retail.");
        if(!startup&&!updatePublicPois.Enabled)return;
        if(character is null){if(component is not null)throw new InvalidOperationException("Select a character with game build information.");_ = EmbeddedDialogs.NotifyAsync(this,"Select a character before updating public POIs.","Public POIs");return;}
        var captured=character;updatePublicPois.Enabled=false;
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(publicPoiCancellation.Token,cancellation);timeout.CancelAfter(TimeSpan.FromMinutes(10));
            if(component is {} revisionComponent&&!fetch)
            {
                using var revisionHttp=PublicRevisionChecks.CreateClient();
                await new PublicRevisionChecks(revisionHttp,publicPoiDirectory,BundledPublicReferences.DirectoryFor(publicPoiDirectory)).CheckAsync(captured,revisionComponent,PublicRevisionPages(),observer,timeout.Token);
                if(!IsDisposed)publicResourceStatus.Text="Public revision check completed";
                return;
            }
            using var http=PublicResourceDownloads.CreateClient(publicPoiDirectory);http.Timeout=TimeSpan.FromSeconds(90);http.DefaultRequestHeaders.UserAgent.ParseAdd("AzerothAICompanion-PublicReferences/1.0");
            var pages=MapCatalog.WorldMaps.Select(map=>new PublicPoiPage(map.Id,map.Points.Select(pin=>pin.SourceUrl)
                .FirstOrDefault(url=>url?.StartsWith("https://undying.app/zones/",StringComparison.Ordinal)==true)??""))
                .Where(page=>page.Url.Length>0).ToList();
            var progress=new Progress<string>(message=>{observer?.Report(message);if(!IsDisposed&&!updatePublicPois.Enabled){updatePublicPois.Text=message;publicResourceStatus.Text=message;}});
            var updater=new PublicMapUpdates(http);
            if(component is {} asset&&PublicReferenceAssets.Supports(asset))
            {
                var assetUpdater=new ReferenceAssetUpdater(http);
                if(fetch)
                {
                    var changed=await assetUpdater.Fetch(publicPoiDirectory,captured,asset,progress,timeout.Token);
                    new PublicRevisionChecks(http,publicPoiDirectory).CollectionCompleted(captured,asset);
                    if(!IsDisposed){publicResourceStatus.Text=changed?"Public component: updated":"Public component: up to date";RefreshAssetCatalogues();RefreshMap();}
                }
                else
                {
                    var checkedAsset=await assetUpdater.Check(publicPoiDirectory,captured,asset,progress,timeout.Token);
                    if(!IsDisposed)publicResourceStatus.Text=checkedAsset.State==PublicComponentState.Current?"Public component: up to date":"Public component: fetch available";
                }
                return;
            }
            if(component is {} selected&&!fetch)
            {
                var check=await updater.CheckComponentAsync(publicPoiDirectory,captured,selected,pages,progress,timeout.Token);
                publicResourceStatus.Text=check.State==PublicComponentState.Current?"Public component: up to date":"Public component: fetch available";
                return;
            }
            var result=component is {} requested?await updater.FetchComponentAsync(publicPoiDirectory,captured,requested,pages,progress,timeout.Token):
                await (checkPublicResources is null?updater.RefreshIfChangedAsync(publicPoiDirectory,captured,pages,progress,timeout.Token)
                    :checkPublicResources(http,captured,pages,progress,timeout.Token));
            var retainedZones=result.Snapshot?.RetainedZones==true;
            foreach(var collected in new[]{PublicResourceComponent.TerrainTransport,PublicResourceComponent.MapTables,PublicResourceComponent.ZonePois})
                if((component is null||component==collected||result.Updated)&&!(retainedZones&&collected==PublicResourceComponent.ZonePois))
                    new PublicRevisionChecks(http,publicPoiDirectory).CollectionCompleted(captured,collected);
            if(component is null)new PublicComponentChecks(publicPoiDirectory).RecordAllCurrent(captured,retainedZones);
            if(result.Snapshot is {} updated)publicPoiCache=updated;
            if(IsDisposed)return;
            if(result.Updated)ConnectMapNames();
            publicResourceStatus.Text=result.Updated?"Public resources: updated":"Public resources: up to date";
            publicResourceStatus.ToolTipText="Checked "+DateTime.Now.ToString("g")+" · terrain source "+PublicNavigationData.SourceClient;
            RefreshMap();
            if(!automatic)_ = EmbeddedDialogs.NotifyAsync(this,result.Updated?$"Updated terrain, transport connections and {publicPoiCache?.Points.Count??0} public POIs.\n\nSaved locally for the next start. Existing map filters and travel eligibility still apply.\nTerrain source: {PublicNavigationData.SourceClient}":"Public map resources are already up to date.","Public maps");
        }
        catch(OperationCanceledException) when(startup&&cancellation.IsCancellationRequested)
        {
            if(!IsDisposed)publicResourceStatus.Text="Public updates skipped";
            throw;
        }
        catch(OperationCanceledException)
        {
            foreach(var selected in component is {} requested?new[]{requested}:Enum.GetValues<PublicResourceComponent>().Where(value=>!PublicReferenceAssets.Supports(value)).ToArray())
                new PublicComponentChecks(publicPoiDirectory).RecordFailure(selected,captured,"Check cancelled or timed out; saved data retained.");
            if(!IsDisposed){publicResourceStatus.Text="Public resources: check timed out · using saved data";if(!automatic)_ = EmbeddedDialogs.NotifyAsync(this,"The public map update was cancelled or timed out. Previous data remains available.","Public maps");}
            if(component is not null||startup)throw;
        }
        catch(Exception error)
        {
            foreach(var selected in component is {} requested?new[]{requested}:Enum.GetValues<PublicResourceComponent>().Where(value=>!PublicReferenceAssets.Supports(value)).ToArray())
                new PublicComponentChecks(publicPoiDirectory).RecordFailure(selected,captured,error.Message);
            if(!IsDisposed){publicResourceStatus.Text="Public resources: update unavailable · using saved data";publicResourceStatus.ToolTipText=error.Message;if(!automatic)_ = EmbeddedDialogs.NotifyAsync(this,"Public maps could not be updated. Previous data remains available.\n\n"+error.Message,"Public maps");}
            if(component is not null||startup)throw;
        }
        finally{if(!IsDisposed){updatePublicPois.Enabled=!startup;updatePublicPois.Text="Update maps and POIs from public sources…";}}
    }
    private bool IsVisiblePin(MapPoi p) =>
        p.Valid && !p.Personal && (p.AdviceAvailability.HasValue || MapRelevance.Includes(p, character))
            && (!categories.TryGetValue(p.Category, out var category) || category.Checked)
            && (p.Category == "Route" || (p.Source.StartsWith("AI research", StringComparison.Ordinal)
                ? sources["Research pins"].Checked : p.Source.StartsWith("Exported game", StringComparison.Ordinal)
                    ? sources["Game POIs"].Checked : sources["Reference POIs"].Checked));
    private void Filter()
    {
        canvas.Points = allPoints.Where(IsVisiblePin)
            .Select(p => p.Category is "Mining" or "Herbalism" ? p with { Notes = p.Notes + "\nRequires skill " + p.GatheringRequiredSkill
                + " · No skill-ups from node at " + p.GatheringNoSkillUpAt + "\n" + (MapRelevance.Gathering(p, character) == MapRelevance.GatheringState.NoSkillUps
                    ? "Yellow: no further skill-ups at your current skill or training cap." : "Orange: skill-ups are still possible, not guaranteed.") } : p).ToList();
        if (canvas.RegionPreview is {} preview)
        {
            mapReferenceNotice.Text = canvas.ShowingRegionPreview ? preview.Label
                : "Schematic view · No verified position overlay for the regional illustration.";
            canvas.AccessibleName = mapReferenceNotice.Text;
        }
        canvas.RefreshPoiTooltip();
        canvas.Invalidate();
    }
    private void ToggleFullScreen()
    {
        var wasUpdating = updating;
        updating = true;
        try
        {
            if (!fullScreen)
            {
                normalState = WindowState; normalBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                WindowState = FormWindowState.Normal; FormBorderStyle = FormBorderStyle.None; Bounds = Screen.FromControl(this).Bounds; fullScreen = true;
                if (MainMenuStrip is { } menu)
                {
                    foreach (var item in menu.Items.OfType<ToolStripMenuItem>()) item.HideDropDown();
                    menu.Hide();
                }
                fullScreenClose.Show(); fullScreenClose.BringToFront();
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable; Bounds = normalBounds; WindowState = normalState; fullScreen = false;
                MainMenuStrip?.Show();
                fullScreenClose.Hide();
            }
        }
        finally { updating = wasUpdating; }
        ScheduleViewSave();
    }
    private MapViewSettings CaptureView()
    {
        var bounds = fullScreen ? normalBounds : WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        var screen = Screen.FromControl(this);
        return new(bounds.Left, bounds.Top, bounds.Width, bounds.Height, screen.DeviceName,
            screen.WorkingArea.Left, screen.WorkingArea.Top,
            (fullScreen ? normalState : WindowState) == FormWindowState.Maximized, fullScreen,
            split is null ? companion!.Workspace!.Current.OuterFraction :
                (double)split.Panel2.Width / Math.Max(1, split.ClientSize.Width - split.SplitterWidth), null,
            companion?.ChatFraction ?? viewSettings?.ChatFraction ?? MapViewSettings.DefaultChatFraction,
            companion?.Workspace?.Current ?? viewSettings?.Layout);
    }
    private void ScheduleViewSave()
    {
        if (updating || !viewReady || preferenceCharacter is null || WindowState == FormWindowState.Minimized) return;
        viewSettings = CaptureView();
        viewSaveTimer.Stop(); viewSaveTimer.Start();
    }
    private void RestoreView()
    {
        var saved = viewSettings ?? defaultView;
        if (saved is null) return;
        if (fullScreen) ToggleFullScreen();
        WindowState = FormWindowState.Normal;
        var screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == saved.Monitor)
            ?? Screen.PrimaryScreen ?? Screen.FromControl(this);
        MinimumSize = new(Math.Min(defaultMinimumSize.Width, screen.WorkingArea.Width),
            Math.Min(defaultMinimumSize.Height, screen.WorkingArea.Height));
        StartPosition = FormStartPosition.Manual;
        Bounds = MapWindowPlacement.RestoreBounds(saved, screen.WorkingArea, MinimumSize);
        if (saved.Maximized) WindowState = FormWindowState.Maximized;
        if (saved.FullScreen) ToggleFullScreen();
        PerformLayout();
        if (split is null) { companion!.Workspace!.Restore(saved); return; }
        var available = split.ClientSize.Width - split.SplitterWidth;
        var fraction = double.IsFinite(saved.MapFraction) ? Math.Clamp(saved.MapFraction, 0, 1) : .64;
        if (available >= split.Panel1MinSize + split.Panel2MinSize)
            split.SplitterDistance = Math.Clamp(available - (int)Math.Round(available * fraction),
                split.Panel1MinSize, available - split.Panel2MinSize);
    }
    protected override void OnShown(EventArgs e)
    {
        updating = true;
        try { defaultView = CaptureView(); RestoreView(); viewReady = true; }
        finally { updating = false; }
        base.OnShown(e);
        _=CheckStartupPublicResources();
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (!e.Cancel) { viewSaveTimer.Stop(); SavePreferences(); }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            publicPoiCancellation.Cancel();
            if (companion is not null)
            {
                companion.PanelLayoutChanged -= ScheduleViewSave;
            }
            poiDialog.Dispose();
            mapVersionMenu.Dispose();
            dungeonDiagram?.Image.Dispose();
            dungeonDiagram = null;
            navigationDisplay.Dispose();viewSaveTimer.Dispose(); timer.Dispose(); visualPositionTimer.Dispose(); closeTip.Dispose();
        }
        base.Dispose(disposing);
    }
}

