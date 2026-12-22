using System.Drawing;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AIAssistant.Bridge;
using AIAssistant.Core;

namespace AIAssistant.Tests;

public sealed class UnifiedMapTests
{
    private static IEnumerable<Control> Descendants(Control parent) => parent.Controls.Cast<Control>()
        .SelectMany(child => new[] { child }.Concat(Descendants(child)));
    [Fact]
    public void FirstPlanIsExplicitAndFollowsTheSelectedCharacter()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var main = new CharacterState { CharacterId = "Player-main",
                    Sections = new() { ["character"] = new("available", 1000, new JsonObject { ["fullName"] = "Main" }) } };
                var alt = main with { CharacterId = "Player-alt" };
                var calls = new List<(string, string)>();
                using var host = new Form { Size = new(800, 640), Opacity = 0, ShowInTaskbar = false };
                using var view = new AdviceView(() => (null, ""), (id, text, _) =>
                {
                    calls.Add((id, text));
                    return Task.FromResult("manual");
                }, states: () => [main, alt], compact: true);
                host.Controls.Add(view);
                host.Show();
                view.SelectCharacter(main.CharacterId);
                view.SelectCharacter(alt.CharacterId);
                var start = Descendants(view).OfType<LinkLabel>().Single(item => item.Name == "PlanFirstSteps");
                Assert.True(start.Visible);
                Assert.Empty(calls);
                ((IButtonControl)start).PerformClick();
                Assert.Equal((alt.CharacterId, ConversationHistory.UpdateAdviceQuestion), Assert.Single(calls));
                Assert.False(start.Enabled);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void OneMapShellKeepsChatBelowTabsAndSendsSelectedCharacterGoal()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AIAssistant-shell-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = new CharacterState { CharacterId = "Player-test", Sections = new()
                    { ["character"] = new("available", 1000, new JsonObject { ["fullName"] = "Test Healer" }) },
                    Plan=new([new(1,"Nearby quest","Objective",1455,null,"Continue nearby quest","Fixture",[])],1000),
                    Advice=new("- **Visit the quest marker** on this route.","- **Train Blacksmithing** at the planned town stop.","- **Repair** before the dungeon."),
                    Conversation = [new("Can I ask a question without importing game context?",
                        "Yes. **Ask your question here**; character context is optional."),
                        new("Keep my advice concise, please.", "I will keep replies brief. Your coordinated gameplay plan stays in **Next steps**.")],
                    Telemetry = new("available", 1000, JsonNode.Parse("""{"mapId":1455,"x":0.2,"y":0.3}""")!.AsObject()) };
                state = state with { Receipts = new() { ["fixture"] = new("fixture", new(1, state.CharacterId, "session", "fixture",
                    1, 1000, "Fixture advice", [new("Fixture source", "https://example.com/fixture")], Advice: state.Advice)) } };
                LegacyMapPinFixture.Seed(directory);
                var savedCharacters = new SqliteCharacterStore(directory);
                savedCharacters.SaveAsync(state, CancellationToken.None).GetAwaiter().GetResult();
                (string Id, string Text, bool Keep)? sent = null;
                var settingsOpened = false;
                using var view = new AdviceView(() => (null, "Fixture status"),
                    (id, text, keep) => { sent = (id, text, keep); return Task.FromResult("test-reply"); },
                    states: () => [state], configure: () => settingsOpened = true,
                    compact: true);
                using var shell = new MapForm(() => [state], directory, state.CharacterId, companion: view)
                    { Opacity = 0, ShowInTaskbar = false };
                using var application = new ApplicationContext(shell);
                var exited = false; application.ThreadExit += (_, _) => exited = true;
                shell.Show(); shell.PerformLayout(); Application.DoEvents();
                Assert.DoesNotContain(Descendants(shell).OfType<TabPage>(), t => t.Text == "Scripts / Macros");
                Assert.True(view.Controls.OfType<AdvicePanels>().Single().Visible);
                Assert.False(LegacyMapPinFixture.TableExists(directory));
                Assert.Equal(state.Conversation, savedCharacters.LoadAsync(state.CharacterId, CancellationToken.None).GetAwaiter().GetResult()!.Conversation);
                Assert.DoesNotContain(Descendants(shell).OfType<Button>(), b => b.Text.Contains("personal pin", StringComparison.OrdinalIgnoreCase));
                var sourceFilters = shell.ViewItem("POI layers")
                    .DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Sources");
                Assert.DoesNotContain(sourceFilters.DropDownItems.OfType<ToolStripMenuItem>(), i => i.Text == "Personal pins");
                var close = Descendants(shell).OfType<Button>().Single(b => b.Name == "FullScreenClose");
                var reload = Descendants(shell).OfType<Button>().Single(b => b.Name == "ReloadAdvice");
                var refreshRoute = Descendants(shell).OfType<Button>().Single(b => b.Name == "RefreshRoute");
                var grip = Descendants(shell).Single(c => c.Name == "DockMap");
                var breadcrumb = Descendants(shell).OfType<MapBreadcrumb>().Single();
                Assert.Equal(grip.Parent!.ClientRectangle, grip.Bounds);
                Assert.True(grip.PointToScreen(new Point(grip.Width, 0)).X <= breadcrumb.PointToScreen(Point.Empty).X);
                Assert.True(breadcrumb.PointToScreen(new Point(breadcrumb.Width, 0)).X <= refreshRoute.PointToScreen(Point.Empty).X);
                var updateAge = Descendants(shell).OfType<Label>().Single(c => c.Name == "AdviceUpdateAge");
                Assert.True(reload.Visible); Assert.True(reload.Enabled);
                Assert.True(refreshRoute.Visible);
                Assert.Equal("Refresh route locally", refreshRoute.AccessibleName);
                Assert.Equal("Update advice", reload.AccessibleName);
                Assert.False(close.Visible);
                var windowBounds = shell.Bounds;
                var mapMenu = shell.ViewItem("Map");
                mapMenu.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Full screen (F11)").PerformClick();
                Assert.False(shell.MainMenuStrip!.Visible);
                Assert.Equal(FormBorderStyle.None,shell.FormBorderStyle);
                Assert.True(close.Visible);
                Assert.True(reload.Visible); Assert.True(reload.Enabled);
                var paper = Assert.IsType<QuestBriefingPage>(reload.Parent!.Parent);
                var reloadOnPaper = paper.PointToClient(reload.PointToScreen(Point.Empty));
                Assert.Equal(paper.ClientSize.Width - paper.Padding.Right - reload.Width, reloadOnPaper.X);
                Assert.Equal(paper.ClientSize.Height - paper.Padding.Bottom - reload.Height, reloadOnPaper.Y);
                Assert.True(updateAge.Right < reload.Left);
                Assert.Equal(reload.Bottom, updateAge.Bottom);
                var sources = Descendants(view).OfType<LinkLabel>().Single(link => link.Text == "Sources…");
                Assert.True(sources.Visible);
                Assert.Same(reload.Parent, sources.Parent!.Parent);
                Assert.Equal(sources.PointToScreen(new Point(0, sources.Height)).Y,
                    updateAge.PointToScreen(new Point(0, updateAge.Height)).Y);
                Assert.True(paper.PointToClient(sources.PointToScreen(Point.Empty)).Y < reloadOnPaper.Y + reload.Height);
                var savedReceipts = state.Receipts;
                state = state with { Receipts = [] };
                view.SelectCharacter(state.CharacterId);
                Assert.True(sources.Visible);
                Assert.Equal(paper.Padding.Left, paper.PointToClient(sources.PointToScreen(Point.Empty)).X);
                var panels = Descendants(view).OfType<AdvicePanels>().Single();
                using (var dialog = panels.CreateSourcesDialog())
                {
                    Assert.Contains(Descendants(dialog).OfType<Label>(), label => label.Text == "No public sources were attached to the displayed advice.");
                    Assert.Empty(Descendants(dialog).OfType<LinkLabel>());
                }
                state = state with { Receipts = savedReceipts };
                view.SelectCharacter(state.CharacterId);
                Assert.True(sources.Visible);
                using (var dialog = panels.CreateSourcesDialog())
                    Assert.Equal("Fixture source", Assert.Single(Descendants(dialog).OfType<LinkLabel>()).Text);
                state = state with { UncertainBatchId = "fixture-interruption" };
                view.SelectCharacter(state.CharacterId);
                var notice = Descendants(view).OfType<Label>().Single(label => label.Name == "AdviceStatus");
                Assert.False(notice.Visible);
                Assert.Equal(Color.Transparent, notice.BackColor);
                state = state with { UncertainBatchId = null, ChatUncertainBatchId = "fixture-chat" };
                view.SelectCharacter(state.CharacterId);
                Assert.False(notice.Visible);
                var chatNotice = Descendants(view).OfType<Label>().Single(label => label.Name == "ChatStatus");
                Assert.Contains("Chat paused", chatNotice.Text);
                state = state with { ChatUncertainBatchId = null };
                view.SelectCharacter(state.CharacterId);
                Assert.False(chatNotice.Visible);
                Assert.Equal("Close application", close.AccessibleName);
                var searchBar = Descendants(shell).Single(c => c.Name == "MapSearchBar");
                var buttonGap = close.PointToScreen(Point.Empty).X - refreshRoute.PointToScreen(new Point(refreshRoute.Width, 0)).X;
                Assert.True(buttonGap > 0);
                Assert.Equal(buttonGap, refreshRoute.Left - searchBar.Right);
                Assert.InRange(shell.ClientSize.Width - close.Right, 0, 12);
                Assert.InRange(close.Top, 0, 12);
                if (Environment.GetEnvironmentVariable("AIASSISTANT_UI_PREVIEW") is { } fullscreenPreview)
                {
                    Directory.CreateDirectory(fullscreenPreview);
                    using var frame = new Bitmap(shell.Width, shell.Height);
                    shell.DrawToBitmap(frame, new Rectangle(Point.Empty, shell.Size));
                    frame.Save(Path.Combine(fullscreenPreview, "fullscreen-close.png"));
                }
                var escape = new KeyEventArgs(Keys.Escape);
                typeof(Form).GetMethod("OnKeyDown",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(shell,[escape]);
                Assert.True(escape.SuppressKeyPress);
                Assert.True(shell.MainMenuStrip.Visible);
                Assert.Equal(FormBorderStyle.Sizable,shell.FormBorderStyle);
                Assert.Equal(windowBounds,shell.Bounds);
                Assert.False(close.Visible);
                Assert.Same(shell, view.FindForm()); Assert.Equal(state.CharacterId, view.SelectedCharacterId);
                var input = Descendants(view).OfType<ChatComposerTextBox>().Single();
                Assert.Empty(Descendants(view).OfType<TabControl>());
                Assert.DoesNotContain(Descendants(view), control => control.Name == "AdviceFooter");
                var chat = Descendants(view).Single(control => control.Name == "ChatPanel");
                var divider = view.Controls["ChatDivider"]!;
                Assert.Equal(panels.Bottom, divider.Top);
                Assert.Equal(divider.Bottom, chat.Top);
                Assert.Equal(view.ClientSize.Height, chat.Bottom);
                Assert.InRange((double)chat.Height / view.ClientSize.Height, .27, .29);
                input.Text = "I want to heal the Ironforge dungeon.";
                Assert.True(input.Visible);
                Assert.True(shell.Canvas.Visible);
                Assert.True(reload.Visible);
                Assert.True(updateAge.Visible);
                if (Environment.GetEnvironmentVariable("AIASSISTANT_UI_PREVIEW") is { } preview)
                {
                    Directory.CreateDirectory(preview);
                    using var frame = new Bitmap(shell.Width, shell.Height);
                    shell.DrawToBitmap(frame, new Rectangle(Point.Empty, shell.Size));
                    frame.Save(Path.Combine(preview, "shell-default.png"));
                }
                var settings = shell.MainMenuStrip!.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "ChatGPT").DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Settings / Sign in…");
                settings.PerformClick(); Assert.True(settingsOpened);
                var layers = shell.ViewItem("POI layers");
                var categories = layers.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Categories");
                categories.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Landmark").Checked = false;
                Assert.False(new SqliteMapPreferencesStore(directory).Read(state.CharacterId)!.Categories["Landmark"]);
                Assert.DoesNotContain(Descendants(shell).OfType<Label>(), l => l.Visible && l.Text.Contains("Experimental local"));
                input.Text = "/KEEP " + input.Text;
                Assert.Null(sent);
                input.PressEnter();
                Assert.Equal((state.CharacterId, "I want to heal the Ironforge dungeon.", true), sent);
                view.SelectCharacter(ObservationEngine.GeneralChat);
                Assert.Equal(1455, shell.Canvas.Tag); Assert.Equal(new MapPoint(.2, .3), shell.Canvas.Player);
                using var bitmap = new Bitmap(shell.Width, shell.Height); shell.DrawToBitmap(bitmap, new Rectangle(Point.Empty, shell.Size));
                if (Environment.GetEnvironmentVariable("AIASSISTANT_UI_PREVIEW") is { } output)
                { Directory.CreateDirectory(output); bitmap.Save(Path.Combine(output, "unified-map-preview.png")); }
                mapMenu.DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Full screen (F11)").PerformClick();
                close.PerformClick();
                Assert.True(exited);
                Assert.True(shell.IsDisposed); Assert.True(view.IsDisposed);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public void MarkerInterpolatesShortestTurnAndStopsWithoutPredictingOrCrossingMaps()
    {
        var animation = new MapMarkerAnimation();
        animation.SetTarget(new(.2, .3), Math.PI * 2 - .1, 1455, true, TimeSpan.Zero);
        Assert.False(animation.Active);
        animation.SetTarget(new(.3, .4), .1, 1455, true, TimeSpan.Zero);
        var halfway = animation.Read(TimeSpan.FromMilliseconds(150));
        Assert.Equal(.25, halfway.Position!.X, 6); Assert.Equal(.35, halfway.Position.Y, 6);
        Assert.True(halfway.Facing < .001 || halfway.Facing > Math.PI * 2 - .001);
        var end = animation.Read(TimeSpan.FromSeconds(1)); Assert.Equal(new MapPoint(.3, .4), end.Position);
        Assert.False(animation.Active); Assert.Equal(end, animation.Read(TimeSpan.FromSeconds(10)));
        animation.SetTarget(new(.31, .41), 2, 1453, true, TimeSpan.FromSeconds(11));
        Assert.False(animation.Active); // Different map: snap, even for nearby normalized coordinates.
        animation.SetTarget(new(.9, .9), 2, 1453, true, TimeSpan.FromSeconds(12));
        Assert.False(animation.Active); // Teleport: never draw an invented path.
        animation.SetTarget(null, null, 1453, false, TimeSpan.FromSeconds(13));
        Assert.Null(animation.Read(TimeSpan.FromSeconds(13)).Position);
    }

    [Fact]
    public void ObsoletePanelsCanBeClearedWithoutClearingUnchangedAdvice()
    {
        var previous = new AdviceSections("Quest plan", "Profession plan", "Obsolete gear warning");
        var next = previous.Merge(new("", "Train at the next town stop.", "[clear]"));
        Assert.Equal("Quest plan", next.Quests); Assert.Equal("Train at the next town stop.", next.Professions);
        Assert.Empty(next.Gear);
    }
    [Fact]
    public void CharacterMapFiltersSurviveStoreRestartAndRemainSeparate()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AIAssistant-map-prefs-" + Guid.NewGuid());
        try
        {
            var store = new SqliteMapPreferencesStore(directory);
            store.Save("Player-one", new(new() { ["Landmark"] = false }, new() { ["Research pins"] = false }, FollowPlayer: false, MapId: 1455));
            store.Save("Player-two", new(new() { ["Landmark"] = true }, new()));
            Assert.False(new SqliteMapPreferencesStore(directory).Read("Player-one")!.Categories["Landmark"]);
            Assert.True(new SqliteMapPreferencesStore(directory).Read("Player-two")!.Categories["Landmark"]);
            Assert.Null(store.Read("Player-other"));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
