using System.Drawing;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Tests;

public sealed class MapViewSettingsTests
{
    [Fact]
    public void RestartAndCharacterSwitchRestoreDockingDividersAndFullscreen()
    {
        RunSta(directory =>
        {
            var states = new List<CharacterState> { new() { CharacterId = "Player-one" }, new() { CharacterId = "Player-two" } };
            AdviceView View() => new(() => (null, "Fixture"), states: () => states, compact: true);
            void Fullscreen(MapForm form) => form.ViewItem("Map")
                .DropDownItems.OfType<ToolStripMenuItem>().Single(i => i.Text == "Full screen (F11)").PerformClick();
            var screen = Screen.PrimaryScreen!;
            Rectangle firstBounds;
            double firstFraction;
            double firstChat;
            static double DragChat(AdviceView view, int upward)
            {
                var divider = view.Controls["ChatDivider"]!;
                var chat = view.Controls["ChatPanel"]!;
                var before = chat.Height;
                void Mouse(string method, int y) => typeof(ChatDivider).GetMethod(method,
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(divider, [new MouseEventArgs(MouseButtons.Left, 1, 10, y, 0)]);
                Mouse("OnMouseDown", 4);
                Mouse("OnMouseMove", 4 - upward);
                divider.Capture = false;
                Assert.Equal(before + upward, chat.Height);
                return (double)chat.Height / view.ClientSize.Height;
            }
            using (var view = View())
            using (var form = new MapForm(() => states, directory, "Player-one", companion: view) { Opacity = 0, ShowInTaskbar = false })
            {
                form.Show(); Application.DoEvents();
                // WinForms can enlarge the requested size to the minimum on small desktops.
                var area = screen.WorkingArea;
                form.Size = new(Math.Min(1320, area.Width - 20), Math.Min(820, area.Height - 30));
                form.Location = new(area.Left + Math.Min(10, area.Width - form.Width),
                    area.Top + Math.Min(15, area.Height - form.Height));
                firstBounds = form.Bounds;
                Assert.True(area.Contains(firstBounds));
                var map = form.Canvas.Parent!;
                var advice = view.Controls.OfType<AdvicePanels>().Single();
                Assert.True(advice.Right < map.Left);
                Assert.True(advice.Bottom < view.Controls["ChatPanel"]!.Top);
                Assert.True(map.Width > advice.Width);
                form.ViewItem("Dock panel", "Map", "Left").PerformClick();
                Assert.True(map.Right < advice.Left);
                var divider = view.Controls["WorkspaceDivider"]!;
                typeof(ChatDivider).GetMethod("OnKeyDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(divider, [new KeyEventArgs(Keys.Left)]);
                firstFraction = view.Workspace!.Current.OuterFraction;
                Assert.True(firstFraction < .64);
                firstChat = DragChat(view, 100);
                Fullscreen(form);
                Assert.Equal(firstChat, view.ChatFraction);
                // Each character has an independent view, including the state to return to after Escape.
                form.SelectCharacter("Player-two");
                Assert.Equal("Player-two", view.SelectedCharacterId);
                Assert.InRange(Math.Abs(new SqliteMapPreferencesStore(directory).Read("Player-one")!.View!.MapFraction - firstFraction), 0, .003);
                Assert.Equal(firstChat, new SqliteMapPreferencesStore(directory).Read("Player-one")!.View!.ChatFraction);
                Assert.Equal(.28, view.ChatFraction);
                DragChat(view, 40);
                Assert.Equal(FormBorderStyle.Sizable, form.FormBorderStyle);
                form.ViewItem("Dock panel", "Chat", "Bottom").PerformClick();
                Assert.Equal(WorkspacePane.Chat, view.Workspace.Current.Outer);
                form.WindowState = FormWindowState.Maximized;
                form.SelectCharacter("Player-one");
                Assert.Equal(firstChat, view.ChatFraction);
                Assert.Equal(FormBorderStyle.None, form.FormBorderStyle);
                Assert.Equal(WorkspaceEdge.Left, view.Workspace!.Current.Edge);
                form.Close();
            }
            using (var view = View())
            using (var form = new MapForm(() => states, directory, "Player-one", companion: view) { Opacity = 0, ShowInTaskbar = false })
            {
                form.Show(); Application.DoEvents();
                Assert.Equal(FormBorderStyle.None, form.FormBorderStyle);
                Assert.Equal(screen.Bounds, form.Bounds);
                Assert.Equal(firstChat, view.ChatFraction);
                Assert.Equal((int)Math.Round(firstChat * view.ClientSize.Height), view.Controls["ChatPanel"]!.Height);
                Assert.False(form.MainMenuStrip!.Visible);
                Assert.Equal(WorkspaceEdge.Left, view.Workspace!.Current.Edge);
                Fullscreen(form);
                Assert.Equal(FormWindowState.Normal, form.WindowState);
                Assert.Equal(firstBounds, form.Bounds);
                Assert.InRange(Math.Abs((double)form.Canvas.Parent!.Width / view.Width - firstFraction), 0, .003);
                form.Close();
            }
            using (var view = View())
            using (var form = new MapForm(() => states, directory, "Player-two", companion: view) { Opacity = 0, ShowInTaskbar = false })
            {
                form.Show(); Application.DoEvents();
                Assert.Equal(FormWindowState.Maximized, form.WindowState);
                Assert.Equal(.5, view.Workspace!.Current.SecondFraction);
                Assert.Equal(WorkspacePane.Chat, view.Workspace!.Current.Outer);
                var before = new SqliteMapPreferencesStore(directory).Read("Player-two")!.View!;
                form.WindowState = FormWindowState.Minimized;
                form.Close();
                Assert.True(new SqliteMapPreferencesStore(directory).Read("Player-two")!.View!.Maximized);
                Assert.Equal(before.Monitor, new SqliteMapPreferencesStore(directory).Read("Player-two")!.View!.Monitor);
            }
        });
    }

    [Fact]
    public void DraggingDockHandlesPreviewsSwapsAndResetsWithoutLosingDraftOrFilters()
    {
        RunSta(directory =>
        {
            var state = new CharacterState { CharacterId = "Player-layout" };
            using var view = new AdviceView(() => (null, "Fixture"), states: () => [state], compact: true);
            using var form = new MapForm(() => [state], directory, state.CharacterId, companion: view)
                { Opacity = 0, ShowInTaskbar = false };
            form.Show();
            Application.DoEvents();
            var workspace = view.Workspace!;
            var input = Assert.Single(view.Controls.Find("ChatInput", true));
            input.Text = "Keep this draft";
            var filter = form.ViewItem("POI layers", "Categories", "Landmark");
            filter.Checked = false;
            var map = form.Canvas.Parent!;
            var chat = view.Controls["ChatPanel"]!;
            var advice = view.Controls.OfType<AdvicePanels>().Single();
            void Drag(string name, Point drop)
            {
                var grip = Assert.Single(view.Controls.Find(name, true));
                Assert.True(grip.Visible);
                void Mouse(string method, Point point) =>
                    typeof(Control).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                        .Invoke(grip, [new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
                var destination = grip.PointToClient(view.PointToScreen(drop));
                var before = workspace.Current;
                Mouse("OnMouseDown", new Point(5, 5));
                Mouse("OnMouseMove", destination);
                Assert.Equal(before, workspace.Current);
                Mouse("OnMouseUp", destination);
            }
            Drag("DockChat", new Point(view.Width / 2, view.Height - 2));
            Assert.Equal(WorkspacePane.Chat, workspace.Current.Outer);
            Assert.Equal(view.Width, chat.Width);
            Assert.True(map.Bottom < chat.Top);
            Drag("DockMap", new Point(advice.Left + advice.Width / 2, advice.Top + advice.Height / 2));
            Assert.True(map.Left < advice.Left);
            Assert.Equal(WorkspacePane.Map, workspace.Current.First);
            form.ViewItem("Dock panel", "Align all panels in one row or column").PerformClick();
            Assert.Equal(view.Width, map.Width);
            Assert.True(map.Bottom < advice.Top && advice.Bottom < chat.Top);
            form.ViewItem("Reset layout").PerformClick();
            Assert.Equal(new PanelLayout(), workspace.Current);
            Assert.True(advice.Bottom < chat.Top && chat.Right < map.Left);
            Assert.Equal("Keep this draft", input.Text);
            Assert.False(filter.Checked);
            form.Close();
            var saved = new SqliteMapPreferencesStore(directory).Read(state.CharacterId)!;
            Assert.Equal(new PanelLayout(), saved.View!.Layout);
            Assert.False(saved.Categories["Landmark"]);
        });
    }

    [Fact]
    public void SavedMonitorIsUsedAndDisconnectedMonitorFallsBackToPrimary()
    {
        RunSta(directory =>
        {
            var state = new CharacterState { CharacterId = "Player-one" };
            var store = new SqliteMapPreferencesStore(directory);
            foreach (var screen in Screen.AllScreens)
            {
                var saved = new MapViewSettings(screen.WorkingArea.Left + 10, screen.WorkingArea.Top + 10,
                    1200, 800, screen.DeviceName, screen.WorkingArea.Left, screen.WorkingArea.Top, true, true);
                store.Save(state.CharacterId, new(new(), new(), View: saved));
                using var form = new MapForm(() => [state], directory, state.CharacterId) { Opacity = 0, ShowInTaskbar = false };
                form.Show(); Application.DoEvents();
                Assert.Equal(screen.Bounds, form.Bounds);
                Assert.Equal(FormBorderStyle.None, form.FormBorderStyle);
                form.Close();
            }
            store.Save(state.CharacterId, new(new(), new(), View: new(int.MaxValue, int.MinValue,
                int.MaxValue, int.MaxValue, "Disconnected monitor", 0, 0)));
            using var fallback = new MapForm(() => [state], directory, state.CharacterId) { Opacity = 0, ShowInTaskbar = false };
            fallback.Show(); Application.DoEvents();
            Assert.Equal(Screen.PrimaryScreen!.WorkingArea, fallback.Bounds);
            fallback.Close();
        });
    }

    [Fact]
    public void MonitorRearrangementMissingMonitorAndSmallerScreensKeepWindowReachable()
    {
        var saved = new MapViewSettings(-1800, 100, 1400, 900, "Disconnected", -1920, 0);
        Assert.Equal(new Rectangle(120, 100, 1400, 900), MapWindowPlacement.RestoreBounds(saved,
            new(0, 0, 1920, 1080), new(1150, 760)));
        Assert.Equal(new Rectangle(-2440, -200, 1400, 900), MapWindowPlacement.RestoreBounds(saved,
            new(-2560, -300, 2560, 1440), new(1150, 760)));
        Assert.Equal(new Rectangle(0, 0, 1024, 720), MapWindowPlacement.RestoreBounds(saved,
            new(0, 0, 1024, 720), new(1150, 760)));
        Assert.Equal(new Rectangle(770, 320, 1150, 760), MapWindowPlacement.RestoreBounds(
            saved with { Left = int.MaxValue, Top = int.MaxValue, Width = -1, Height = -1 },
            new(0, 0, 1920, 1080), new(1150, 760)));
    }

    [Fact]
    public void ExistingMapViewsDefaultToTwentyEightPercentChat()
    {
        var saved = System.Text.Json.JsonSerializer.Deserialize<MapViewSettings>(
            """{"left":0,"top":0,"width":1200,"height":800,"monitor":"test","monitorLeft":0,"monitorTop":0,"mapFraction":0.65}""",
            Protocol.Json)!;
        Assert.Equal(.28, saved.ChatFraction);
    }

    [Fact]
    public void LegacyFiltersLoadWithoutViewSettings()
    {
        var saved = System.Text.Json.JsonSerializer.Deserialize<MapPreferences>(
            """{"categories":{"Landmark":false},"sources":{},"grid":true,"followPlayer":false,"mapId":1455,"search":"forge"}""", Protocol.Json)!;
        Assert.Null(saved.View);
        Assert.False(saved.Categories["Landmark"]);
        Assert.False(saved.FollowPlayer);
        Assert.Equal(1455, saved.MapId);
        var persisted = System.Text.Json.JsonSerializer.SerializeToElement(saved, Protocol.Json);
        Assert.False(persisted.TryGetProperty("grid", out _));
        Assert.False(persisted.TryGetProperty("search", out _));
    }

    [Fact]
    public void ParchmentCanRenderConcurrentlyOnIndependentUiThreads()
    {
        using var barrier = new Barrier(2);
        var failures = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        var threads = Enumerable.Range(0, 2).Select(_ => new Thread(() =>
        {
            try
            {
                using var page = new QuestBriefingPage { Size = new(1000, 900) };
                using var bitmap = new Bitmap(page.Width, page.Height);
                page.CreateControl();
                Assert.True(barrier.SignalAndWait(TimeSpan.FromSeconds(15)));
                for (var frame = 0; frame < 60; frame++) page.DrawToBitmap(bitmap, page.ClientRectangle);
            }
            catch (Exception error) { failures.Enqueue(error); }
        })).ToArray();
        foreach (var thread in threads) { thread.SetApartmentState(ApartmentState.STA); thread.Start(); }
        foreach (var thread in threads) thread.Join();
        Assert.Empty(failures);
    }

    private static void RunSta(Action<string> action)
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-view-" + Guid.NewGuid());
        Exception? failure = null;
        var thread = new Thread(() => { try { action(directory); } catch (Exception error) { failure = error; } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
