using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
namespace AzerothAICompanion.Bridge;
static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        string? Option(string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
        try
        {
            // Single-file assemblies are loaded on demand: never allow an open bundle to be renamed or overwritten.
            using var executableLease = ExecutableLease.Acquire(Environment.ProcessPath
                ?? throw new InvalidOperationException("Unable to locate the running executable."));
            if (args is ["--apply-update"]) return PortableUpdate.Apply();
            if (args is ["--after-update" or "--after-collector-update", var token] && Guid.TryParseExact(token, "N", out var id))
                _ = PortableUpdate.CleanupAsync(id);
            var data = WritableData();
            var configPath = Option("--config") ?? Path.Combine(data, "Settings.json");
            using var instance = args.Any(a => a is "--install-addon" or "--diagnose" or "--smoke-test" or "--verify-chat" or "--research-navigation" or "--import-navigation" or "--navigation-report")
                ? null : new SingleInstanceActivation(requestLegacyClose: SingleInstanceActivation.CloseLegacyWindow);
            if (instance is { IsPrimary: false })
            {
                MessageBox.Show("The previous AzerothAICompanion has not finished closing. This launch will exit without starting a second desktop. Close the previous window and try again.",
                    "AzerothAICompanion is still closing", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 1;
            }
            var legacy = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIAssistant", "bridge.json");
            var source = File.Exists(configPath) ? configPath : File.Exists(legacy) ? legacy : configPath;
            var settings = BridgeSettings.Load(source);
            if (source == legacy) settings = settings with { StateDirectory = data,
                AuthenticationDirectory = settings.StateDirectory };
            else if (!File.Exists(source)) settings = settings with { StateDirectory = data, InstallationSetupCompleted = false };
            if (args.Length == 0 && PortableUpdate.Offer(settings)) return 0;
            if (args is ["--after-collector-update", var updateId] && Guid.TryParseExact(updateId, "N", out _))
                PortableUpdate.ShowReloadReminder();
            var game = settings.GameDirectory.Length > 0 ? settings.GameDirectory : BundledAssets.FindGames().FirstOrDefault() ?? "";
            settings = settings with
            {
                GameDirectory = game,
                SavedVariablesPath = settings.SavedVariablesPath.Length > 0 ? settings.SavedVariablesPath : BundledAssets.FindExports(game).FirstOrDefault() ?? "",
                CodexExecutable = BundledAssets.Codex(data, settings.CodexExecutable)
            };
            settings.Validate();
            if (args.Contains("--smoke-test"))
                GameFiles.UseFixtures(Option("--game-fixtures") ?? Path.GetFullPath("vendor"));
            else if (!args.Contains("--install-addon"))
                GameDataStartup.Restore(settings.StateDirectory);
            if (args.Contains("--import-navigation") || args.Contains("--navigation-report"))
                return NavigationReferenceAsync(settings, Option("--character"), Option("--import-navigation"), Option("--report"))
                    .GetAwaiter().GetResult() ? 0 : 2;
            if (args.Contains("--research-navigation"))
            {
                foreach (var process in new[] { "AzerothAICompanion", "AIAssistant" }.SelectMany(System.Diagnostics.Process.GetProcessesByName))
                    using (process) if (process.Id != Environment.ProcessId && !process.HasExited)
                        throw new InvalidOperationException("Close the app before the explicit navigation research command so its character store has one writer.");
                return ResearchNavigationAsync(settings, Option("--character"), Option("--report"), args.Contains("--recover-navigation")).GetAwaiter().GetResult() ? 0 : 2;
            }
            if (args.Contains("--install-addon"))
            {
                var target = BundledAssets.InstallAddon(Option("--install-addon") ?? game, data);
                WriteResult(Option("--report"), new { success = true, addonDirectory = target, filesVerified = BundledAssets.AddonFiles.Length });
                return 0; // Explicit command-line action is consent; normal UI asks before installing.
            }
            if (args.Contains("--diagnose"))
            {
                DiagnoseAsync(settings, Option("--report")).GetAwaiter().GetResult(); return 0;
            }
            if (args.Contains("--smoke-test"))
            {
                if (args.Contains("--check-updater")) PortableUpdate.SmokeHandoffAsync().GetAwaiter().GetResult();
                SmokeAsync(settings, Option("--report")).GetAwaiter().GetResult(); return 0;
            }
            if (args.Contains("--verify-chat"))
            {
                return VerifyChatAsync(settings, Option("--report")).GetAwaiter().GetResult() ? 0 : 2;
            }
            settings.Save(configPath);
            var runtime = new RuntimeSettings(settings);
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = [], ContentRootPath = data });
            builder.Logging.ClearProviders();
            builder.Logging.AddProvider(new LocalLogging(Path.Combine(data, "Logs")));
            builder.Services.AddSingleton(runtime);
            builder.Services.AddSingleton(new SqliteCharacterStore(settings.StateDirectory,
                settings.AuthenticationDirectory.Length > 0 ? settings.AuthenticationDirectory : null));
            builder.Services.AddSingleton<ICodexRpc>(_ => new CodexRpcClient(settings.CodexExecutable, settings.CodexWorkspace));
            builder.Services.AddSingleton(sp => new SubscriptionUsageMonitor(runtime, sp.GetRequiredService<ICodexRpc>(), TimeProvider.System));
            builder.Services.AddHostedService(sp => sp.GetRequiredService<SubscriptionUsageMonitor>());
            builder.Services.AddSingleton<SubscriptionAdvisor>();
            builder.Services.AddSingleton(sp => new WowheadItemResolver(new SqliteKnowledgeStore(settings.StateDirectory), TimeProvider.System));
            builder.Services.AddSingleton<IAdvisor>(sp => new ResearchCachingAdvisor(sp.GetRequiredService<SubscriptionAdvisor>(),
                new SqliteKnowledgeStore(settings.StateDirectory), TimeProvider.System));
            builder.Services.AddSingleton(sp => new ObservationEngine(sp.GetRequiredService<SqliteCharacterStore>(),
                sp.GetRequiredService<IAdvisor>(), TimeProvider.System, new SqliteKnowledgeStore(settings.StateDirectory), () => runtime.Current.AutomaticAdvice));
            builder.Services.AddSingleton<BridgeWorker>();
            builder.Services.AddHostedService(sp => sp.GetRequiredService<BridgeWorker>());
            builder.Services.AddSingleton(sp => new VisualLocationReceiver(runtime,
                () => sp.GetRequiredService<BridgeWorker>().ReceptionIds(), new DesktopVisualLocationCapture(), TimeProvider.System,
                export => sp.GetRequiredService<BridgeWorker>().QueueVisualContext(export),
                (id, blocked, at) => sp.GetRequiredService<BridgeWorker>().ObserveVisualBlocked(id, blocked, at),
                notice => sp.GetRequiredService<BridgeWorker>().QueuePriorityEvent(notice),
                status => sp.GetRequiredService<ILogger<VisualLocationReceiver>>().LogInformation("Visual context: {Status}", status),
                () => sp.GetRequiredService<BridgeWorker>().SavedContexts,
                () => sp.GetRequiredService<BridgeWorker>().AllowDiscovery));
            builder.Services.AddHostedService(sp => sp.GetRequiredService<VisualLocationReceiver>());
            using var host = builder.Build();
            host.StartAsync().GetAwaiter().GetResult();
            var worker = host.Services.GetRequiredService<BridgeWorker>();
            var showInstallationGuide = args.Contains("--guided-setup") || runtime.Current.NeedsInstallationSetup(worker.HasProfiles);
            using var desktop = new DesktopContext(worker, runtime, configPath,
                host.Services.GetRequiredService<VisualLocationReceiver>(), instance, host.Services.GetRequiredService<SubscriptionUsageMonitor>(),
                host.Services.GetRequiredService<ILogger<DesktopContext>>(), showInstallationGuide, host.Services.GetRequiredService<ICodexRpc>());
            Application.Run(desktop);
            using var shutdown = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            host.StopAsync(shutdown.Token).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception error)
        {
            if (Option("--report") is { } report)
                WriteResult(report, new { success = false, errorType = error.GetType().Name, message = error.Message });
            else MessageBox.Show(error.Message, "AzerothAICompanion", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
    private static string WritableData()
    {
        var adjacent = Path.Combine(AppContext.BaseDirectory, "Data");
        try
        {
            Directory.CreateDirectory(adjacent);
            var probe = Path.Combine(adjacent, Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(probe, ""); File.Delete(probe); return adjacent;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AzerothAICompanion", "PortableData");
            var previous = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AIAssistant", "PortableData");
            if (!Directory.Exists(fallback) && Directory.Exists(previous)) return previous;
            Directory.CreateDirectory(fallback); return fallback;
        }
    }
    private static void WriteResult(string? path, object report)
    {
        var text = JsonSerializer.Serialize(report, new JsonSerializerOptions(Protocol.Json) { WriteIndented = true });
        if (path is null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, text);
    }
    private static async Task DiagnoseAsync(BridgeSettings settings, string? report)
    {
        using var rpc = new CodexRpcClient(settings.CodexExecutable, settings.CodexWorkspace);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var account = await SubscriptionAccount.AccountStatusAsync(rpc, timeout.Token);
        var models = account == "chatgpt" ? await SubscriptionModels.ReadAsync(rpc, timeout.Token, signedIn: true) : null;
        var selected = models?.Resolve(settings.Model);
        PlanUsage? planUsage = null;
        if (account == "chatgpt")
        {
            try { planUsage = PlanUsage.Read(await rpc.RequestAsync("account/rateLimits/read", new { }, timeout.Token), selected!); }
            catch (Exception) { /* Optional quota metadata does not change the connection diagnosis. */ }
        }
        ObservationExport? export = null; string? importError = null;
        if (File.Exists(settings.SavedVariablesPath))
        {
            try
            {
                var lua = await File.ReadAllTextAsync(settings.SavedVariablesPath);
                if (!System.Text.RegularExpressions.Regex.IsMatch(lua, @"(?m)^(?:AzerothAICompanion|AIAssistant)Export\s*=\s*nil(?:\s|$)"))
                    export = ObservationProtocol.Read(LuaExchange.ReadExport(lua));
            }
            catch (Exception error) { importError = error.Message; }
        }
        WriteResult(report, new { success = true, accountType = account, selectedModel = selected,
            subscriptionUsage = planUsage, mostUsedSubscriptionWindow = planUsage?.MostUsed,
            selectedModelAvailable = selected != null, navigationModel = models?.Resolve(settings.NavigationModel),
            navigationModelAvailable = models != null, contextSharingEnabled = true,
            automaticAdviceEnabled = settings.AutomaticAdvice, supportedGameFound = Directory.Exists(settings.GameDirectory),
            transport = "SavedVariables on UI reload/logout; read-only, one-way; no live telemetry",
            experimentalVisualCaptureEnabled = settings.EnableVisualLocationCapture,
            experimentalVisualContextImportEnabled = settings.EnableVisualContextImport,
            visualCapturePerformed = false,
            exportSchema = export?.SchemaVersion, exportObservedAt = export?.ObservedAt, exportSections = export?.Sections.Count,
            exportEvents = export?.Events.Count, importError, bundledHelper = File.Exists(settings.CodexExecutable),
            runtimeLocation = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), runtimeVersion = Environment.Version.ToString(),
            processArchitecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            providerRequestSent = false });
    }
    private static async Task SmokeAsync(BridgeSettings settings, string? report)
    {
        if (IntelligenceClient.Available)
            await IntelligenceClient.PrepareAsync(new(1, Guid.NewGuid(), "chat", true, false, false,
                false, false, false, false, 5, false), CancellationToken.None);
        var temporary = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-smoke-" + Guid.NewGuid().ToString("N"));
        // Exercise the verified external fixtures without network access or player data.
        BundledPublicReferences.Load(temporary);
        var bundledReferences=PublicNavigationData.Current is not null&&Enum.GetValues<PublicResourceComponent>()
            .Where(PublicReferenceAssets.Supports).All(component=>PublicReferenceAssets.Current(component) is not null);
        var store = new SqliteCharacterStore(temporary);
        await store.SaveAsync(new CharacterState { CharacterId = "smoke" }, CancellationToken.None);
        var restored = await store.LoadAsync("smoke", CancellationToken.None);
        using var conversation = new AdviceView(() => (null, "Smoke test. No AI request."), compact: true);
        using var form = new MapForm(() => [], temporary, ObservationEngine.GeneralChat, companion: conversation);
        form.CreateControl(); form.PerformLayout();
        using var dialog = new SettingsDialog(settings);
        dialog.CreateControl(); dialog.PerformLayout();
        var helper = File.Exists(settings.CodexExecutable);
        var toolRuntime = File.Exists(Path.Combine(Path.GetDirectoryName(settings.CodexExecutable)!, "codex-code-mode-host.exe"));
        using var currentProcess = System.Diagnostics.Process.GetCurrentProcess();
        var processDependency = currentProcess.Id > 0;
        using var mapArt = MapCatalog.Image(MapCatalog.Maps.First(m => m.Id == 1432));
        var retailAtlas = RetailAtlas.For(null);
        var mapsReady = retailAtlas.World.Count > 0 && retailAtlas.Floors.Count > 0
            && retailAtlas.Records().Any(record => record.Dataset == "transport")
            && MapCatalog.Maps.Count >= 48 && mapArt?.Width == 1002 && mapArt.Height == 668;
        var dungeon = InstanceMapCatalog.Maps.First(m => m.Instance!.Kind == "Dungeon");
        var raid = InstanceMapCatalog.Maps.First(m => m.Instance!.Kind == "Raid");
        using var dungeonArt = MapCatalog.Image(dungeon);
        using var raidArt = MapCatalog.Image(raid);
        var instanceMapsReady = dungeonArt?.Width == 1002 && dungeonArt.Height == 668
            && raidArt?.Width == 1002 && raidArt.Height == 668
            && InstanceMapCatalog.Maps.All(m => InstanceGuideLinks.For(m) is not null)
            // Publisher coverage can shrink or move bosses to an unplaced list. A fixed
            // historical marker count must not reject an otherwise valid updated atlas.
            && InstanceMapCatalog.Maps.Any(m => m.Points.Count > 0)
            && InstanceMapCatalog.Maps.SelectMany(m => m.Points).All(pin => pin.Valid && pin.Category == "Boss");
        var location = new VisualLocationPacket(VisualLocationPacket.HashCharacter("smoke"), 1432, .35, .47, 1.2, 1000, 1);
        using var strip = VisualStripCodec.RenderBinaryFixture(location);
        var visualCodec = VisualStripCodec.Find(strip) == location;
        var compressed = VisualContextCompression.Encode(System.Text.Encoding.UTF8.GetBytes("{\"fixture\":true}"));
        var contextPacket = new VisualContextPacket(location.CharacterHash, VisualLocationPacket.Checksum(compressed), 1000, 1000,
            compressed.Length, 0, 1, compressed, false);
        using var contextStrip = VisualContextStripCodec.RenderBinaryFixture(contextPacket);
        var decoded = VisualContextStripCodec.Find(new VisualPixels(contextStrip));
        var contextCodec = decoded is not null && decoded.Encode().SequenceEqual(contextPacket.Encode());
        var deltaPacket=contextPacket with{IsDelta=true,BaseHash=123};
        using var deltaStrip=VisualContextStripCodec.RenderBinaryFixture(deltaPacket);
        var decodedDelta=VisualContextStripCodec.Find(new VisualPixels(deltaStrip));
        var deltaCodec=decodedDelta?.IsDelta==true && decodedDelta.BaseHash==123 && decodedDelta.Encode().SequenceEqual(deltaPacket.Encode());
        var zlibBytes=VisualContextCompression.Encode("{\"fixture\":true}"u8,VisualContextEncoding.Zlib);
        var zlibPacket=deltaPacket with {Encoding=VisualContextEncoding.Zlib,TotalBytes=zlibBytes.Length,
            Payload=zlibBytes,TransferHash=VisualLocationPacket.Checksum(zlibBytes)};
        using var zlibStrip=VisualContextStripCodec.RenderBinaryFixture(zlibPacket);
        var zlibDecoded=VisualContextStripCodec.Find(new VisualPixels(zlibStrip));
        var zlibCodec=zlibDecoded?.Encoding==VisualContextEncoding.Zlib && zlibDecoded.IsDelta
            && VisualContextCompression.Decode(zlibDecoded.Payload,zlibDecoded.Encoding).AsSpan().SequenceEqual("{\"fixture\":true}"u8);
        using var changedStrip=VisualContextStripCodec.RenderBinaryFixture(deltaPacket,channel:VisualContextChannel.Changes);
        var changedDecoded=VisualContextStripCodec.Find(new VisualPixels(changedStrip),VisualContextChannel.Changes);
        var changedCodec=changedDecoded is not null && changedDecoded.Encode().SequenceEqual(deltaPacket.Encode());
        var notice=new PriorityEventNotice(4,"event","smoke","smoke-session",1,"level_changed",1000,1000,1);
        var noticeBytes=VisualContextCompression.Encode(JsonSerializer.SerializeToUtf8Bytes(notice,Protocol.Json));
        var noticePacket=new VisualContextPacket(location.CharacterHash,VisualLocationPacket.Checksum(noticeBytes),1000,1000,
            noticeBytes.Length,0,1,noticeBytes,false);
        using var noticeStrip=VisualContextStripCodec.RenderBinaryFixture(noticePacket,channel:VisualContextChannel.Event);
        var noticeDecoded=VisualContextStripCodec.Find(new VisualPixels(noticeStrip),VisualContextChannel.Event);
        var priorityCodec=noticeDecoded is not null && PriorityEventNotice.Read(noticeDecoded,1000)==notice;
        using var preferenceDialog=new CharacterPreferencesDialog(new(){CharacterId="smoke"});
        preferenceDialog.CreateControl(); preferenceDialog.PerformLayout();
        using var onboardingWizard=new CharacterOnboardingWizard(new(){CharacterId="smoke"});
        onboardingWizard.CreateControl(); onboardingWizard.PerformLayout();
        var onboarding=onboardingWizard.Name=="CharacterOnboarding" && onboardingWizard.Value.Playstyle is null;
        using var formatted=new RichTextBox(); MarkdownView.Set(formatted,"- **Ready** for the next step.");
        var markdown=formatted.Text=="• Ready for the next step.";
        using var emojiChat=new ChatLogText {ReadOnly=true};
        const string emojiFixture="Ready 🛡️ 👍🏽 🇳🇱 👩‍💻 1️⃣";
        MarkdownView.Set(emojiChat,emojiFixture);
        var emoji=emojiChat.EmojiCount==5 && emojiChat.Rtf?.Contains("\\pngblip",StringComparison.Ordinal)==true
            && emojiChat.CopyText(0,emojiChat.TextLength)==emojiFixture && emojiChat.ReadOnly;
        var terrain=LocalTerrain.Bundled;
        var localPath=terrain.Find(terrain.World(1431,new(.739389,.446821))!,terrain.World(1431,new(.776,.444))!);
        var localRouting=localPath is {Points.Count:>2,Yards:>100 and <300};
        using var about=new AboutForm();about.CreateControl();
        var credits=AboutForm.ReadNotice("Credits.THIRD-PARTY-NOTICES.md");
        var aboutCredits=about.Text=="About AzerothAICompanion" && credits.Contains("C_QuestLog",StringComparison.Ordinal)
            && credits.Contains("nether.wowhead.com",StringComparison.Ordinal)
            && AboutForm.ReadNotice("LocalNavigation.LICENSE").Contains("GNU GENERAL PUBLIC LICENSE",StringComparison.Ordinal)
            && AboutForm.ReadNotice("LocalNavigation.THIRD_PARTY.md").Length>0;
        var componentFixture=new CharacterState{Sections=new(){["client"]=new("available",1000,new()
            {["flavor"]="Forever",["version"]="1.60.1",["build"]="71309",["collectorVersion"]="0.6.30"})}};
        using var updates=new ComponentUpdatesForm(()=>componentFixture,temporary,()=>false,(_,_,_,_)=>Task.CompletedTask);
        updates.CreateControl();updates.RefreshStatus();
        var componentUpdates=PublicMapImageCodec.Smoke()&&updates.Controls.Find("ComponentActionTerrainTransport",true).Length==1
            &&updates.Controls.Find("ComponentActionFishingCatalogue",true).Length==1
            &&updates.Controls.Find("ObservedGameBuild",true).Single().Text.Contains("71309",StringComparison.Ordinal);
        using var fishingBrowser=new FishingCatalogueForm(1432,_=>{});fishingBrowser.CreateControl();
        using var memoryReview=new PlayerMemoryReviewForm(componentFixture);memoryReview.CreateControl();
        var objectiveFixture = componentFixture with { CharacterId = "objective-smoke", SessionId = "fixture" };
        objectiveFixture = PlayerObjectives.Apply(objectiveFixture, new("Create", "objective:smoke", new("A synthetic player objective")), 1000);
        objectiveFixture = PlayerObjectives.Apply(objectiveFixture, new("Accept", "objective:smoke"), 1000);
        await store.SaveAsync(objectiveFixture, CancellationToken.None);
        var restoredObjectives = await store.LoadAsync(objectiveFixture.CharacterId, CancellationToken.None);
        using var objectivesReview = new PlayerObjectivesForm(objectiveFixture,
            (_, _, command) => Task.FromResult(PlayerObjectives.Apply(objectiveFixture, command, 1000)));
        objectivesReview.CreateControl();
        var persistentObjectives = restoredObjectives?.Objectives.Items.Single().Status == ObjectiveStatus.Active
            && StrategicPlanning.Capture(objectiveFixture, 1000).Intentions.Single().ObjectiveId == "objective:smoke"
            && objectivesReview.Controls.Find("ObjectiveTitle", true).Length == 1;
        var goalProfile = new GoalPreferenceProfile { Goals = [new("story", "Synthetic story preference", 6000), new("role", "Synthetic role preference", 4000)] };
        goalProfile = GoalPreferences.Apply(goalProfile, new("Weight", "story", 6500), "fixture", 1000);
        var sharedProfile = await store.LoadPlayerStrategyAsync(CancellationToken.None);
        var strategicFixture = objectiveFixture with { Preferences = objectiveFixture.Preferences with { GoalPreferences = goalProfile }, SharedStrategy = sharedProfile };
        strategicFixture = StrategicResources.Apply(strategicFixture, new("Reserve", "reserve:smoke", "Synthetic protected budget", Kind: "Gold", Amount: 500), 1000);
        await store.SaveAsync(strategicFixture, CancellationToken.None);
        var strategicRestored = await store.LoadAsync(strategicFixture.CharacterId, CancellationToken.None);
        using var gameplayProfile = new GameplayProfileForm(strategicFixture,
            (_, _, command) => Task.FromResult(StrategicOrchestrator.Apply(strategicFixture, command, 1000)));
        gameplayProfile.CreateControl();
        var strategicIntelligence = strategicRestored?.Preferences.GoalPreferences == goalProfile
            && StrategicResources.Capture(strategicRestored!, 1000).GoldReserved == 500
            && gameplayProfile.Controls.Find("SaveGameplayProfile", true).Length == 1
            && StrategicToolSession.Definitions().Count == 6;
        var sequentialOnboarding = CharacterOnboardingWizard.Stages.SequenceEqual(new[] { "Describe", "Analyse", "Your goals", "Balance", "Your companion", "Done" })
            && onboardingWizard.Controls.Find("UseDescriptionExample", true).Length == 1
            && onboardingWizard.Controls.Find("GoalListEditor", true).Length == 1;
        var localReview=!memoryReview.SaveButton.Enabled&&memoryReview.Expected==PlayerMemory.Fingerprint(componentFixture);
        var toolState=componentFixture with {CharacterId="smoke"};
        var observedFloor=InstanceMapCatalog.Maps.FirstOrDefault(map=>map.Instance?.UiMapId is >0);
        var floorState=toolState with{Telemetry=new("available",1000,new(){["mapId"]=observedFloor?.Instance?.UiMapId,["x"]=.3,["y"]=.4})};
        var instanceFloorFollowing=observedFloor is not null
            &&InstanceMapCatalog.PlayerMap(floorState,null)?.Id==observedFloor.Id
            &&InstanceMapCatalog.VisiblePosition(PlayerMapSnapshot.From(floorState),observedFloor)==new MapPoint(.3,.4);
        var minimapState=toolState with{Telemetry=new("partial",1000,new(){["mapId"]=947,
            ["minimapMapId"]=observedFloor?.Instance?.UiMapId,["subzone"]="Smoke instance area",["x"]=.3,["y"]=.4})};
        var instanceMinimapFollowing=observedFloor is not null
            &&InstanceMapCatalog.PlayerMap(minimapState,null)?.Id==observedFloor.Id
            &&InstanceMapCatalog.VisiblePosition(PlayerMapSnapshot.From(minimapState),observedFloor) is null;
        var instanceAreaName=InstanceMapCatalog.PlayerArea(minimapState,observedFloor)?.Name=="Smoke instance area";
        var toolSnapshot=new GameDataSnapshot(GameDataReferences.Capture(toolState)
            .Concat(GameDataReferenceCatalog.Capture(toolState,temporary)),SqliteKnowledgeStore.ClientKey(toolState),DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var dataTools=new GameDataToolSession(toolSnapshot);
        var bossLookup=dataTools.Invoke("game_data_query",new(){["dataset"]="bosses",["instance"]=dungeon.Instance!.Slug,["limit"]=1});
        var mapLookup=dataTools.Invoke("game_data_query",new(){["dataset"]="maps",["id"]="1432"});
        var readOnlyDataTools=bossLookup["success"]?.GetValue<bool>()==true&&mapLookup["success"]?.GetValue<bool>()==true
            &&JsonNode.Parse(bossLookup["contentItems"]![0]!["text"]!.GetValue<string>())?["records"]?.AsArray().Count==1
            &&JsonNode.Parse(mapLookup["contentItems"]![0]!["text"]!.GetValue<string>())?["records"]?.AsArray().Count==1
            &&GameDataToolSession.Definitions().Count==2;
        if(Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
        {
            Directory.CreateDirectory(preview);
            about.Show();about.PerformLayout();
            using var bitmap=new Bitmap(about.Width,about.Height);
            about.DrawToBitmap(bitmap,new Rectangle(Point.Empty,about.Size));
            bitmap.Save(Path.Combine(preview,"about-credits.png"));
            about.Close();
            updates.Show();updates.PerformLayout();Application.DoEvents();
            using var updatesBitmap=new Bitmap(updates.Width,updates.Height);
            updates.DrawToBitmap(updatesBitmap,new Rectangle(Point.Empty,updates.Size));
            updatesBitmap.Save(Path.Combine(preview,"component-updates.png"));updates.Close();
        }
        WriteResult(report, new { success = bundledReferences && restored?.CharacterId == "smoke" && helper && toolRuntime && processDependency && mapsReady && instanceMapsReady && instanceFloorFollowing && instanceMinimapFollowing && instanceAreaName && visualCodec && contextCodec && deltaCodec && zlibCodec && changedCodec && priorityCodec && markdown && emoji && localRouting && onboarding && aboutCredits && componentUpdates&&localReview&&readOnlyDataTools&&persistentObjectives&&strategicIntelligence&&sequentialOnboarding,
            strategicIntelligence, sequentialOnboarding, nativeIntelligence = IntelligenceClient.Available,
            persistentObjectives,
            bundledReferences, bundledReferenceClient=BundledPublicReferences.Manifest.TargetClientKey,
            readOnlyDataTools, instanceFloorFollowing, instanceMinimapFollowing, instanceAreaName, gameDataCatalogue=toolSnapshot.Index,
            localMemoryReview=localReview,fishingCatalogueBrowser=true,
            aboutCredits,
            componentUpdates,
            localRouting, localTerrainClient=LocalTerrain.Client, navigationTabRemoved=true,
            sqlite = restored is not null, winForms = true, bundledHelper = helper,
            toolRuntime,
            characterOnboarding=onboarding,
            processDependency,
            visualFixtureCodec = visualCodec, visualCapturePerformed = false,
            visualContextFixtureCodec = contextCodec, unifiedMapAndChat = true,
            visualDeltaFixtureCodec=deltaCodec, zlibContextFixtureCodec=zlibCodec, independentChangesCodec=changedCodec, priorityEventCodec=priorityCodec, nativeMarkdown=markdown, bundledChatEmoji=emoji, characterPreferences=true,
            embeddedAddonFiles = BundledAssets.AddonFiles.Length,
            bundledMaps = MapCatalog.Maps.Count, referencePois = MapCatalog.Maps.Sum(m => m.Points.Count), mapRendering = mapsReady,
            instanceMapRendering = instanceMapsReady, instanceFloors = InstanceMapCatalog.Maps.Count,
            bossMarkers = InstanceMapCatalog.Maps.Sum(m => m.Points.Count),
            runtimeLocation = System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(), providerRequestSent = false });
        // Temporary smoke data is retained for diagnosis; it contains no user context or credentials.
    }
    private static async Task<bool> NavigationReferenceAsync(BridgeSettings settings, string? characterId, string? importPath, string? report)
    {
        foreach (var process in new[] { "AzerothAICompanion", "AIAssistant" }.SelectMany(System.Diagnostics.Process.GetProcessesByName))
            using (process) if (process.Id != Environment.ProcessId && !process.HasExited)
                throw new InvalidOperationException("Close the desktop before an explicit navigation import/report command.");
        if (string.IsNullOrWhiteSpace(characterId)) throw new InvalidOperationException("Specify the imported character for navigation.");
        var store = new SqliteCharacterStore(settings.StateDirectory, settings.AuthenticationDirectory);
        if (importPath is not null)
        {
            if (!Path.IsPathFullyQualified(importPath) || !File.Exists(importPath) || new FileInfo(importPath).Length > Protocol.MaximumExchangeBytes)
                throw new InvalidOperationException("Choose a bounded sourced navigation JSON file.");
            var network = JsonSerializer.Deserialize<NavigationNetwork>(await File.ReadAllTextAsync(importPath), Protocol.Json)
                ?? throw new InvalidOperationException("Navigation reference is empty.");
            var engine = new ObservationEngine(store, new ReferenceOnlyAdvisor(), TimeProvider.System);
            await engine.SaveNavigationNetworkAsync(characterId, network, CancellationToken.None);
        }
        var state = await store.LoadAsync(characterId, CancellationToken.None) ?? throw new InvalidOperationException("Character is unavailable.");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        NavigationPresentation navigation;
        TravelComparison? travelComparison = null;
        if (!RouteSources.Available(state)) navigation = NavigationPlanner.Build(state, null, null, now);
        else if (importPath is null)
            travelComparison = TravelComparison.Evaluate(state, PlayerMapSnapshot.From(state), now, CancellationToken.None, out navigation);
        else navigation = LocalNavigationPlanner.Build(state, PlayerMapSnapshot.From(state), now);
        if (report is not null)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(report))!;
            foreach (var mapId in navigation.Paths.Select(p => p.MapId).Concat(navigation.Hearthstone is { } ability ? [ability.MapId] : []).Distinct())
            {
                var definition = MapCatalog.For(state).FirstOrDefault(m => m.Id == mapId);
                var retail = GameProduct.Retail(state);
                using var canvas = new MapCanvas { Size = new(1002,668), Tag = mapId, RetailTargets = retail,
                    Points = navigation.Paths.Where(p => p.MapId == mapId).ToList() };
                canvas.SetArt(retail ? RetailMapImage.Create(definition, settings.StateDirectory) : MapCatalog.Image(definition));
                canvas.RouteJoin = navigation.Join is { } join && join.MapId == mapId ? join.Position : null;
                canvas.Hearthstone = navigation.Hearthstone is { } hearth && hearth.MapId == mapId ? hearth : null;
                var position = PlayerMapSnapshot.From(state);
                if (position.MapId == mapId) canvas.UpdatePlayer(position.Position, position.Facing, mapId, false);
                using var bitmap = new Bitmap(1002,668); canvas.DrawToBitmap(bitmap, new(Point.Empty, bitmap.Size));
                Directory.CreateDirectory(directory); bitmap.Save(Path.Combine(directory, "route-map-" + mapId + ".png"));
            }
        }
        var success = navigation.Complete && navigation.Route.Legs.Count > 0 && navigation.Paths.Count > 0;
        WriteResult(report, new { success, navigation.Route.CompletedStops, navigation.Route.RequestedStops, navigation.Route.Seconds, navigation.Route.CostCopper,
            estimatedFareCopper = navigation.Route.EstimatedFare,
            navigation.Complete, navigation.NeedsResearch, status = navigation.Route.Status,
            route = navigation.Text, pathMaps = navigation.Paths.Select(p => p.MapId).Distinct(),
            sources = navigation.Sources, travelComparison, providerRequestSent = false, importedReference = importPath is not null });
        return success;
    }
    private sealed class ReferenceOnlyAdvisor : IAdvisor
    {
        public Task<Recommendation> RecommendAsync(CharacterState context, ContextUpdate update, CancellationToken token)
            => throw new InvalidOperationException("Local navigation reference imports never request AI.");
    }

    private static async Task<bool> ResearchNavigationAsync(BridgeSettings settings, string? characterId, string? report, bool recover)
    {
        var store = new SqliteCharacterStore(settings.StateDirectory, settings.AuthenticationDirectory);
        var ids = await store.CharacterIdsAsync(CancellationToken.None);
        characterId ??= ids.FirstOrDefault(id => id != ObservationEngine.GeneralChat);
        if (characterId is null || !ids.Contains(characterId)) throw new InvalidOperationException("Select an imported character for navigation research.");
        using var rpc = new CodexRpcClient(settings.CodexExecutable, settings.CodexWorkspace);
        var advisor = new SubscriptionAdvisor(new RuntimeSettings(settings), rpc);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(12));
        var engine = new ObservationEngine(store, new ResearchCachingAdvisor(advisor, new SqliteKnowledgeStore(settings.StateDirectory), TimeProvider.System),
            TimeProvider.System, new SqliteKnowledgeStore(settings.StateDirectory));
        if (recover) await engine.RecoverAsync(characterId, timeout.Token); // Explicit flag follows per-request recovery review.
        var answer = await engine.AskAsync(characterId, NavigationRequests.Question, null, false, timeout.Token);
        var state = (await store.LoadAsync(characterId, timeout.Token))!;
        var navigation = RouteSources.Available(state) ? LocalNavigationPlanner.Build(state,PlayerMapSnapshot.From(state),DateTimeOffset.UtcNow.ToUnixTimeSeconds()) : NavigationPlanner.Build(state, null, null, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var success = answer.WebResearchPerformed && state.NavigationNetwork is not null && navigation.Complete
            && navigation.Route.Legs.Count > 0 && navigation.Paths.Count > 0;
        WriteResult(report, new { success, webSearchObserved = answer.WebResearchPerformed, sourceCount = answer.Sources.Count,
            navigation.Complete, navigation.NeedsResearch, status = navigation.Route.Status,
            nodes = state.NavigationNetwork?.Nodes.Count, edges = state.NavigationNetwork?.Edges.Count, adviceStops = state.NavigationNetwork?.Stops.Count,
            connectedStops = navigation.Route.CompletedStops, requestedStops = navigation.Route.RequestedStops,
            navigation.Route.CostCopper, estimatedFareCopper = navigation.Route.EstimatedFare,
            navigation.Route.Seconds, pathMaps = navigation.Paths.Select(p => p.MapId).Distinct(),
            route = navigation.Text, providerRequestSent = true, characterContextSent = true, playerCoordinatesSent = false });
        return success;
    }

    private static async Task<bool> VerifyChatAsync(BridgeSettings settings, string? report)
    {
        using var rpc = new CodexRpcClient(settings.CodexExecutable, settings.CodexWorkspace);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var models = await SubscriptionModels.ReadAsync(rpc, timeout.Token);
        var advisor = new ChatGptAdvisor(rpc, models.Resolve(settings.Model), settings.CodexWorkspace);
        var temporary = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-live-check-" + Guid.NewGuid().ToString("N"));
        var engine = new ObservationEngine(new JsonCharacterStore(temporary), advisor, TimeProvider.System);
        var reply = await CheckWebSearchAsync(engine, timeout.Token);
        var verified = reply.WebResearchPerformed && reply.Sources.Count > 0;
        WriteResult(report, new { success = verified, subscriptionConnection = true, withoutSnapshot = true,
            webSearchObserved = reply.WebResearchPerformed, answer = reply.Text, sources = reply.Sources,
            generatedAt = reply.GeneratedAt, characterContextSent = false });
        return verified;
    }

    internal static Task<Receipt> CheckWebSearchAsync(ObservationEngine engine, CancellationToken token) =>
        engine.AskAsync(ObservationEngine.GeneralChat,
            "Use live web search to locate the official Blizzard World of Warcraft website. Give one short sentence and citation metadata. Do not assume a character or version.",
            null, false, token, chat: true);
}
