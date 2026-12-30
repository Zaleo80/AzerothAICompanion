using System.Drawing;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class InstanceMapTests
{
    [Fact]
    public void GoldRimExpandsAndReturnsWithoutMovingTheRoom()
    {
        using var bitmap = new Bitmap(420, 280);
        using var graphics = Graphics.FromImage(bitmap);
        Color[] Frame(double seconds)
        {
            graphics.Clear(Color.Black);
            var dirty = MapCanvas.DrawRoom(graphics, new(0, 0, 420, 280),
                [100, 100, 200, 100, 200, 180, 100, 180], 1, TimeSpan.FromSeconds(seconds));
            Assert.True(dirty.Contains(90, 140));
            return [bitmap.GetPixel(90, 140), bitmap.GetPixel(100, 140), bitmap.GetPixel(150, 140)];
        }
        var start = Frame(0);
        var expanded = Frame(1.2);
        Assert.Equal(0, start[0].R);
        Assert.True(expanded[0].R > 180 && expanded[0].G > 160 && expanded[0].B < 110);
        Assert.Equal(start[1], expanded[1]);
        Assert.True(expanded[2].R > start[2].R);
        Assert.Equal(start, Frame(2.4));
    }

    [Theory]
    [InlineData(70, "party", "The Temple Hall")]
    [InlineData(533, "raid", "Sapphiron’s Lair")]
    public void ReviewedRoomsRequireFreshAssociatedNamesAndMatchingArt(int id, string kind, string room)
    {
        using var scope = PublicReferenceAssets.Isolate();
        var state = Inside(id, kind);
        state.Sections["zone"] = new("partial", 1001, new() { ["zone"] = "Observed instance", ["subzone"] = room });
        var map = InstanceMapCatalog.PlayerMap(state, null)!;
        var area = InstanceMapCatalog.PlayerArea(state, map);
        var snapshot = PlayerMapSnapshot.From(state);
        Assert.NotNull(InstanceMapCatalog.RoomOutline(map, area, snapshot, 1181));
        Assert.Null(InstanceMapCatalog.RoomOutline(map, area, snapshot, 1182));
        Assert.Null(InstanceMapCatalog.RoomOutline(map, area, snapshot, 999));
        Assert.Null(InstanceMapCatalog.RoomOutline(map with { ArtSha256 = "changed" }, area, snapshot, 1002));
        Assert.Null(InstanceMapCatalog.RoomOutline(map, new("Unknown room", 1002), snapshot, 1002));
        Assert.Null(InstanceMapCatalog.VisiblePosition(snapshot, map));
        var blocked = state with { Telemetry = new("unavailable", 1002, null) };
        Assert.Null(InstanceMapCatalog.PlayerArea(blocked, map));
        state.Sections["zone"] = new("partial", 1002, new() { ["subzone"] = "" });
        Assert.Null(InstanceMapCatalog.PlayerArea(state, map));
    }

    private static void SelectFloor(MapForm form, MapDefinition floor)
    {
        var bar = Descendants(form).OfType<MapBreadcrumb>().Single();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(MapBreadcrumb).GetMethod("OnKeyDown", flags)!.Invoke(bar, [new KeyEventArgs(Keys.Down)]);
        var menu = (ContextMenuStrip)typeof(MapBreadcrumb).GetField("menu", flags)!.GetValue(bar)!;
        var items = menu.Items.OfType<ToolStripMenuItem>().ToArray();
        foreach (var choice in InstanceMapCatalog.Floors(floor))
            Assert.Contains(items, item => item.Text == choice.Name.Replace("&", "&&"));
        items.Single(item => item.Text == floor.Name.Replace("&", "&&")).PerformClick();
        Assert.Equal(floor.Id, form.Canvas.Tag);
    }

    [Fact]
    public async Task ObservedFloorFollowsPlayerAndDrawsOnlyMatchingCoordinatesWhileManualBrowsingStaysPut()
    {
        using var scope = PublicReferenceAssets.Isolate();
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-instance-follow-" + Guid.NewGuid());
        Exception? failure = null;
        try
        {
            using var client = new HttpClient(new ReferenceAssetUpdateTests.Source());
            await new ReferenceAssetUpdater(client).Fetch(root, Inside(33), PublicResourceComponent.InstanceAtlas, null, default);
            var thread = new Thread(() =>
            {
                try
                {
                    var state = Inside(33) with { Telemetry = new("available", 1000, new() { ["mapId"] = 1, ["x"] = .3, ["y"] = .4 }) };
                    VisualLocationPacket? visual = null;
                    var first = InstanceMapCatalog.Maps.Single(map => map.Instance is { GameMapId: 33, Floor: 1 });
                    var upper = InstanceMapCatalog.Maps.Single(map => map.Instance is { GameMapId: 33, Floor: 2 });
                    using var form = new MapForm(() => [state], root, state.CharacterId, _ => visual, useLocalRouting: false)
                        { Opacity = 0, ShowInTaskbar = false };
                    void Refresh() => typeof(MapForm).GetMethod("RefreshMap", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null);
                    form.Show(); form.PerformLayout();
                    Assert.Equal(first.Id, form.Canvas.Tag); Assert.Equal(new MapPoint(.3, .4), form.Canvas.Player);
                    state = state with { Telemetry = new("partial", 1001, new() { ["mapId"] = 947, ["minimapMapId"] = 2,
                        ["subzone"] = "Observed room", ["x"] = .3, ["y"] = .4 }) };
                    Refresh(); Assert.Equal(upper.Id, form.Canvas.Tag); Assert.Null(form.Canvas.Player);
                    Assert.Contains(Descendants(form).OfType<Label>(), label => label.Text.Contains("Player area: Observed room"));
                    Assert.Equal(new InstanceMapCatalog.AreaObservation("Observed room",1001),InstanceMapCatalog.PlayerArea(state,upper));
                    var outside=state with{Sections=new(state.Sections){["progression"]=new("partial",1001,
                        new(){["currentInstance"]=new JsonObject{["kind"]="none"}})}};
                    Assert.Null(InstanceMapCatalog.PlayerMap(outside,null));
                    Assert.Null(InstanceMapCatalog.PlayerArea(outside,upper));
                    Preview(form,"instance-minimap-area.png");
                    Assert.Equal(947,PlayerMapSnapshot.From(state).MapId);
                    var olderMinimap=PlayerMapSnapshot.From(state) with{MapId=1,MapObservedAt=1002};
                    Assert.Equal(first.Id,InstanceMapCatalog.PlayerMap(state,null,olderMinimap)!.Id);
                    Assert.Contains(Descendants(form).OfType<Label>(), label => label.Text.Contains("Player position unavailable on this instance floor"));
                    // A private display ID is never accepted as an observed game map.
                    Assert.Null(InstanceMapCatalog.VisiblePosition(PlayerMapSnapshot.From(state) with
                        { MapId = upper.Id, Position = new(.3, .4) }, upper));
                    state = state with { Telemetry = new("partial", 1002, new() { ["mapId"] = 947,
                        ["zone"] = "Observed instance", ["subzone"] = "Lower" }) };
                    Refresh(); Assert.Equal(first.Id, form.Canvas.Tag); Assert.Null(form.Canvas.Player);
                    Assert.Contains(Descendants(form).OfType<Label>(), label => label.Text.Contains("Likely floor"));
                    state = state with { Telemetry = new("partial", 1003, new() { ["mapId"] = 947,
                        ["zone"] = "Observed instance", ["subzone"] = "Upper" }) };
                    Refresh(); Assert.Equal(upper.Id, form.Canvas.Tag);
                    SelectFloor(form, first);
                    Refresh(); Assert.Equal(first.Id, form.Canvas.Tag);
                    visual = new(VisualLocationPacket.HashCharacter(state.CharacterId), 2, .4, .5, null, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), 1);
                    Refresh(); Assert.Equal(first.Id, form.Canvas.Tag); Assert.Null(form.Canvas.Player);
                    Descendants(form).OfType<Button>().Single(c => c.Name == "PlayerLocation").PerformClick();
                    Assert.Equal(upper.Id, form.Canvas.Tag); Assert.Equal(new MapPoint(.4, .5), form.Canvas.Player);
                    visual = visual with { X = .42, Sequence = 2 };
                    typeof(MapForm).GetMethod("RefreshVisualPosition", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null);
                    Assert.Equal(new MapPoint(.42, .5), form.Canvas.Player);
                    // Fresh outdoor identity must override retained instance progression metadata.
                    visual = visual with { MapId = 1436, Sequence = 3 };
                    Refresh(); Assert.Equal(1436, form.Canvas.Tag);
                    Assert.Empty(state.Conversation); Assert.Empty(state.BackgroundConversation); Assert.Empty(state.History);
                }
                catch (Exception error) { failure = error; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
            Assert.Null(failure);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void RoomMatchRequiresCurrentRelatedAreaAndNeverCreatesPosition()
    {
        var state=Inside(mapId:null);
        var first=InstanceMapCatalog.PlayerMap(state,null)!;
        state.Sections["zone"]=new("partial",1000,new(){["zone"]="Observed instance",["subzone"]="Observed room"});
        Assert.Equal(new InstanceMapCatalog.AreaObservation("Observed room",1000),InstanceMapCatalog.PlayerArea(state,first));
        Assert.Equal(first.Id,InstanceMapCatalog.PlayerMap(state,null)!.Id);
        Assert.Null(PlayerMapSnapshot.From(state).Position);
        state.Sections["zone"]=new("partial",1001,new(){["zone"]="Another place",["subzone"]="Other room"});
        Assert.Null(InstanceMapCatalog.PlayerArea(state,first));
        state.Sections["zone"]=new("partial",1002,new(){["zone"]="Observed instance",["subzone"]=""});
        Assert.Null(InstanceMapCatalog.PlayerArea(state,first));
        state.Sections["zone"]=new("partial",1003,new(){["zone"]="Observed instance",["subzone"]=first.Instance!.FloorName});
        var otherFloor=InstanceMapCatalog.Floors(first).Last();
        Assert.Equal(first.Id,InstanceMapCatalog.PlayerMap(state,otherFloor)!.Id);
        state.Sections["zone"]=new("partial",1004,new(){["zone"]="Another place",["subzone"]=first.Instance.FloorName});
        Assert.Equal(otherFloor.Id,InstanceMapCatalog.PlayerMap(state,otherFloor)!.Id);
    }

    [Theory]
    [InlineData(90, "party", "The Engineering   Labs", 3)]
    [InlineData(90, "party", "the dormitory", 2)]
    [InlineData(90, "party", "Tinkers’ Court", 4)]
    [InlineData(533, "raid", "Sapphiron's Lair", 6)]
    [InlineData(3052, "raid", "Prison of Desire", 2)]
    [InlineData(3052, "raid", "Vault of Chains", 3)]
    public void RoomUsesReviewedDiagramWithStableTies(int id, string kind, string room, int expected)
    {
        using var scope = PublicReferenceAssets.Isolate();
        var state = Inside(id, kind);
        state.Sections["zone"] = new("partial", 1001, new() { ["zone"] = "Observed instance", ["subzone"] = room });
        var match = InstanceMapCatalog.PlayerMap(state, null, null, out var area)!;
        Assert.NotNull(area);
        Assert.Equal(expected, match.Instance!.Floor);
        Assert.Null(InstanceMapCatalog.VisiblePosition(PlayerMapSnapshot.From(state), match));
        var refresh = PlayerMapSnapshot.From(state) with { MapId = 947, MapObservedAt = 1002 };
        Assert.Equal(match.Id, InstanceMapCatalog.PlayerMap(state, null, refresh)?.Id);
        Assert.Null(InstanceMapCatalog.PlayerMap(state, match, refresh with { MapId = 1436 }));
        if (room.Contains("Engineering"))
        {
            var other = InstanceMapCatalog.Floors(match).Last();
            Assert.Equal(other.Id, InstanceMapCatalog.PlayerMap(state, other)!.Id);
        }
        state = state with { Telemetry = new("partial", 1002, new() { ["mapId"] = 947 }) };
        InstanceMapCatalog.PlayerMap(state, null, null, out var stale);
        Assert.Null(stale);
    }

    [Fact]
    public void ActiveFloorObjectivesUseCitedBossRoomAndObjectEvidenceWithoutOutdoorRouting()
    {
        using var scope = PublicReferenceAssets.Isolate();
        var state = Inside(70, mapId: null);
        var map = InstanceMapCatalog.PlayerMap(state, null)!;
        var boss = map.Points.First();
        var room = InstanceMapCatalog.QuestRooms(map).First();
        var quest = new JsonObject { ["id"] = 123, ["title"] = "Fixture", ["complete"] = false };
        state.Sections["quests"] = new("available", 1000, new() { ["active"] = new JsonArray(quest) });
        const string url = "https://example.com/fixture";
        var obj = new MapPoi("object", map.Id, "Use object", "Quest", .4, .5, "AI research", url, QuestId: 123)
            { ItineraryKey = InstanceMapCatalog.FloorKey(map) };
        var answer = new Recommendation("Assessment", [new("Quest", url)], "work", WebResearchPerformed: true,
            MapPins: [obj, obj with { Id = "boss", ObjectiveKind = "Combat", ItineraryKey = InstanceMapCatalog.BossKey(map, boss) },
                obj with { Id = "mobs", Geometry = "Area", ObjectiveKind = "Combat", ItineraryKey = room.RoomKey },
                obj with { Id = "return", QuestPhase = "TurnIn" }, obj with { Id = "wrong", ItineraryKey = "other" },
                obj with { Id = "uncited", SourceUrl = "https://example.com/uncited" }]);
        Assert.Empty(ResearchMapPins.FromAnswer(state, answer with { WebResearchPerformed = false }, 1000));
        state = state with { Research = ResearchMapPins.FromAnswer(state, answer, 1000), AdviceMapPins = answer.MapPins! };
        var pins = InstanceMapCatalog.QuestPoints(state, map, 1001).ToList();
        Assert.Equal(3, pins.Count);
        Assert.Contains(obj, pins);
        Assert.Contains(pins, p => p.Id == "boss" && p.X == boss.X && p.Y == boss.Y);
        Assert.Contains(pins, p => p.Id == "mobs" && p.ShapePoints?.Count >= 3 && p.X == room.X && p.Y == room.Y);
        Assert.Empty(ResearchMapPins.ForPlan(state, 1001));
        Assert.Empty(ResearchMapPins.Candidates(state, answer, 1001));
        Assert.Empty(InstanceMapCatalog.QuestPoints(state, map with { ArtSha256 = "new" }, 1001));
        Assert.Empty(InstanceMapCatalog.QuestPoints(state, InstanceMapCatalog.Floors(map).Last(), 1001));
        Assert.Empty(InstanceMapCatalog.QuestPoints(state with { CharacterId = "other" }, map, 1001));
        Assert.Empty(InstanceMapCatalog.QuestPoints(state, map, 1000 + 7 * 86400));
        quest["complete"] = true;
        Assert.Equal("return", Assert.Single(InstanceMapCatalog.QuestPoints(state, map, 1002)).Id);
        state.Sections["quests"] = new("available", 1003, new() { ["active"] = new JsonArray() });
        Assert.Empty(InstanceMapCatalog.QuestPoints(state, map, 1003));
    }

    [Fact]
    public void SourcedChatMarkersRenderOnlyOnTheirFloorAndRetainExpiryCharacterAndFilterBoundaries()
    {
        Exception? failure = null;
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-instance-chat-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); var state = Inside(mapId: null);
                var first = InstanceMapCatalog.PlayerMap(state, null)!;
                var second = InstanceMapCatalog.Floors(first).Last();
                MapPoi Pin(string id, int map) => new(id, map, "Fixture quest object", "Landmark", .4, .5,
                    "AI research · Fixture", "https://example.com/object", Notes: "Sourced position on this floor");
                state = state with { ChatMapReferences = ChatMapAnnotations.Merge(state, [Pin("object", first.Id), Pin("other-floor", second.Id)], now) };
                var entries = state.ChatMapReferences;
                state = state with { ChatMapReferences = [.. entries,
                    entries[0] with { Location = Pin("expired", first.Id), ResearchedAt = now - 100, ExpiresAt = now - 1 },
                    entries[0] with { Location = Pin("other-character", first.Id), OwnerCharacterId = "other" }] };
                using var form = new MapForm(() => [state], root, state.CharacterId, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                form.Show(); form.PerformLayout();
                Assert.Contains(form.Canvas.Points, pin => pin.Id == "object");
                Assert.DoesNotContain(form.Canvas.Points, pin => pin.Id is "expired" or "other-character" or "other-floor");
                var marker = form.Canvas.Points.Single(pin => pin.Id == "object");
                var projected = form.Canvas.View.Project(new(marker.X, marker.Y), form.Canvas.Width, form.Canvas.Height);
                Click(form.Canvas, new((int)projected.X, (int)projected.Y));
                Assert.Contains(Descendants(form.PoiWindow()).OfType<RichTextBox>(), text => text.Text.Contains("Fixture quest object"));
                var sources = (Dictionary<string, ToolStripMenuItem>)typeof(MapForm).GetField("sources", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;
                sources["Research pins"].Checked = false;
                Assert.DoesNotContain(form.Canvas.Points, pin => pin.Id == "object");
                sources["Research pins"].Checked = true;
                SelectFloor(form, second);
                Assert.Contains(form.Canvas.Points, pin => pin.Id == "other-floor");
                Assert.DoesNotContain(form.Canvas.Points, pin => pin.Id == "object");
                Preview(form, "instance-chat-marker.png");
                Assert.Equal(entries[0].ResearchedAt, state.ChatMapReferences[0].ResearchedAt);
                Assert.Empty(state.Conversation); Assert.Empty(state.History); Assert.Null(state.ChatJourney);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static CharacterState Inside(int id = 36, string kind = "party", int? mapId = 947)
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        state.Sections["progression"] = new("partial", 1000, new() { ["currentInstance"] = new JsonObject
            { ["instanceId"] = id, ["kind"] = kind, ["name"] = "Observed instance" } });
        return state with { Telemetry = new("partial", 1000, new() { ["mapId"] = mapId }) };
    }

    [Fact]
    public void FloorsHaveVerifiedArtworkIsolatedCoordinatesAndExplicitReferenceProvenance()
    {
        var maps = InstanceMapCatalog.Maps;
        Assert.True(maps.Count >= 80);
        Assert.True(maps.Sum(m => m.Points.Count) >= 300);
        Assert.Contains(maps, m => m.Instance!.Slug == "hall-of-thanes");
        Assert.Contains(maps, m => m.Instance!.Slug == "blackmaw-hold");
        Assert.Equal(9, maps.Where(m => m.Instance!.Kind == "Raid").Select(m => m.Instance!.Slug).Distinct().Count());
        Assert.DoesNotContain(maps, m => MapCatalog.WorldMaps.Any(world => world.Id == m.Id));
        var hierarchy = MapCatalog.Hierarchy(Inside());
        foreach (var map in maps)
        {
            Assert.NotNull(map.Instance);
            Assert.True(map.Id >= 1_000_000_000);
            Assert.Null(hierarchy.Project(new(.3, .4), map.Id, map.Instance.ParentMapId));
            Assert.Null(hierarchy.Project(new(.3, .4), map.Instance.ParentMapId, map.Id));
            Assert.All(map.Points, pin =>
            {
                Assert.True(pin.Valid); Assert.Equal("Boss", pin.Category); Assert.Equal(map.Id, pin.MapId);
                Assert.False(pin.NextStep); Assert.False(pin.RouteDestination);
                Assert.StartsWith("https://", pin.SourceUrl); Assert.Equal(MapPoiSymbol.Skull, MapPoiIcons.SymbolFor(pin));
            });
            using var art = MapCatalog.Image(map);
            Assert.NotNull(art); Assert.Equal(1002, art.Width); Assert.Equal(668, art.Height);
            if (map.Instance.SourceBuild is { } build)
                Assert.All(map.Points, pin => { Assert.Contains(build, pin.Source); Assert.Contains("unverified", pin.Notes); });
        }
        var upper = maps.Single(m => m.Instance!.Slug == "the-deadmines" && m.Instance.Floor == 1);
        var cove = maps.Single(m => m.Instance!.Slug == "the-deadmines" && m.Instance.Floor == 2);
        Assert.Contains(upper.Points, p => p.Name == "Rhahk'Zor");
        Assert.DoesNotContain(upper.Points, p => p.Name == "Edwin VanCleef");
        Assert.Contains(cove.Points, p => p.Name == "Edwin VanCleef");
    }

    [Fact]
    public void ShadowfangKeepFallbackIncludesEveryNativeFloorWithPrivateCoordinates()
    {
        using var scope = PublicReferenceAssets.Isolate();
        var state = Inside(33, mapId: null);
        state.Sections["client"].Data!["build"] = "71619";
        var first = InstanceMapCatalog.PlayerMap(state, null)!;
        var floors = InstanceMapCatalog.Floors(first).ToArray();
        Assert.Equal(Enumerable.Range(1, 7), floors.Select(map => map.Instance!.Floor));
        Assert.Equal(new[] { "Lower Observatory", "Upper Observatory", "Lord Godfrey's Chamber", "The Wall Walk" },
            floors.Skip(3).Select(map => map.Instance!.FloorName));
        Assert.Equal(new[] { 1766984407, 1325511924, 1893691039, 1685613589 }, floors.Skip(3).Select(map => map.Id));
        var retail = MapCatalog.For(RetailTests.State()).Select(map => map.Id).ToHashSet();
        var snapshot = PlayerMapSnapshot.From(state);
        foreach (var map in floors.Skip(3))
        {
            Assert.Equal("Forever/1.60.1/71619", map.Instance!.ClientKey);
            Assert.Equal("1.60.1.71619", map.Instance.SourceBuild);
            Assert.Null(map.Instance.UiMapId);
            Assert.Empty(map.Points);
            Assert.DoesNotContain(map.Id, retail);
            Assert.Null(InstanceMapCatalog.VisiblePosition(snapshot with { MapId = map.Id, Position = new(.3, .4) }, map));
            using var image = MapCatalog.Image(map);
            Assert.NotNull(image);
            Assert.Equal(new Size(1002, 668), image.Size);
        }
    }

    [Fact]
    public void PrismaticTalusAddsAnOfflineFloorWithoutInventingPositions()
    {
        using var scope = PublicReferenceAssets.Isolate();
        var state = Inside(3001, mapId: null);
        state.Sections["client"].Data!["build"] = "71619";
        var terrace = InstanceMapCatalog.PlayerMap(state, null)!;
        var levels = InstanceMapCatalog.Floors(terrace).ToArray();
        Assert.Equal(new[] { 1371134617, 1234471518 }, levels.Select(map => map.Id));
        var cave = levels[1];
        Assert.Equal("Prismatic Talus", cave.Instance!.FloorName);
        Assert.Equal("Forever/1.60.1/71619", cave.Instance.ClientKey);
        Assert.Null(cave.Instance.UiMapId);
        Assert.Empty(cave.Points);
        Assert.NotEmpty(InstanceMapCatalog.NativeFloorSources(cave)!);
        Assert.Equal("Minimap imagery · 1.60.1.71619", InstanceMapCatalog.NativeFloorNotice(cave));
        using (var source = GameFiles.Open("Maps.native-instance-floors.json"))
        using (var receipt = System.Text.Json.JsonDocument.Parse(source!))
        {
            var groups = receipt.RootElement.GetProperty("groups").EnumerateArray().ToArray();
            Assert.Equal(7, groups.Count(group => group.GetProperty("interior").GetBoolean()));
            var exterior = Assert.Single(groups, group => !group.GetProperty("interior").GetBoolean());
            Assert.Equal(18879, exterior.GetProperty("groupId").GetInt32());
            Assert.Equal("not published", exterior.GetProperty("tile").GetString());
            var exteriorArtwork = receipt.RootElement.GetProperty("exteriorMaterialArtwork");
            Assert.Equal(18879, exteriorArtwork.GetProperty("groupId").GetInt32());
            Assert.Equal(4841, exteriorArtwork.GetProperty("recoveredPixels").GetInt32());
        }
        Assert.Null(InstanceMapCatalog.NativeFloorSources(cave with { ArtSha256 = "unverified" }));
        Assert.Equal(terrace.Id, InstanceMapCatalog.ParentMapId(cave));
        var hierarchy = MapCatalog.Hierarchy(state);
        Assert.Null(hierarchy.Project(new(.3, .4), terrace.Id, cave.Id));
        Assert.DoesNotContain(MapCatalog.For(RetailTests.State()), map => map.Id == cave.Id);
        using var art = MapCatalog.Image(cave);
        Assert.NotNull(art);
        Assert.Equal(new Size(1002, 668), art.Size);
        Assert.InRange(Assert.IsType<Bitmap>(art).GetPixel(107, 171).R, 65, 95);
        state.Sections["zone"] = new("partial", 1001, new() { ["zone"] = "Observed instance", ["subzone"] = "Prismatic Talus" });
        Assert.Equal(cave.Id, InstanceMapCatalog.PlayerMap(state, null)?.Id);
        Assert.Null(InstanceMapCatalog.VisiblePosition(PlayerMapSnapshot.From(state) with { MapId = cave.Id, Position = new(.3, .4) }, cave));
    }

    [Fact]
    public void UpperBlackrockSpireKeepsItsOwnFloorsAndTheFallbackOverview()
    {
        using var scope = PublicReferenceAssets.Isolate();
        var state = Inside(229, mapId: null);
        state.Sections["client"].Data!["build"] = "71619";
        var lower = InstanceMapCatalog.Maps.Single(map =>
            map.Instance is { Slug: "blackrock-spire", FloorName: "Hall of Blackhand" });
        var firstUpper = InstanceMapCatalog.Maps.Single(map =>
            map.Instance is { Slug: "upper-blackrock-spire", FloorName: "Dragonspire Hall" });
        var upper = InstanceMapCatalog.Floors(firstUpper).ToArray();
        Assert.Equal(new[] { "Overview", "Dragonspire Hall", "Hall of Binding", "Blackrock Stadium" },
            upper.Select(map => map.Instance!.FloorName));
        Assert.Equal(6, InstanceMapCatalog.Floors(lower).Count());
        Assert.Equal(1682105274, upper[0].Id);
        Assert.Equal(9, upper[0].Points.Count);
        Assert.True(InstanceMapCatalog.IsBundledOverview(upper[0]));
        var entrance = new MapPoi("spire", 1427, "Blackrock Spire", "Dungeon", .5, .5, "Fixture");
        Assert.Equal(2, InstanceGuideLinks.ForPoi(entrance, state).Count);
        Assert.All(upper.Skip(1), map =>
        {
            Assert.Equal(229, map.Instance!.GameMapId);
            Assert.Null(map.Instance.UiMapId);
            Assert.Empty(map.Points);
            Assert.Equal("Minimap imagery · 1.60.1.71619", InstanceMapCatalog.NativeFloorNotice(map));
            Assert.Null(MapCatalog.Hierarchy(state).Project(new(.3, .4), map.Id, lower.Id));
            Assert.DoesNotContain(MapCatalog.For(RetailTests.State()), retail => retail.Id == map.Id);
            using var image = MapCatalog.Image(map);
            Assert.NotNull(image);
            Assert.Equal(new Size(1002, 668), image.Size);
        });
        state.Sections["zone"] = new("partial", 1001, new() { ["zone"] = "Upper Blackrock Spire", ["subzone"] = "The Rookery" });
        Assert.Equal("Hall of Binding", InstanceMapCatalog.PlayerMap(state, lower, null, out var area)?.Instance?.FloorName);
        Assert.Equal("The Rookery", area?.Name);
        state.Sections["zone"] = new("partial", 1002, new() { ["zone"] = "Blackrock Spire", ["subzone"] = "Hall of Blackhand" });
        Assert.Equal(firstUpper.Id, InstanceMapCatalog.PlayerMap(state, firstUpper, null, out area)?.Id);
        Assert.Null(area);
    }

    [Theory]
    [InlineData(3052, 1452, "barrow-deeps", 3)]
    [InlineData(2981, 2482, "hyjal-summit", 4)]
    public void ForeverRaidDiagramsKeepTheirPrivateLayoutAndSource(int gameMap, int parent, string slug, int floorCount)
    {
        var floors = InstanceMapCatalog.Maps.Where(map => map.Instance!.Slug == slug).OrderBy(map => map.Instance!.Floor).ToArray();
        Assert.Equal(floorCount, floors.Length);
        Assert.Equal(Enumerable.Range(1, floorCount), floors.Select(map => map.Instance!.Floor));
        Assert.All(floors, map =>
        {
            Assert.Equal(gameMap, map.Instance!.GameMapId);
            Assert.Equal(parent, map.Instance.ParentMapId);
            Assert.Equal("Forever/1.60.1/71619", map.Instance.ClientKey);
            Assert.Null(map.Instance.UiMapId);
            Assert.Equal(gameMap == 3052 && map.Instance.Floor > 1 ? "1.60.1.71619" : null, map.Instance.SourceBuild);
            Assert.Empty(map.Points);
            Assert.Contains("Checkov23/ForeverDungeonRoutes", map.SourceUrl);
            Assert.DoesNotContain(MapCatalog.For(RetailTests.State()), retail => retail.Id == map.Id);
        });
        if (gameMap == 3052)
        {
            Assert.Equal(new[] { 1161915876, 1849928878, 1029423849 }, floors.Select(map => map.Id));
            Assert.Equal(new[] { "The Barrow Deeps", "Vor'danaar Prison", "The Shadow Expanse" },
                floors.Select(map => map.Instance!.FloorName));
            Assert.Null(InstanceMapCatalog.NativeFloorNotice(floors[0]));
            Assert.All(floors.Skip(1), map =>
            {
                Assert.Equal("Minimap imagery · 1.60.1.71619", InstanceMapCatalog.NativeFloorNotice(map));
                using var image = MapCatalog.Image(map);
                Assert.NotNull(image);
                Assert.Equal(new Size(1002, 668), image.Size);
                Assert.Null(MapCatalog.Hierarchy(Inside()).Project(new(.3, .4), map.Id, floors[0].Id));
            });
        }
        var entrance = Assert.Single(MapCatalog.WorldMaps.Single(map => map.Id == parent).Points,
            pin => pin.Name == floors[0].Instance!.Name + " entrance");
        Assert.Equal(floors[0].Id, Assert.Single(InstanceGuideLinks.ForPoi(entrance, Inside())).Id);
        Assert.Empty(InstanceGuideLinks.ForPoi(entrance, RetailTests.State()));
    }

    [Fact]
    public void SupportedInstanceIdentitySelectsReferenceWithoutGuessingFloorOrPlayerCoordinates()
    {
        var state = Inside(mapId: null);
        var first = InstanceMapCatalog.PlayerMap(state, null)!;
        Assert.Equal("the-deadmines", first.Instance!.Slug);
        Assert.Null(PlayerMapSnapshot.From(state).Position);
        var second = InstanceMapCatalog.Floors(first).Last();
        Assert.Equal(second, InstanceMapCatalog.PlayerMap(state, second));
        Assert.Null(InstanceMapCatalog.PlayerMap(Inside(36, "none"), second));
        Assert.Null(InstanceMapCatalog.PlayerMap(Inside(999999), second));
        state.Sections["client"].Data!["build"] = "99999";
        Assert.NotNull(InstanceMapCatalog.PlayerMap(state, null));
        var left = Inside() with { Telemetry = new("available", 1001, new() { ["mapId"] = 1436 }) };
        Assert.Null(InstanceMapCatalog.PlayerMap(left, second));
        Assert.Equal("Raid", InstanceMapCatalog.PlayerMap(Inside(249, "raid"), null)!.Instance!.Kind);
    }

    [Fact]
    public void ActualFloorBossAndPlayerControlsWorkLocallyAndKeepPlayerOffReferenceDiagrams()
    {
        Exception? failure = null;
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-instance-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = Inside(mapId: null);
                using var form = new MapForm(() => [state], root, state.CharacterId, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                form.Show(); form.PerformLayout();
                var first = InstanceMapCatalog.PlayerMap(state, null)!;
                Assert.Equal(first.Id, form.Canvas.Tag);
                Assert.Null(form.Canvas.Player);
                // Even a stale/malformed export containing a private atlas ID cannot turn diagram
                // coordinates into an observed player position or inject an outdoor overlay.
                state = state with { Telemetry = new("available", 1000, new() { ["mapId"] = first.Id, ["x"] = .3, ["y"] = .4 }),
                    MapObservation = new("available", 1000, new() { ["mapId"] = first.Id,
                        ["points"] = new JsonArray(new JsonObject { ["id"] = "foreign", ["mapId"] = first.Id, ["name"] = "Not an instance reference",
                            ["category"] = "Landmark", ["x"] = .5, ["y"] = .5, ["source"] = "Fixture" }) }) };
                typeof(MapForm).GetMethod("RefreshMap", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null);
                Assert.Null(form.Canvas.Player);
                Assert.DoesNotContain(form.Canvas.Points, p => p.Id == "foreign");
                Assert.DoesNotContain(Descendants(form), c => c.Name is "InstanceBoss" or "InstanceCoverage");
                var cove = InstanceMapCatalog.Floors(first).Last();
                SelectFloor(form, cove);
                Assert.Contains(form.Canvas.Points, p => p.Name == "Edwin VanCleef");
                typeof(MapForm).GetMethod("RefreshMap", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null);
                Assert.Equal(cove.Id, form.Canvas.Tag);
                SelectFloor(form, first);
                var boss = form.Canvas.Points.Single(p => p.Name == "Rhahk'Zor");
                var bossPoint = form.Canvas.View.Project(new(boss.X, boss.Y), form.Canvas.Width, form.Canvas.Height);
                Click(form.Canvas, new((int)bossPoint.X, (int)bossPoint.Y));
                Assert.Equal(first.Id, form.Canvas.Tag);
                var selected = Descendants(form.PoiWindow()).OfType<RichTextBox>().Single(c => c.Name == "SelectedPoiText");
                Assert.Contains("Rhahk'Zor", selected.Text);
                var pin = form.Canvas.Points.First(p => p.Category == "Boss");
                var point = form.Canvas.View.Project(new(pin.X, pin.Y), form.Canvas.Width, form.Canvas.Height);
                Assert.Equal(pin, form.Canvas.HitTest(new((int)point.X, (int)point.Y)));
                Assert.Null(form.Canvas.Player);
                Assert.Empty(state.Conversation);
                Assert.Empty(state.BackgroundConversation);
                Assert.Empty(state.History);
                Preview(form, "instance-deadmines.png");
                state = Inside(249, "raid", mapId: null);
                Descendants(form).OfType<Button>().Single(c => c.Name == "PlayerLocation").PerformClick();
                var raid = MapCatalog.Maps.Single(m => m.Id == (int)form.Canvas.Tag!);
                Assert.Equal("Raid", raid.Instance!.Kind);
                Assert.DoesNotContain(Descendants(form), c => c.Name is "InstanceFloor" or "InstanceMapControls");
                Assert.Contains("The current layout and available encounters may differ from this map.", selected.Text);
                Assert.DoesNotContain("Forever build", selected.Text);
                Assert.Null(form.Canvas.Player);
                Preview(form, "instance-onyxia.png");
                state = Inside(70, mapId: null);
                var floor = InstanceMapCatalog.PlayerMap(state, null)!;
                var target = floor.Points.First();
                var search = InstanceMapCatalog.QuestRooms(floor).First();
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                state.Sections["quests"] = new("available", now, new() { ["active"] = new JsonArray(
                    new JsonObject { ["id"] = 123, ["title"] = "Fixture quest", ["complete"] = false }) });
                var objective = new MapPoi("quest-boss", floor.Id, target.Name, "Quest", target.X, target.Y,
                    "AI research", "https://example.com/fixture", "Defeat the target", QuestId: 123, ObjectiveKind: "Combat")
                    { ItineraryKey = InstanceMapCatalog.BossKey(floor, target) };
                var assessed = new Recommendation("Assessment", [new("Fixture", objective.SourceUrl!)], "work",
                    WebResearchPerformed: true, MapPins: [objective, objective with { Id = "quest-area", Geometry = "Area",
                        Name = "Enemy area", ItineraryKey = search.RoomKey }]);
                state = state with { Research = ResearchMapPins.FromAnswer(state, assessed, now) };
                state.Sections["zone"] = new("partial", DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                    new() { ["zone"] = "Observed instance", ["subzone"] = "Temple Hall" });
                typeof(MapForm).GetMethod("RefreshMap", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, null);
                Assert.NotNull(form.Canvas.RoomOutline);
                Assert.Null(form.Canvas.Player);
                using var capture = new Bitmap(form.Canvas.Width, form.Canvas.Height);
                form.Canvas.DrawToBitmap(capture, form.Canvas.ClientRectangle);
                Preview(form, "instance-temple-hall.png");
                using var plain = new Bitmap(capture.Width, capture.Height);
                form.Canvas.FollowPlayer = false;
                form.Canvas.DrawToBitmap(plain, form.Canvas.ClientRectangle);
                form.Canvas.FollowPlayer = true;
                var goldPixels = 0;
                for (var y = 0; y < capture.Height; y += 3)
                    for (var x = 0; x < capture.Width; x += 3)
                    {
                        var color = capture.GetPixel(x, y);
                        if (color.R > plain.GetPixel(x, y).R + 15 && color.R > color.G && color.G > color.B)
                            goldPixels++;
                    }
                Assert.True(goldPixels > 10);
                Assert.Contains(form.Canvas.Points, p => p.Id == "quest-area");
                var bossCenter = form.Canvas.View.Project(new(target.X, target.Y), form.Canvas.Width, form.Canvas.Height);
                Assert.Equal("quest-boss", form.Canvas.HitTest(Point.Round(new PointF((float)bossCenter.X, (float)bossCenter.Y)))?.Id);
                SelectFloor(form, InstanceMapCatalog.Floors(floor).Last());
                Assert.Null(form.Canvas.RoomOutline);
                Assert.DoesNotContain(form.Canvas.Points, p => p.Id == "quest-area" || p.Id == "quest-boss");
                Assert.Empty(state.History);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(1421, "Shadowfang Keep", "shadowfang-keep", false)]
    [InlineData(1420, "Scarlet Monastery", "scarlet-monastery-library", true)]
    [InlineData(1445, "Onyxia's Lair", "onyxias-lair", false)]
    public void EntranceClickOpensDetailsAndAUniqueMapOrAnExplicitChoiceForSharedEntrances(int outdoorMap, string name, string slug, bool shared)
    {
        Exception? failure = null;
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-instance-poi-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = ContextMerger.Apply(null, ContextTests.Update()) with
                {
                    Telemetry = new("available", 1000, new() { ["mapId"] = outdoorMap }),
                    MapObservation = new("available", 1000, new() { ["mapId"] = outdoorMap,
                        ["points"] = new JsonArray(System.Text.Json.JsonSerializer.SerializeToNode(
                            new MapPoi("fixture:entrance", outdoorMap, name, "Dungeon", .8, .3, "Game area POI API"), Protocol.Json)) })
                };
                using var view = new AdviceView(() => (null, "Fixture"), states: () => [state], compact: true);
                using var form = new MapForm(() => [state], root, state.CharacterId, companion: view, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                form.Show(); form.PerformLayout();
                Assert.DoesNotContain(form.Canvas.MapTargets, t => t.Kind is "Dungeon" or "Raid");
                var entrance = form.Canvas.Points.Single(p => p.Id == "fixture:entrance");
                var point = form.Canvas.View.Project(new(entrance.X, entrance.Y), form.Canvas.Width, form.Canvas.Height);
                Click(form.Canvas, new((int)point.X, (int)point.Y));
                Assert.True(form.PoiWindow().Visible);
                var details = Descendants(form.PoiWindow()).OfType<SelectedPoiView>().Single();
                var text = Descendants(details).OfType<RichTextBox>().Single();
                Assert.Contains(details.ReferenceLinks, link => link.Url.Host == "undying.app");
                if (shared)
                {
                    Assert.Equal(outdoorMap, form.Canvas.Tag);
                    Assert.Contains("Instances at this location", text.Text);
                    foreach (var wing in new[] { "Armory", "Cathedral", "Graveyard", "Library" }) Assert.Contains("Scarlet Monastery: " + wing, text.Text);
                    Preview(form, "instance-poi-shared-entrance.png");
                    var resolver = (ItemTextLinks)typeof(SelectedPoiView).GetField("links", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(details)!;
                    text.Select(text.Text.IndexOf("Scarlet Monastery: Library", StringComparison.Ordinal), 0);
                    Assert.True(resolver.ActivateSelection());
                }
                var selectedMap = MapCatalog.Maps.Single(m => m.Id == (int)form.Canvas.Tag!);
                Assert.Equal(slug, selectedMap.Instance!.Slug);
                Assert.True(form.PoiWindow().Visible);
                Assert.DoesNotContain(Descendants(form), c => c.Name is "InstanceFloor" or "InstanceMapControls");
                if (InstanceMapCatalog.Floors(selectedMap).Count() == 1)
                {
                    Assert.DoesNotContain("Level 1", selectedMap.Name);
                    Assert.DoesNotContain(Descendants(form).OfType<Label>(), label => label.Visible && label.Text.Contains("Level 1", StringComparison.Ordinal));
                    Assert.DoesNotContain("Level 1", text.Text);
                    Assert.All(selectedMap.Points, pin => Assert.DoesNotContain("Level 1", pin.Notes ?? ""));
                }
                Assert.DoesNotContain(Descendants(form).OfType<Label>(), label => label.Visible && label.Text.Contains("Reference floor", StringComparison.Ordinal));
                Assert.DoesNotContain(Descendants(form), c => c.Name is "InstanceBoss" or "InstanceCoverage");
                Assert.Empty(state.Conversation); Assert.Empty(state.BackgroundConversation); Assert.Empty(state.History);
                Preview(form, "instance-poi-" + slug + ".png");
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void InstanceGuideLinksCoverEveryInstanceAndNeverFuzzilyOpenUnrelatedNames()
    {
        foreach (var map in InstanceMapCatalog.Maps)
        {
            var guide = InstanceGuideLinks.For(map);
            Assert.NotNull(guide); Assert.StartsWith("https://", guide.Url);
        }
        Assert.Empty(InstanceGuideLinks.ForPoi(new("unknown", 1421, "Unknown Keep", "Dungeon", .5, .5, "Fixture")));
        Assert.Empty(InstanceGuideLinks.ForPoi(new("quest", 1421, "Shadowfang Keep", "Quest", .5, .5, "Fixture")));
    }

    private static void Click(MapCanvas canvas, Point point)
    {
        foreach (var method in new[] { "OnMouseDown", "OnMouseUp" }) typeof(MapCanvas)
            .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(canvas,
                [new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)]);
    }

    private static void Preview(Form form, string name)
    {
        if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is not { } output) return;
        Directory.CreateDirectory(output);
        using var bitmap = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(bitmap, new(Point.Empty, form.Size)); bitmap.Save(Path.Combine(output, name));
    }
    private static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>()
        .SelectMany(c => new[] { c }.Concat(Descendants(c)));
}
