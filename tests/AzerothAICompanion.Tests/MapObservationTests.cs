using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MapObservationTests
{
    [Fact]
    public void MapFooterOffersReviewOnlyAfterActiveCharacterWorkEnds()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-map-request-status-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = State() with { ExportedAt = 0, UncertainBatchId = "durable-intent" };
                var kind = AdviceWorkKind.Advice; var owner = state.CharacterId;
                using var form = new MapForm(() => [state], directory, state.CharacterId, useLocalRouting: false,
                    readActiveWork: id => id == owner ? kind : AdviceWorkKind.None, readAutomaticAdvice: () => true);
                var status = form.Controls.OfType<SplitContainer>().Single().Panel2.Controls
                    .OfType<Panel>().Single(panel => panel.Name == "MapStatus").Controls.OfType<Label>()
                    .Single(label => label.Dock == DockStyle.Fill);
                void Refresh() => form.SelectCharacter(state.CharacterId);
                Assert.Contains("Updating advice", status.Text); Assert.DoesNotContain("paused", status.Text);
                kind = AdviceWorkKind.Navigation; Refresh();
                Assert.Contains("Updating navigation", status.Text); Assert.DoesNotContain("Recovery", status.Text);
                owner = "another-character"; Refresh();
                Assert.Contains("Update advice", status.Text); Assert.DoesNotContain("Updating", status.Text);
                Assert.Equal("durable-intent", state.UncertainBatchId);
                state = state with { UncertainBatchId = null, FailedAdviceBatchFingerprint = PriorityScheduling.BatchFingerprint(state) };
                Refresh();
                Assert.StartsWith("Advice update failed.", status.Text);
                kind = AdviceWorkKind.Advice; owner = state.CharacterId; Refresh();
                Assert.Contains("Updating advice", status.Text);
                Assert.DoesNotContain("Advice update failed.", status.Text);
                state = state with { FailedAdviceBatchFingerprint = null };
                kind = AdviceWorkKind.None; Refresh();
                Assert.DoesNotContain("Advice update failed.", status.Text);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
        Assert.Null(failure);
    }

    [Fact]
    public void MinimapMetadataKeepsItsOwnIdentityAndTimeWithoutMovingOrRenewingCoordinates()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update()) with
        {Telemetry=new("partial",1000,new(){["mapId"]=947,["x"]=.3,["y"]=.4,["minimapMapId"]=310})};
        state.Sections["zone"]=new("partial",1001,new(){["mapId"]=947,["minimapMapId"]=311});
        var snapshot=PlayerMapSnapshot.From(state);
        Assert.Equal(947,snapshot.MapId);Assert.Equal(new MapPoint(.3,.4),snapshot.Position);Assert.Equal(1000,snapshot.ObservedAt);
        Assert.Equal(311,snapshot.MinimapMapId);Assert.Equal(1001,snapshot.MinimapObservedAt);
        state.Sections["zone"]=new("partial",1002,new(){["mapId"]=947});
        Assert.Null(PlayerMapSnapshot.From(state).MinimapMapId);
        state.Sections["zone"]=new("partial",1003,new(){["mapId"]=947,["minimapMapId"]=1_000_000_001});
        Assert.Null(PlayerMapSnapshot.From(state).MinimapMapId);
        state.Sections["zone"]=new("unavailable",1004,null);
        Assert.Equal(310,PlayerMapSnapshot.From(state).MinimapMapId);
    }

    [Fact]
    public void StatusRefreshKeepsUnchangedTextAndPublishesOnlyCompleteChanges()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-map-status-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = State() with { ExportedAt = 0 };
                using var form = new MapForm(() => [state], directory, state.CharacterId);
                var status = form.Controls.OfType<SplitContainer>().Single().Panel2.Controls
                    .OfType<Panel>().Single(p => p.Name == "MapStatus").Controls.OfType<Label>()
                    .Single(label => label.Dock == DockStyle.Fill);
                void Refresh() => typeof(MapForm).GetMethod("RefreshMap", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
                var changes = new List<string>();
                status.TextChanged += (_, _) => changes.Add(status.Text);
                var initial = status.Text;
                Refresh(); Refresh();
                Assert.Empty(changes);

                state = state with { PriorityNotice = new(4, "event", state.CharacterId, state.SessionId,
                    20, "quest_accepted", 1002, 1002, state.CollectorRevision + 1) };
                Refresh();
                var pending = initial + " · Waiting for complete context";
                Assert.Equal(new[] { pending }, changes);
                Assert.Contains("not a new game event", status.AccessibleDescription);
                changes.Clear();
                Refresh(); Refresh(); Refresh();
                Assert.Empty(changes);
                Assert.Equal(pending, status.Text);

                state = state with { PriorityNotice = null };
                Refresh();
                Assert.Equal(new[] { initial }, changes);
                Assert.Equal("", status.AccessibleDescription);
                changes.Clear();
                Refresh();
                Assert.Empty(changes);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private static CharacterState State() => ContextMerger.Apply(null, ContextTests.Update()) with
    {
        CharacterId = "Player-map-test",
        Telemetry = new("available", 1000, new() { ["mapId"] = 1453, ["zone"] = "Stormwind City", ["x"] = .71, ["y"] = .73, ["facing"] = 1.2 }),
        MapObservation = new("available", 1020, new() { ["mapId"] = 1436, ["points"] = new JsonArray(
            JsonNode.Parse("""{"id":"exported","mapId":1436,"name":"Observed marker","category":"Landmark","x":0.3,"y":0.4,"source":"API"}""")) })
    };

    [Fact]
    public void NewerZoneOrMapObservationSupersedesSavedCoordinatesWithoutMovingThemToAnotherMap()
    {
        var state = State();
        var map = PlayerMapSnapshot.From(state);
        Assert.Equal(1436, map.MapId); Assert.Null(map.Position); Assert.Null(map.Facing);
        Assert.Equal(1020, map.MapObservedAt); Assert.Single(map.Points);
        state = state with { MapObservation = null };
        state.Sections["zone"] = new("partial", 1020, new() { ["mapId"] = 1436, ["zone"] = "Westfall" });
        map = PlayerMapSnapshot.From(state);
        Assert.Equal(1436, map.MapId); Assert.Equal("Westfall", map.Zone); Assert.Null(map.Position);
        state.Sections["zone"] = state.Sections["zone"] with { ObservedAt = 999 };
        Assert.Equal(1453, PlayerMapSnapshot.From(state).MapId);
        state.Sections["zone"] = state.Sections["zone"] with { Status = "unavailable", ObservedAt = 1021 };
        Assert.Equal(1453, PlayerMapSnapshot.From(state).MapId);
        state.Sections["zone"] = new("available", 1022, new() { ["mapId"] = 1453, ["zone"] = "Stormwind City" });
        map = PlayerMapSnapshot.From(state);
        Assert.Equal(new MapPoint(.71, .73), map.Position);
        Assert.Equal(1000, map.ObservedAt); Assert.Equal(1022, map.MapObservedAt);
    }

    [Fact]
    public void ZoneWithoutMapSupersedesOlderCityAndRejectsLatePositions()
    {
        var state = State();
        state.Sections["zone"] = new("partial", 1021, new() { ["zone"] = "Deeprun Tram" });
        var snapshot = PlayerMapSnapshot.From(state);
        Assert.Equal("Deeprun Tram", snapshot.Zone);
        Assert.Null(snapshot.MapId);
        Assert.Null(snapshot.Position);
        Assert.Null(snapshot.Facing);
        Assert.Empty(snapshot.Points);
        Assert.Equal(1021, snapshot.MapObservedAt);
        Assert.False(snapshot.CanUseVisual(new(VisualLocationPacket.HashCharacter(state.CharacterId), 1453, .71, .73, 1, 1020, 1)));
    }

    [Fact]
    public void FollowOrderingRejectsOlderFallbackAndAllowsNewerEvidenceCharacterSwitchAndExplicitReset()
    {
        var follow = new MapFollowObservation();
        Assert.True(follow.Accept("one", 1000, false));
        Assert.True(follow.Accept("one", 1020, true));
        Assert.False(follow.Accept("one", 1000, false));
        Assert.False(follow.Accept("one", 1020, false));
        Assert.True(follow.Accept("one", 1021, false));
        Assert.True(follow.Accept("two", 900, false));
        follow.Reset(); Assert.True(follow.Accept("one", 800, false));
    }

    private sealed class Clock : TimeProvider
    {
        public long Seconds = 1030;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeSeconds(Seconds);
    }

    [Fact]
    public void VisualExpiryAndRecoveryKeepViewportStableAndNeverRestoreStormwindCoordinatesOnWestfall()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-map-fallback-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = State(); var clock = new Clock(); var cache = new VisualLocationCache(clock);
                VisualLocationPacket Packet(int map, ushort sequence) => new(VisualLocationPacket.HashCharacter(state.CharacterId), map, .49, .34, 1, clock.Seconds, sequence);
                var receiving = false;
                using var form = new MapForm(() => [state], directory, state.CharacterId, cache.Read, readGameDataReception: _ => receiving);
                void Refresh() => typeof(MapForm).GetMethod("RefreshMap", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
                Assert.Equal(1436, form.Canvas.Tag); Assert.Null(form.Canvas.Player);
                for (ushort sequence = 1; sequence <= 3; sequence++)
                {
                    Assert.True(cache.Accept(Packet(1436, sequence), [state.CharacterId])); Refresh();
                    Assert.Equal(1436, form.Canvas.Tag); Assert.Equal(new MapPoint(.49, .34), form.Canvas.Player);
                    form.Canvas.View.ZoomAt(2, 200, 200, 1002, 668);
                    var viewport = form.Canvas.View.Rectangle(1002, 668);
                    clock.Seconds += 4; Assert.Null(cache.Read(state.CharacterId)); Refresh();
                    Assert.Equal(1436, form.Canvas.Tag); Assert.Null(form.Canvas.Player);
                    Assert.Equal(viewport, form.Canvas.View.Rectangle(1002, 668));
                }
                // Before a new context transfer completes, an old map cannot undo a new visual map.
                Assert.True(cache.Accept(Packet(1429, 4), [state.CharacterId])); Refresh();
                Assert.Equal(1429, form.Canvas.Tag);
                clock.Seconds += 4; Refresh(); Assert.Equal(1429, form.Canvas.Tag); Assert.Null(form.Canvas.Player);
                // A genuinely newer saved observation can report returning to an earlier city.
                state = state with { Telemetry = state.Telemetry! with { ObservedAt = clock.Seconds + 1 } };
                Refresh(); Assert.Equal(1453, form.Canvas.Tag); Assert.Equal(new MapPoint(.71, .73), form.Canvas.Player);
                receiving = true;
                Refresh(); Assert.Null(form.Canvas.Player);
                clock.Seconds += 2;
                state.Sections["zone"] = new("partial", clock.Seconds, new() { ["zone"] = "Deeprun Tram" });
                Refresh(); Assert.Null(form.Canvas.Player);
                Assert.Equal(1453, form.Canvas.Tag);
                var footer = form.Controls.OfType<SplitContainer>().Single().Panel2.Controls
                    .OfType<Panel>().Single(panel => panel.Name == "MapStatus").Controls.OfType<Label>()
                    .Single(label => label.Dock == DockStyle.Fill);
                Assert.Contains("Deeprun Tram · Viewing Stormwind", footer.Text);
                Assert.DoesNotContain("Saved position", footer.Text);
                clock.Seconds++;
                state.Sections["zone"] = new("partial", clock.Seconds, new() { ["zone"] = "Ironforge", ["mapId"] = 1455 });
                Refresh(); Assert.Equal(1455, form.Canvas.Tag); Assert.Null(form.Canvas.Player);
                clock.Seconds++;
                Assert.True(cache.Accept(Packet(1455, 5), [state.CharacterId])); Refresh();
                Assert.Equal(1455, form.Canvas.Tag); Assert.Equal(new MapPoint(.49, .34), form.Canvas.Player);
                Assert.Equal(1453, state.Telemetry.Data!["mapId"]!.GetValue<int>());
                Assert.Empty(state.Conversation); Assert.Empty(state.AutomaticAttempts);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
