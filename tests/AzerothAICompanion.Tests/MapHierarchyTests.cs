using System.Drawing;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MapHierarchyTests
{
    [Theory]
    [InlineData(true, 76)]
    [InlineData(true, 108)]
    [InlineData(true, 194)]
    [InlineData(true, 1317)]
    [InlineData(false, 1412)]
    [InlineData(false, 1413)]
    [InlineData(false, 1417)]
    [InlineData(false, 1434)]
    [InlineData(false, 1447)]
    [InlineData(false, 2521)]
    [InlineData(false, 2548)]
    public void ReviewedTerrainAppearsOnTheNormalMapWithoutOpeningAPreview(bool retail, int mapId)
    {
        var directory = Directory.CreateTempSubdirectory("world-terrain-view-");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var state = RetailTests.State(retail);
                if (!retail) state.Sections["client"].Data!["build"] = "71619";
                var map = Assert.Single(MapCatalog.For(state), item => item.Id == mapId);
                using var baseline = retail ? RetailMapImage.Create(map, directory.FullName) : MapCatalog.Image(map);
                Assert.NotNull(baseline);
                var archiveName = retail ? $"Retail.RevealedMaps.{mapId % 4}.zip" : "Maps.exploration-art.zip";
                using var source = GameFiles.Open(archiveName)!;
                using var archive = new ZipArchive(source);
                using var receiptStream = archive.GetEntry($"{mapId}.terrain.json")!.Open();
                using var receipt = JsonDocument.Parse(receiptStream);
                var x = receipt.RootElement.GetProperty("x").GetInt32();
                var y = receipt.RootElement.GetProperty("y").GetInt32();
                using var picture = archive.GetEntry($"{mapId}.terrain.png")!.Open();
                using var layer = new Bitmap(picture);
                var changedPixels = from dy in Enumerable.Range(0, layer.Height)
                                    from dx in Enumerable.Range(0, layer.Width)
                                    where dx % 4 == 0 && dy % 4 == 0 && layer.GetPixel(dx, dy).A > 100
                                    select new Point(x + dx, y + dy);

                using var form = new MapForm(() => [state], directory.FullName, state.CharacterId, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                form.Show();
                typeof(MapForm).GetMethod("NavigateToMap", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(form, [mapId, false]);
                Assert.Equal(mapId, form.Canvas.Tag);
                Assert.Null(form.Canvas.View.ArtworkMapFrame);
                Assert.DoesNotContain(form.Dialogs(), dialog => dialog.Name == "MapArtworkPreview");
                var artwork = Assert.IsType<Bitmap>(form.Canvas.Art);
                Assert.Equal(baseline.Size, artwork.Size);
                Assert.Equal(baseline.GetPixel(0, 0), artwork.GetPixel(0, 0));
                var changed = Assert.Single(changedPixels.Where(pixel =>
                    baseline.GetPixel(pixel.X, pixel.Y) != artwork.GetPixel(pixel.X, pixel.Y)).Take(1));

                state.Sections["client"].Data!["build"] = retail ? "71585" : "71618";
                using var differentBuild = retail
                    ? RetailMapImage.Create(map, directory.FullName, out _, out _, state: state)
                    : MapCatalog.Image(map, state);
                Assert.NotNull(differentBuild);
                Assert.Equal(baseline.GetPixel(changed.X, changed.Y), differentBuild.GetPixel(changed.X, changed.Y));
            }
            catch (Exception error) { failure = error; }
        });
        try
        {
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
            if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
    }

    [Fact]
    public void ForeverBarrensFallbackDisplaysTheNortheasternTile()
    {
        using var catalogue = GameFiles.Open("Maps.catalog.json");
        Assert.NotNull(catalogue);
        var maps = System.Text.Json.JsonSerializer.Deserialize<List<MapDefinition>>(catalogue, Protocol.Json);
        Assert.NotNull(maps);
        var barrens = Assert.Single(maps, map => map.Id == 1413);
        using var artwork = MapCatalog.BundledImage(barrens.Id, barrens.ArtSha256);
        Assert.NotNull(artwork);
        Assert.Equal(new Size(1002, 668), artwork.Size);
        Assert.True(Enumerable.Range(0, 7).SelectMany(x => Enumerable.Range(0, 8)
            .Select(y => artwork.GetPixel(785 + x * 25, 30 + y * 28).ToArgb())).Distinct().Count() > 16);
    }

    [Fact]
    public void BlpMapTextureDecodesOnlyTheSelectedRegion()
    {
        var data = new byte[1188];
        "BLP2"u8.CopyTo(data);
        data[4] = 1;
        data[8] = 2;
        data[12] = 8;
        data[16] = 4;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(20), 1172);
        data[84] = 16;
        data[1173] = 248; // Red, RGB565.
        data[1180] = 31; // Blue, RGB565.
        using var chart = BlpMapTexture.Decode(data, new Rectangle(3, 1, 4, 3));
        Assert.Equal(new Size(4, 3), chart.Size);
        Assert.Equal(Color.Red.ToArgb(), chart.GetPixel(0, 0).ToArgb());
        Assert.Equal(Color.Blue.ToArgb(), chart.GetPixel(1, 2).ToArgb());
        Assert.Throws<InvalidDataException>(() => BlpMapTexture.Decode(data, new Rectangle(6, 0, 3, 4)));
        Assert.Throws<InvalidDataException>(() => BlpMapTexture.Decode(data.AsSpan(0, 1187), new Rectangle(0, 0, 4, 4)));
    }

    [Theory]
    [InlineData(3001, "Prismatic Talus", "PrismaticTalus")]
    [InlineData(3052, "Vor'danaar Prison", "VordanaarPrison")]
    [InlineData(3052, "The Shadow Expanse", "ShadowExpanse")]
    public void LocalDungeonArtworkRequiresTheReviewedForeverFloorAndSource(int gameMapId, string floorName, string tilePrefix)
    {
        var state = RetailTests.State(false);
        var cave = Assert.Single(InstanceMapCatalog.Maps, map =>
            map.Instance is { } instance && instance.GameMapId == gameMapId && instance.FloorName == floorName);
        var terrace = Assert.Single(InstanceMapCatalog.Maps, map =>
            map.Instance is { Floor: 1 } instance && instance.GameMapId == gameMapId);
        Assert.False(ForeverDungeonArtwork.Supports(state, cave));
        state.Sections["client"].Data!["build"] = "71619";
        Assert.True(ForeverDungeonArtwork.Supports(state, cave));
        Assert.False(ForeverDungeonArtwork.Supports(state, terrace));
        Assert.False(ForeverDungeonArtwork.Supports(RetailTests.State(), cave));
        Assert.False(ForeverDungeonArtwork.Supports(state, cave with { ArtSha256 = "" }));

        var root = Directory.CreateTempSubdirectory("forever-leatrix-");
        try
        {
            var path = Path.Combine(root.FullName, "wrong.blp");
            File.WriteAllBytes(path, new byte[64]);
            Assert.Null(ForeverDungeonArtwork.Open(state, terrace, path));
            Assert.Throws<InvalidDataException>(() => ForeverDungeonArtwork.Open(state, cave, path));

            var archivePath = Path.Combine(root.FullName, "wrong.zip");
            using (var archive = new System.IO.Compression.ZipArchive(File.Create(archivePath), System.IO.Compression.ZipArchiveMode.Create))
            {
                for (var tile = 1; tile <= 6; tile++)
                {
                    using var entry = archive.CreateEntry($"DungeonNav/Media/Art/{tilePrefix}{tile}.blp").Open();
                    entry.Write(new byte[175948]);
                }
            }
            Assert.Throws<InvalidDataException>(() => ForeverDungeonArtwork.Open(state, cave, archivePath));
            Assert.Null(ForeverDungeonArtwork.Open(RetailTests.State(), cave, archivePath));

            var game = root.CreateSubdirectory("_forever_");
            File.WriteAllText(Path.Combine(game.FullName, ".flavor.info"), "wowf");
            Assert.Null(ForeverDungeonArtwork.OpenInstalled(state, cave, game.FullName));
            var installed = game.CreateSubdirectory(Path.Combine("Interface", "AddOns", "Leatrix_Maps"));
            var installedPath = Path.Combine(installed.FullName, "Leatrix_Maps_Dungeon_Art5.blp");
            using (var unreadableAtlas = File.Create(installedPath))
                unreadableAtlas.SetLength(2797388);
            Assert.Null(ForeverDungeonArtwork.OpenInstalled(state, cave, game.FullName));
            var dungeonNav = game.CreateSubdirectory(Path.Combine("Interface", "AddOns", "DungeonNav", "Media", "Art"));
            File.WriteAllBytes(Path.Combine(dungeonNav.FullName, $"{tilePrefix}1.blp"), new byte[175948]);
            Assert.Null(ForeverDungeonArtwork.OpenInstalled(state, cave, game.FullName));
            Assert.Null(ForeverDungeonArtwork.OpenInstalled(state, terrace, game.FullName));
            Assert.Null(ForeverDungeonArtwork.OpenInstalled(RetailTests.State(), cave, game.FullName));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("Prismatic Talus")]
    [InlineData("Vor'danaar Prison")]
    [InlineData("The Shadow Expanse")]
    public void ForeverDungeonDiagramStaysOnItsReviewedFloorAndSwitchesToTheNativeFrame(string floorName)
    {
        var directory = Directory.CreateTempSubdirectory("forever-leatrix-view-");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var state = RetailTests.State(false);
                state.Sections["client"].Data!["build"] = "71619";
                var cave = Assert.Single(InstanceMapCatalog.Maps, map =>
                    map.Instance?.FloorName == floorName);
                var store = new SqliteMapPreferencesStore(directory.FullName);
                var missing = new MapArtworkPreference(cave.Id, Path.Combine(directory.FullName, "moved.blp"));
                store.Save(state.CharacterId, new([], [], FollowPlayer: false, MapId: cave.Id, LocalArtwork: missing));
                using var form = new MapForm(() => [state], directory.FullName, state.CharacterId,
                    useLocalRouting: false) { Opacity = 0, ShowInTaskbar = false };
                form.Show();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                void Browse(int id) => typeof(MapForm).GetMethod("NavigateToMap", flags)!.Invoke(form, [id, false]);
                Browse(cave.Id);
                var button = Descendants(form).OfType<MapVersionsButton>().Single();
                var menu = button.ContextMenuStrip!;
                ToolStripMenuItem OpenVersion(string label)
                {
                    button.PerformClick();
                    return Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == label);
                }
                Assert.True(button.Visible);
                Assert.False(OpenVersion("Open local dungeon diagram…").Checked);
                menu.Close();
                var nativeSize = Assert.IsType<Bitmap>(form.Canvas.Art).Size;
                var diagram = new Bitmap(1024, 683);
                const string label = "Dungeon Maps Navigation · Dungeon diagram";
                typeof(MapForm).GetField("dungeonDiagram", flags)!.SetValue(form, new ForeverDungeonArtwork.Diagram(diagram, label));
                OpenVersion(label).PerformClick();
                Assert.Equal(cave.Id, form.Canvas.Tag);
                Assert.Equal(diagram.Size, Assert.IsType<Bitmap>(form.Canvas.Art).Size);
                Assert.Equal(label, form.Canvas.AccessibleName);
                Assert.True(form.Canvas.View.ContainArtwork);
                OpenVersion("Client minimap").PerformClick();
                Assert.Equal(nativeSize, Assert.IsType<Bitmap>(form.Canvas.Art).Size);
                Assert.False(form.Canvas.View.ContainArtwork);
                Assert.Equal(missing with { ShowIllustration = false }, store.Read(state.CharacterId)?.LocalArtwork);
                OpenVersion(label).PerformClick();
                Assert.Equal(missing, store.Read(state.CharacterId)?.LocalArtwork);

                Browse(1459);
                Assert.NotEqual(label, form.Canvas.AccessibleName);
                Browse(cave.Id);
                Assert.Equal(label, form.Canvas.AccessibleName);
                state.Sections["client"].Data!["build"] = "71542";
                form.SelectCharacter(state.CharacterId);
                Assert.NotEqual(label, form.Canvas.AccessibleName);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
    }

    [Theory]
    [InlineData(1426, "Frostmane Hold", "Thunderbrew Distillery")]
    [InlineData(1429, "Fargodeep Mine", "Jasperlode Mine", "Westbrook Garrison")]
    [InlineData(1411, "Burning Blade Coven", "Drygulch Ravine", "Razor Hill Barracks", "Skull Rock", "The Den")]
    [InlineData(1417, "Boulderfist Hall", "Boulderfist Hall", "Drywhisker Gorge", "The Sanctum", "The Tower of Arathor", "Witherbark Village")]
    [InlineData(1425, "Aerie Peak", "Aerie Peak", "Aerie Peak", "Bogen's Ledge", "Featherbeard's Hovel", "Jintha'Alor", "Quel'Danil Lodge", "Skulk Rock", "Wildhammer Keep")]
    [InlineData(1449, "Fire Plume Ridge", "Fire Plume Ridge", "Fungal Rock")]
    [InlineData(1419, "Dreadmaul Hold", "Dreadmaul Post", "Garrison Armory", "Serpent's Coil")]
    [InlineData(1413, "Boulder Lode Mine", "Dreadmist Den")]
    [InlineData(1440, "Kargathia Keep", "Raynewood Retreat", "Splintertree Post", "Splintertree Post",
        "The Dor'Danil Barrow Den", "The Howling Vale", "The Shady Nook")]
    [InlineData(1432, "North Gate Pass", "Silver Stream Mine", "South Gate Pass", "Stonesplinter Valley", "Stonesplinter Valley", "Stoutlager Inn")]
    [InlineData(1421, "Beren's Peril", "Deep Elem Mine", "Fenris Keep", "The Sepulcher", "The Skittering Dark")]
    [InlineData(1420, "Agamand Family Crypt", "Brill Town Hall", "Gallows' End Tavern", "Shadow Grave", "Shadowvale")]
    [InlineData(1433, "Render's Rock", "Rethban Caverns", "Stonewatch Keep", "Stonewatch Tower", "Tower of Ilgalar")]
    public void ForeverNativeCavePreviewsRequireTheMatchingBuildAndParent(int parent, params string[] names)
    {
        var state = RetailTests.State(false);
        Assert.Empty(ForeverCaveArtwork.Find(state, parent));
        state.Sections["client"].Data!["build"] = "71619";
        var charts = ForeverCaveArtwork.Find(state, parent).Where(chart => chart.Resource == GameFiles.ForeverCaveArchive &&
            !chart.IsIllustration && !chart.Fragment).ToArray();
        Assert.Equal(names, charts.Select(chart => chart.Name));
        Assert.Empty(ForeverCaveArtwork.Find(RetailTests.State(), parent));
        foreach (var chart in charts)
        {
            using var image = ForeverCaveArtwork.Open(state, parent, chart);
            Assert.NotNull(image);
            Assert.Equal(new Size(1002, 668), image.Size);
            Assert.Null(ForeverCaveArtwork.Open(state, 1459, chart));
            Assert.DoesNotContain(MapCatalog.For(state), map => map.Id == chart.AreaId && map.Name == chart.Name);
        }
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.True(GameFiles.Forever);
        Assert.Empty(ForeverCaveArtwork.Find(state, parent));
    }

    [Fact]
    public void EveryReviewedForeverCaveDecodesOnItsPublishedParentZone()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var expectedEntries = new HashSet<(string Archive, string Entry, int ParentMapId)>();
        foreach (var resource in new[] { GameFiles.ForeverCaveArchive, GameFiles.ForeverApproachArchive, GameFiles.ForeverTerrainArchive })
        {
            using var file = GameFiles.Open(resource);
            Assert.NotNull(file);
            using var archive = new ZipArchive(file);
            var manifest = archive.GetEntry("manifest.json");
            Assert.NotNull(manifest);
            using var contents = manifest.Open();
            using var document = JsonDocument.Parse(contents);
            var charts = document.RootElement.GetProperty("charts").Deserialize<ForeverCaveArtwork.Chart[]>(Protocol.Json);
            Assert.NotNull(charts);
            foreach (var chart in charts.Where(chart => chart.InstanceGameMapId == 0 || chart.OutdoorPlacement is not null))
            {
                Assert.NotNull(archive.GetEntry(chart.ArchiveName));
                Assert.True(expectedEntries.Add((resource, chart.ArchiveName, chart.ParentMapId)));
            }
        }

        Assert.True(expectedEntries.Count >= 460);
        var publishedEntries = new HashSet<(string Archive, string Entry, int ParentMapId)>();
        var illustrationCount = 0;
        var fragmentCount = 0;
        foreach (var map in MapCatalog.For(state))
        {
            var charts = ForeverCaveArtwork.Find(state, map.Id);
            Assert.Equal(charts.Count, charts.Select(chart => (chart.Name, chart.Sha256)).Distinct().Count());
            foreach (var chart in charts)
            {
                if (map.Id == chart.ParentMapId)
                {
                    Assert.True(publishedEntries.Add((chart.Resource, chart.ArchiveName, chart.ParentMapId)));
                    if (chart.IsIllustration) illustrationCount++;
                    if (chart.Fragment) fragmentCount++;
                }
                using var picture = ForeverCaveArtwork.Open(state, map.Id, chart);
                Assert.NotNull(picture);
                Assert.Equal(new Size(1002, 668), picture.Size);
            }
        }
        Assert.Equal(expectedEntries.Order(), publishedEntries.Order());
        Assert.Equal(39, illustrationCount);
        Assert.Equal(28, fragmentCount);
    }

    [Fact]
    public void ForeverGnomereganApproachIllustrationStaysOnDunMorogh()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        const int dunMorogh = 1426;
        var charts = ForeverCaveArtwork.Find(state, dunMorogh);
        var painting = Assert.Single(charts, chart => chart.ArtId == 1217);
        Assert.Equal(("Gnomeregan Approach", 721, 30), (painting.Name, painting.AreaId, painting.SourceMapId));
        Assert.Contains(charts, chart => chart.PlacementId == 324550 && !chart.IsIllustration);
        using var image = ForeverCaveArtwork.Open(state, dunMorogh, painting);
        Assert.NotNull(image);
        Assert.Equal(new Size(1002, 668), image.Size);
        Assert.Null(ForeverCaveArtwork.Open(state, 1429, painting));
        Assert.Null(ForeverCaveArtwork.Open(RetailTests.State(), dunMorogh, painting));
        state.Sections["client"].Data!["build"] = "71542";
        Assert.Null(ForeverCaveArtwork.Open(state, dunMorogh, painting));
    }

    [Theory]
    [InlineData("Uldaman · Main entrance", "placement-180253.jpg")]
    [InlineData("Uldaman · Back entrance", "1517.jpg")]
    public void ForeverUldamanEntrancePreviewsIdentifyTheCorrectPassage(string name, string entry)
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var chart = Assert.Single(ForeverCaveArtwork.Find(state, 1418), view => view.Name == name);
        Assert.Equal(entry, chart.ArchiveName);
        Assert.False(chart.IsIllustration);
        using var image = ForeverCaveArtwork.Open(state, 1418, chart);
        Assert.NotNull(image);
    }

    [Fact]
    public void DawningWoodCatacombsIncludesTheRecoveredLowerPassage()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var chart = Assert.Single(ForeverCaveArtwork.Find(state, 1431), map => map.AreaId == 2098);
        using var image = ForeverCaveArtwork.Open(state, 1431, chart);
        Assert.NotNull(image);

        using var source = GameFiles.Open(GameFiles.ForeverCaveArchive);
        Assert.NotNull(source);
        using var archive = new System.IO.Compression.ZipArchive(source);
        using var manifest = archive.GetEntry("manifest.json")!.Open();
        using var document = System.Text.Json.JsonDocument.Parse(manifest);
        var receipt = Assert.Single(document.RootElement.GetProperty("charts").EnumerateArray(),
            row => row.TryGetProperty("materialCutaway", out _));
        Assert.Equal(2098, receipt.GetProperty("areaId").GetInt32());
        var passage = Assert.Single(receipt.GetProperty("groups").EnumerateArray(),
            group => group.GetProperty("groupId").GetInt32() == 17616);
        Assert.InRange(passage.GetProperty("silhouetteOverlap").GetDouble(), .85, 1);
        Assert.InRange(receipt.GetProperty("groupCoverage").GetDouble(), .94, 1);
    }

    [Fact]
    public void ForeverDeeprunTramPreviewOpensFromBothCities()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var ironforge = Assert.Single(ForeverCaveArtwork.Find(state, 1455), chart => chart.NativeInteriorWorldId == 369);
        var stormwind = Assert.Single(ForeverCaveArtwork.Find(state, 1453), chart => chart.NativeInteriorWorldId == 369);
        Assert.Equal(ironforge, stormwind);
        Assert.Equal("Deeprun Tram", ironforge.Name);
        Assert.Equal("world-interior-369.jpg", ironforge.ArchiveName);
        using var ironforgeImage = ForeverCaveArtwork.Open(state, 1455, ironforge);
        using var stormwindImage = ForeverCaveArtwork.Open(state, 1453, stormwind);
        Assert.Equal(new Size(1002, 668), ironforgeImage?.Size);
        Assert.Equal(ironforgeImage?.Size, stormwindImage?.Size);
        Assert.Null(ForeverCaveArtwork.Open(state, 1458, ironforge));
        Assert.Null(ForeverCaveArtwork.Open(RetailTests.State(), 1455, ironforge));
        state.Sections["client"].Data!["build"] = "71618";
        Assert.Null(ForeverCaveArtwork.Open(state, 1453, stormwind));
    }

    [Theory]
    [InlineData(1440, "Blackfathom Deeps approach", "placement-574320.jpg", false, false)]
    [InlineData(1427, "Blackrock Mountain interior", "placement-373730.jpg", true, false)]
    [InlineData(1436, "Deadmines approach", "placement-35530.jpg", true, false)]
    [InlineData(1426, "Gnomeregan approach", "placement-324550.jpg", false, false)]
    [InlineData(1443, "Maraudon approach", "placement-492637.jpg", false, false)]
    [InlineData(1420, "Scarlet Monastery grounds", "placement-129262.jpg", true, false)]
    [InlineData(1435, "Sunken Temple approach", "placement-362609.jpg", false, false)]
    [InlineData(1413, "Wailing Caverns approach", "placement-371662.jpg", true, false)]
    [InlineData(1444, "Dire Maul exterior", "terrain-2577.jpg", false, true)]
    [InlineData(1413, "Razorfen Downs approach", "terrain-1316.jpg", false, true)]
    [InlineData(1415, "Gilneas", "terrain-17065.jpg", false, true)]
    [InlineData(1415, "Gilneas City", "terrain-16757.jpg", false, true)]
    [InlineData(1413, "Razorfen Kraul approach", "placement-270107.jpg", false, false)]
    [InlineData(1445, "Onyxia's Lair approach", "placement-384954.jpg", false, false)]
    [InlineData(1432, "Dun Algaz tunnel", "placement-73025.jpg", false, false)]
    [InlineData(1437, "Dun Algaz", "terrain-836.jpg", false, true)]
    [InlineData(1437, "The Drunken Dwarf", "terrain-17738.jpg", false, true)]
    [InlineData(1444, "Ruins of Isildien · Vault temple", "placement-338524.jpg", false, false)]
    [InlineData(1418, "Badlands mountain crypt", "placement-183551.jpg", false, false)]
    [InlineData(1422, "Felstone Field farmhouse", "placement-127324.jpg", false, false)]
    [InlineData(1421, "Ambermill Town Hall", "placement-146160.jpg", false, false)]
    [InlineData(1423, "Light's Hope Chapel", "placement-200881.jpg", false, false)]
    [InlineData(1429, "Tower of Azora", "placement-71434.jpg", false, false)]
    [InlineData(1436, "Moonbrook house", "placement-35496.jpg", false, false)]
    [InlineData(1413, "Sludge Fen oil platform", "placement-252579.jpg", false, false)]
    [InlineData(1413, "Ratchet engineering building", "placement-274287.jpg", false, false)]
    [InlineData(1441, "Darkcloud Pinnacle hut", "placement-483488.jpg", false, false)]
    [InlineData(1446, "Lost Rigger Cove pirate building", "placement-386619.jpg", false, false)]
    [InlineData(1452, "Everlook alchemy shop", "placement-474621.jpg", false, false)]
    [InlineData(1431, "Darkshire Town Hall", "placement-71644.jpg", false, false)]
    [InlineData(1429, "Goldshire blacksmith", "placement-96048.jpg", false, false)]
    [InlineData(2548, "Elk's Horn Inn", "placement-67711310.jpg", false, false)]
    [InlineData(2548, "Rog'mar inn", "placement-67228847.jpg", false, false)]
    [InlineData(2548, "Powderfuse Port inn", "placement-69547103.jpg", false, false)]
    [InlineData(1411, "Razor Hill inn", "placement-359836.jpg", false, false)]
    [InlineData(1413, "Ratchet inn", "placement-359589.jpg", false, false)]
    [InlineData(1429, "Lion's Pride Inn · Above ground", "placement-71414-section-84158.jpg", true, false)]
    [InlineData(1429, "Lion's Pride Inn · Cellar", "placement-71414-section-84168.jpg", true, false)]
    [InlineData(1431, "Scarlet Raven Tavern · Above ground", "placement-28659-section-732.jpg", true, false)]
    [InlineData(1431, "Scarlet Raven Tavern · Cellar", "placement-28659-section-741.jpg", true, false)]
    [InlineData(1433, "Lakeshire Inn · Above ground", "placement-15123-section-2308.jpg", true, false)]
    [InlineData(1433, "Lakeshire Inn · Cellar", "placement-15123-section-2317.jpg", true, false)]
    [InlineData(1432, "Dun Algaz", "terrain-837.jpg", false, true)]
    [InlineData(1411, "Thunder Ridge", "terrain-369.jpg", false, true)]
    [InlineData(1434, "Mosh'Ogg Ogre Mound", "placement-60138.jpg", false, false)]
    [InlineData(1422, "Sorrow Hill crypt", "placement-129390.jpg", false, false)]
    [InlineData(1427, "Stonewrought Pass", "placement-163164.jpg", false, false)]
    [InlineData(1437, "Thelgen Rock", "placement-68442253.jpg", false, false)]
    [InlineData(1412, "Brambleblade Ravine cave", "placement-172402.jpg", false, false)]
    [InlineData(1417, "Stromgarde Keep crypt", "placement-223694.jpg", false, false)]
    [InlineData(1425, "Jintha'Alor tunnel", "placement-181145.jpg", false, false)]
    [InlineData(1432, "Mo'grosh Stronghold · Southeast cave", "placement-83293.jpg", false, false)]
    [InlineData(1432, "Mo'grosh Stronghold · Northwest cave", "placement-83294.jpg", false, false)]
    [InlineData(2548, "Forlorn Pit", "placement-68573427.jpg", false, false)]
    [InlineData(1443, "Shadowbreak Ravine tower", "placement-494529.jpg", false, false)]
    [InlineData(1437, "Thandol Span tower", "placement-172370.jpg", false, false)]
    [InlineData(1433, "Lakeshire Town Hall", "placement-15377.jpg", false, false)]
    [InlineData(1423, "The Marris Stead house", "placement-200775.jpg", false, false)]
    [InlineData(1432, "The Loch · Northern cottage cellar", "placement-67736833.jpg", false, false)]
    [InlineData(1432, "The Loch · Fishing cottage cellar", "placement-168038.jpg", false, false)]
    [InlineData(1437, "Dun Modr · House cellar", "placement-125892.jpg", false, false)]
    [InlineData(1423, "The Fungal Vale · Northeast ziggurat", "placement-198453.jpg", false, false)]
    [InlineData(1423, "The Fungal Vale · West ziggurat", "placement-199493.jpg", false, false)]
    [InlineData(1423, "The Fungal Vale · Southeast ziggurat", "placement-199494.jpg", false, false)]
    [InlineData(1441, "Scalding Ridge", "terrain-17052.jpg", false, true)]
    [InlineData(1441, "Scalding Ridge cave", "placement-70048946.jpg", false, false)]
    [InlineData(2548, "Farholde Keep", "terrain-16724.jpg", false, true)]
    [InlineData(2548, "Farholde Keep crypt", "placement-67711148.jpg", false, false)]
    [InlineData(1452, "Darkwhisper Gorge cave", "placement-359228.jpg", false, false)]
    [InlineData(1444, "Dire Maul · Lariss Pavilion approach", "placement-562271.jpg", false, false)]
    [InlineData(2548, "Sunnyglade crypt", "placement-70157761.jpg", false, false)]
    [InlineData(2548, "Sunnyglade underground passage", "placement-70145047.jpg", false, false)]
    [InlineData(1423, "New Avalon crypt", "placement-67550168.jpg", false, false)]
    [InlineData(1443, "Thunder Axe Fortress cave", "placement-483877.jpg", false, false)]
    [InlineData(1451, "Hive'Zora southern tunnels", "placement-335762.jpg", false, false)]
    [InlineData(1451, "Hive'Regal southern tunnels", "placement-334108.jpg", false, false)]
    [InlineData(1451, "Hive'Regal southwest tunnels", "placement-24646307.jpg", false, false)]
    [InlineData(1432, "Mo'grosh Stronghold", "placement-83292.jpg", false, false)]
    [InlineData(1442, "Malaka'jin", "placement-66604794.jpg", false, false)]
    [InlineData(1450, "Stormrage Barrow Dens", "placement-309455.jpg", false, false)]
    [InlineData(1441, "The Rustmaul Dig Site", "placement-24647172.jpg", false, false)]
    [InlineData(1447, "Blackmaw Hold entrance", "placement-70940557.jpg", false, false)]
    [InlineData(1426, "North Gate Pass", "placement-171979.jpg", false, false)]
    [InlineData(1426, "South Gate Pass", "placement-171978.jpg", false, false)]
    [InlineData(1435, "Misty Valley", "placement-60024.jpg", false, false)]
    [InlineData(1449, "Marshal's Refuge cave", "placement-69460565.jpg", false, false)]
    [InlineData(1450, "Stormrage Barrow Dens · Southern passage", "placement-309454.jpg", false, false)]
    [InlineData(1450, "Stormrage Barrow Dens · Northern passage", "placement-309456.jpg", false, false)]
    [InlineData(1424, "Azurelode Mine", "placement-209515.jpg", false, false)]
    [InlineData(1416, "Slaughter Hollow", "placement-197583.jpg", false, false)]
    [InlineData(1423, "Eastwall Gate tunnel", "placement-481867.jpg", false, false)]
    [InlineData(1423, "Scarlet Base Camp cave", "placement-67556289.jpg", false, false)]
    [InlineData(1422, "Scholomance entrance", "placement-392806.jpg", true, false)]
    [InlineData(1455, "Ironforge interior", "placement-7706.jpg", true, false)]
    [InlineData(1455, "Old Ironforge", "placement-7706-section-83348.jpg", true, false)]
    [InlineData(1453, "Champion's Hall", "placement-10047-section-84853.jpg", false, false)]
    [InlineData(1454, "Hall of Legends", "placement-165042-section-85060.jpg", false, false)]
    [InlineData(1458, "Undercity interior", "placement-239598.jpg", true, false)]
    [InlineData(1426, "Coldridge Valley cave", "placement-8515.jpg", false, false)]
    [InlineData(2548, "Bristle Hills cave", "placement-66782694.jpg", false, false)]
    [InlineData(1423, "New Avalon interior", "placement-67551018.jpg", false, false)]
    [InlineData(1451, "Hive'Ashi · Northern tunnels", "placement-681641.jpg", false, false)]
    [InlineData(1451, "Hive'Ashi · Eastern tunnels", "placement-322975.jpg", false, false)]
    [InlineData(1451, "Hive'Ashi · Southern tunnels", "placement-322979.jpg", false, false)]
    [InlineData(1451, "Hive'Regal tunnels", "placement-334110.jpg", false, false)]
    [InlineData(1451, "Hive'Zora tunnels", "placement-335495.jpg", false, false)]
    [InlineData(1452, "Starfall Village cave", "placement-559408.jpg", false, false)]
    [InlineData(1452, "The Barrow Deeps entrance", "placement-70062766.jpg", false, false)]
    [InlineData(2521, "Shriekling Den", "placement-65486678.jpg", false, false)]
    [InlineData(2521, "Nightclaw Cavern", "placement-65890340.jpg", false, false)]
    [InlineData(2521, "Bandit Hideout", "placement-65973408.jpg", false, false)]
    [InlineData(2521, "Thendal Cave", "placement-65486681.jpg", false, false)]
    [InlineData(2521, "Shrine of Akir · Interior", "placement-65420576.jpg", false, false)]
    [InlineData(2548, "Farholde Iron Mine", "placement-70604235.jpg", false, false)]
    [InlineData(2521, "Shen'dar Highlands · Southern cave", "placement-70932395.jpg", false, false)]
    [InlineData(1427, "Blackchar Cave", "placement-213871.jpg", false, false)]
    [InlineData(1417, "Faldir's Cove · Small cave", "placement-228054.jpg", false, false)]
    [InlineData(1426, "Gol'Bolar Quarry Mine", "placement-350748.jpg", false, false)]
    [InlineData(1416, "Ravenholdt Manor tunnel", "placement-354085.jpg", false, false)]
    [InlineData(1417, "Hammerfall tunnel", "placement-600550.jpg", false, false)]
    [InlineData(1417, "Refuge Pointe tunnel", "placement-600565.jpg", false, false)]
    [InlineData(2548, "Krol'dok Stronghold entrance cave", "placement-70157956.jpg", false, false)]
    [InlineData(1440, "Demon Fall Ridge cave", "placement-281496.jpg", false, false)]
    [InlineData(1447, "Bay of Storms cave", "placement-289178.jpg", false, false)]
    [InlineData(2482, "Deadwood Den", "placement-68121825.jpg", false, false)]
    [InlineData(1449, "The Shaper's Terrace · Outdoor cave", "placement-69460919.jpg", false, false)]
    [InlineData(1452, "Owl Wing Thicket · North cave", "placement-350085.jpg", false, false)]
    [InlineData(1452, "Owl Wing Thicket · Northeast cave", "placement-350089.jpg", false, false)]
    [InlineData(1452, "Owl Wing Thicket · West cave", "placement-350091.jpg", false, false)]
    [InlineData(1452, "Owl Wing Thicket · East cave", "placement-350092.jpg", false, false)]
    [InlineData(1452, "Owl Wing Thicket · South cave", "placement-350099.jpg", false, false)]
    [InlineData(1413, "Thorn Hill cave", "placement-70379870.jpg", false, false)]
    [InlineData(2548, "Bolder'ok cave", "placement-69361585.jpg", false, false)]
    [InlineData(1413, "Bael Modan cave", "placement-253879.jpg", false, false)]
    [InlineData(1445, "Brackenwall Village cave", "placement-299348.jpg", false, false)]
    [InlineData(1426, "Chill Breeze Valley · Northwest cave", "placement-51586.jpg", false, false)]
    [InlineData(1432, "Grizzlepaw Ridge cave", "placement-53026.jpg", false, false)]
    [InlineData(1426, "Iceflow Lake cave", "placement-53274.jpg", false, false)]
    [InlineData(1426, "Shimmer Ridge cave", "placement-66629.jpg", false, false)]
    [InlineData(1427, "The Cauldron cave", "placement-394303.jpg", false, false)]
    [InlineData(2548, "Bristle Hills cave · North", "placement-66782607.jpg", false, false)]
    [InlineData(2548, "Bristle Hills cave · Southwest", "placement-66782752.jpg", false, false)]
    [InlineData(1433, "Galardell Valley cave", "placement-66784064.jpg", false, false)]
    [InlineData(2548, "Bristle Hills cave · Central", "placement-66784274.jpg", false, false)]
    [InlineData(1446, "Zul'Farrak · Outdoor cave", "placement-495818.jpg", false, false)]
    [InlineData(1451, "Hive'Regal · Small cave", "placement-607503.jpg", false, false)]
    [InlineData(1433, "Render's Valley cave", "placement-72862.jpg", false, false)]
    [InlineData(1426, "Amberstill Ranch cave", "placement-119399.jpg", false, false)]
    [InlineData(1426, "Chill Breeze Valley cave", "placement-51584.jpg", false, false)]
    [InlineData(1438, "Lake Al'Ameth cave", "placement-146172.jpg", false, false)]
    [InlineData(1452, "Winterfall Village cave", "placement-349029.jpg", false, false)]
    [InlineData(2482, "Barkskin Burrow", "placement-65876790.jpg", false, false)]
    [InlineData(1439, "Cliffspring Falls cave", "placement-462620.jpg", false, false)]
    [InlineData(1440, "Thistlefur Hold", "placement-494932.jpg", false, false)]
    [InlineData(2482, "Hermit's Abode", "placement-68204033.jpg", false, false)]
    [InlineData(1422, "Hearthglen mine", "placement-153834.jpg", false, false)]
    [InlineData(1437, "Whelgar's Excavation Site cave", "placement-68442679.jpg", false, false)]
    [InlineData(1435, "Itharius's Cave", "placement-560834.jpg", false, false)]
    [InlineData(1412, "Gloomrise cave", "placement-69281620.jpg", false, false)]
    [InlineData(1432, "North Gate Pass", "terrain-838.jpg", false, true)]
    [InlineData(1432, "South Gate Pass", "terrain-839.jpg", false, true)]
    [InlineData(1431, "Beggar's Haunt", "terrain-576.jpg", false, true)]
    [InlineData(1431, "Manor Mistmantle", "terrain-1098.jpg", false, true)]
    [InlineData(1431, "Forlorn Rowe", "terrain-243.jpg", false, true)]
    [InlineData(1453, "Stormwind Keep", "placement-10047-section-84750.jpg", false, false)]
    [InlineData(1453, "Cathedral of Light", "placement-10047-section-84682.jpg", true, false)]
    [InlineData(1453, "Dwarven District", "placement-10047-section-84609.jpg", false, false)]
    [InlineData(1453, "Mage Quarter", "placement-10047-section-84591.jpg", true, false)]
    [InlineData(1454, "Cleft of Shadow", "placement-165042-section-84999.jpg", false, false)]
    [InlineData(1454, "The Drag", "placement-165042-section-84936.jpg", false, false)]
    [InlineData(1454, "Valley of Wisdom", "placement-165042-section-84966.jpg", false, false)]
    [InlineData(1457, "Tradesmen's Terrace", "placement-352798-section-562.jpg", false, false)]
    [InlineData(1457, "Temple of the Moon", "placement-352798-section-632.jpg", false, false)]
    [InlineData(1457, "The Temple Gardens", "placement-352798-section-508.jpg", false, false)]
    [InlineData(1457, "Craftsmen's Terrace", "placement-352798-section-520.jpg", false, false)]
    [InlineData(1457, "Cenarion Enclave", "placement-352798-section-7696.jpg", false, false)]
    [InlineData(1457, "Warrior's Terrace", "terrain-1660.jpg", false, true)]
    [InlineData(1456, "Elder Rise", "terrain-1639.jpg", false, true)]
    [InlineData(1456, "Spirit Rise", "terrain-1640.jpg", false, true)]
    [InlineData(1456, "Hunter Rise", "terrain-1641.jpg", false, true)]
    [InlineData(1440, "The Talondeep Path", "placement-300408.jpg", false, false)]
    [InlineData(1442, "The Talondeep Path", "placement-300408.jpg", false, false)]
    [InlineData(1423, "Terrorweb Tunnel", "placement-392956.jpg", false, false)]
    [InlineData(1434, "Spirit Den cave", "placement-119912.jpg", false, false)]
    [InlineData(1417, "Faldir's Cove passage", "placement-227011.jpg", false, false)]
    [InlineData(1434, "Ruins of Zul'Mamwe cave", "placement-117280.jpg", false, false)]
    [InlineData(1417, "Boulderfist Outpost cave", "placement-194844.jpg", false, false)]
    [InlineData(1444, "Ruins of Isildien · Gordunni cave", "placement-338567.jpg", false, false)]
    [InlineData(2548, "Sunnyglade underground halls", "placement-66781436.jpg", false, false)]
    [InlineData(1441, "The Hidden Wash", "placement-70492180.jpg", false, false)]
    [InlineData(1444, "The Hidden Wash", "placement-70492180.jpg", false, false)]
    [InlineData(1437, "Dun Algaz · Lower passage", "placement-68443158.jpg", false, false)]
    [InlineData(1437, "Dun Algaz · Middle passage", "placement-68441769.jpg", false, false)]
    [InlineData(1429, "Northshire Abbey · Main hall and wings", "placement-10286.jpg", false, false)]
    [InlineData(1429, "Northshire Abbey · Tower rooms", "placement-10286-section-81413.jpg", true, false)]
    [InlineData(1434, "The Old Port Authority", "placement-118213.jpg", false, false)]
    [InlineData(1434, "The Salty Sailor Tavern", "placement-118213-section-83910.jpg", true, false)]
    [InlineData(2548, "Farholde Keep · Oratory and library", "placement-67711142.jpg", true, false)]
    [InlineData(2548, "Farholde Blacksmith", "placement-68186977.jpg", false, false)]
    [InlineData(2521, "Falaath Village · Northern inn · Ground floor", "placement-65475317-floor-1.jpg", false, false, true)]
    [InlineData(2521, "Falaath Village · Northern inn · Upper floor", "placement-65475317-floor-2.jpg", false, false, true)]
    [InlineData(2521, "Falaath Village · Riverside hall · Main floor", "placement-65638215-floor-1.jpg", false, false, true)]
    [InlineData(2521, "West Pylon Watchtower · Ground floor", "placement-65794198-floor-1.jpg", false, false, true)]
    [InlineData(2521, "West Pylon Watchtower · Spiral stairs", "placement-65794198-floor-2.jpg", false, false, true)]
    [InlineData(2521, "West Pylon Watchtower · Upper platform", "placement-65794198-floor-3.jpg", false, false, true)]
    [InlineData(2521, "East Pylon Watchtower · Ground floor", "placement-65794208-floor-1.jpg", false, false, true)]
    [InlineData(2521, "Gustberry Lowlands villa · Main floor", "placement-65794201-floor-1.jpg", false, false, true)]
    [InlineData(2521, "Valanaar · Council tree · Lower rooms", "placement-66141812-floor-1.jpg", false, false, true)]
    [InlineData(2521, "Valanaar · Council tree · Upper chamber", "placement-66141812-floor-2.jpg", false, false, true)]
    [InlineData(2521, "Shen'dar Village quest hall · Main floor", "placement-65861728-floor-1.jpg", false, false, true)]
    [InlineData(2521, "Shen'dar Highlands secluded house · Ground floor", "placement-66629247-floor-1.jpg", false, false, true)]
    [InlineData(2548, "Farholde Keep · Chapel", "placement-67711075-floor-1.jpg", false, false, true)]
    [InlineData(2548, "Farholde Keep · Infirmary", "placement-67711047-floor-1.jpg", false, false, true)]
    [InlineData(2548, "Powderfuse Port · Mining trainer's workshop", "placement-69547476-floor-1.jpg", false, false, true)]
    [InlineData(2548, "Farholde Keep · Command rooms · Lower hall", "placement-70145046-floor-1.jpg", false, false, true)]
    [InlineData(2548, "Farholde Keep · Command rooms · Upper hall", "placement-70145046-floor-2.jpg", false, false, true)]
    [InlineData(2548, "Twilight's Shroud · Overlord Kilgar's hall", "placement-68528002-floor-1.jpg", false, false, true)]
    [InlineData(2548, "Eastwind Shore · Eastsea ship deck", "placement-66894552-floor-1.jpg", false, false, true)]
    [InlineData(2652, "Shen'dralas temple", "placement-65878977.jpg", false, false)]
    [InlineData(2652, "Shen'dralas temple · Ground floor", "placement-65878977-floor-1.jpg", false, false, true)]
    [InlineData(2652, "Shen'dralas temple · Upper floor", "placement-65878977-floor-2.jpg", false, false, true)]
    [InlineData(2521, "Thendal Village · Greatfather tree · Ground floor", "placement-65890274-section-82243.jpg", false, false)]
    [InlineData(2521, "Thendal Village · Greatfather tree · Upper floor", "placement-65890274-section-82244.jpg", false, false)]
    [InlineData(2521, "Valanaar · Inn · Ground floor", "placement-65746009-floor-1.jpg", false, false, true)]
    [InlineData(2521, "Valanaar · Inn · Upper floor", "placement-65746009-floor-2.jpg", false, false, true)]
    [InlineData(2521, "Shen'dar Village · Calmbreeze Inn · Ground floor", "placement-65861710-floor-1.jpg", false, false, true)]
    [InlineData(2521, "Shen'dar Village · Calmbreeze Inn · Upper floor", "placement-65861710-floor-2.jpg", false, false, true)]
    [InlineData(2482, "The Barrow Deeps entrance", "placement-68223216.jpg", false, false)]
    [InlineData(1412, "Seer Wiserunner's cave", "placement-175997.jpg", false, false)]
    [InlineData(1426, "The Mountain Den · Outer chamber", "placement-568885.jpg", false, false)]
    [InlineData(1451, "Twilight's Run · Cave interior", "placement-604994.jpg", false, false)]
    [InlineData(1430, "The Master's Cellar · Western wing", "placement-570878.jpg", false, false)]
    [InlineData(1430, "The Master's Cellar · Eastern wing", "placement-566705.jpg", false, false)]
    [InlineData(1436, "The Deadmines · Exit tunnel", "placement-76922.jpg", true, false)]
    [InlineData(1432, "Stonesplinter Valley · Upper tunnel", "placement-566969.jpg", false, false, true)]
    [InlineData(1444, "The Writhing Deep · Eastern hive", "placement-337630.jpg", false, false, true)]
    [InlineData(1423, "Stratholme · Main gate", "terrain-2279.jpg", false, true)]
    [InlineData(1423, "Stratholme · Service gate", "terrain-2625.jpg", false, true)]
    [InlineData(1427, "Blackrock Mountain · Floor 1", "placement-373730-floor-1.jpg", true, false)]
    [InlineData(1427, "Blackrock Mountain · Floor 2", "placement-373730-floor-2.jpg", true, false)]
    [InlineData(1427, "Blackrock Mountain · Floor 3", "placement-373730-floor-3.jpg", false, false)]
    [InlineData(1427, "Blackrock Mountain · Floor 4", "placement-373730-floor-4.jpg", false, false)]
    [InlineData(1428, "Blackrock Mountain · Floor 1", "placement-373730-floor-1.jpg", true, false)]
    [InlineData(1428, "Blackrock Mountain · Floor 2", "placement-373730-floor-2.jpg", true, false)]
    [InlineData(1428, "Blackrock Mountain · Floor 3", "placement-373730-floor-3.jpg", false, false)]
    [InlineData(1428, "Blackrock Mountain · Floor 4", "placement-373730-floor-4.jpg", false, false)]
    [InlineData(1444, "Dire Maul · Courtyard and passages", "terrain-3217.jpg", false, true)]
    [InlineData(1451, "Hive'Zora · Southeastern tunnels", "placement-24646128.jpg", false, false)]
    [InlineData(2548, "Bristle Hills · Snargl's cave", "placement-66786223.jpg", false, false)]
    [InlineData(2548, "Sootfur's den", "placement-67833067.jpg", false, false)]
    [InlineData(2482, "Dae'gun · Bunker", "placement-65735051.jpg", false, false)]
    [InlineData(1428, "Executor Asharell's cave", "placement-69515311.jpg", false, false)]
    [InlineData(1437, "Saegrund waterfall cave", "placement-67736841.jpg", false, false, true)]
    [InlineData(1444, "Gordunni Outpost · Ohk'zi's cave", "placement-291496.jpg", false, false, true)]
    [InlineData(1447, "Forlorn Ridge · Kajind's cave", "placement-568081.jpg", false, false, true)]
    [InlineData(2548, "Twilight's Shroud · Eastern burrow", "placement-68581178.jpg", false, false)]
    [InlineData(2548, "Rog'mar · Neza's burrow", "placement-67228622.jpg", false, false)]
    [InlineData(1452, "Darkwhisper Gorge · Tunnel overview", "terrain-2256.jpg", false, true)]
    [InlineData(1446, "Caverns of Time · Approach", "terrain-2300.jpg", false, true)]
    [InlineData(1446, "Gates of Uldum", "terrain-989.jpg", false, true)]
    [InlineData(1446, "Steamwheedle Port · Dock", "terrain-977.jpg", false, true)]
    [InlineData(2548, "Powderfuse Port · Dock", "terrain-16727.jpg", false, true)]
    [InlineData(1418, "Uldaman · Main entrance approach", "terrain-1897.jpg", false, true)]
    [InlineData(1418, "Uldaman · Back entrance approach", "terrain-1898.jpg", false, true)]
    [InlineData(1419, "The Tainted Scar", "terrain-15531.jpg", false, true)]
    [InlineData(1447, "Storm Cliffs", "terrain-15532.jpg", false, true)]
    [InlineData(1451, "The Crystal Vale", "terrain-15825.jpg", false, true)]
    [InlineData(2482, "Archimonde's Fall", "terrain-16870.jpg", false, true)]
    [InlineData(1432, "Stonewrought Dam", "terrain-146.jpg", false, true)]
    [InlineData(1421, "Shadowfang Keep · Exterior", "terrain-236.jpg", false, true)]
    [InlineData(1417, "Thandol Span", "terrain-880.jpg", false, true)]
    [InlineData(1437, "Thandol Span", "terrain-881.jpg", false, true)]
    [InlineData(1437, "Whelgar's Excavation Site · Surface", "terrain-118.jpg", false, true)]
    [InlineData(1437, "Dun Modr", "terrain-205.jpg", false, true)]
    [InlineData(1437, "The Lost Fleet", "terrain-1039.jpg", false, true)]
    [InlineData(1437, "Dragonmaw Retreat", "terrain-17716.jpg", false, true)]
    [InlineData(1424, "Thoradin's Wall", "terrain-1057.jpg", false, true)]
    [InlineData(1424, "Southshore", "terrain-271.jpg", false, true)]
    [InlineData(1424, "Durnholde Keep", "terrain-275.jpg", false, true)]
    [InlineData(1424, "Dun Garok · Surface", "terrain-290.jpg", false, true)]
    [InlineData(1424, "Eastern Strand", "terrain-294.jpg", false, true)]
    [InlineData(1426, "Anvilmar", "placement-158740.jpg", false, false)]
    [InlineData(1426, "Kharanos", "terrain-131.jpg", false, true)]
    [InlineData(1426, "Gnomeregan · Surface", "terrain-133.jpg", false, true)]
    [InlineData(1426, "North Gate Pass · Surface", "terrain-807.jpg", false, true)]
    [InlineData(1432, "Thelsamar", "terrain-144.jpg", false, true)]
    [InlineData(1432, "Silver Stream Mine · Surface", "terrain-149.jpg", false, true)]
    [InlineData(1432, "The Loch", "terrain-556.jpg", false, true)]
    [InlineData(1429, "Goldshire · Surface", "terrain-87.jpg", false, true)]
    [InlineData(1429, "Fargodeep Mine · Surface", "terrain-57.jpg", false, true)]
    [InlineData(1429, "Northshire Valley", "terrain-9.jpg", false, true)]
    [InlineData(1436, "Longshore", "terrain-2.jpg", false, true)]
    [InlineData(1436, "Sentinel Hill", "terrain-108.jpg", false, true)]
    [InlineData(1436, "Westfall Lighthouse", "terrain-115.jpg", false, true)]
    [InlineData(1453, "Stormwind Harbor", "terrain-17203.jpg", false, true)]
    [InlineData(1411, "Echo Isles", "terrain-368.jpg", false, true)]
    [InlineData(1440, "Astranaar", "terrain-415.jpg", false, true)]
    [InlineData(1440, "The Talondeep Path · Surface", "terrain-1276.jpg", false, true)]
    [InlineData(1440, "Nightsong Woods", "terrain-2457.jpg", false, true)]
    [InlineData(1411, "Razor Hill", "terrain-362.jpg", false, true)]
    [InlineData(1411, "Skull Rock · Surface", "terrain-817.jpg", false, true)]
    [InlineData(1411, "Tiragarde Keep · Surface", "terrain-372.jpg", false, true)]
    [InlineData(1447, "The Ruined Reaches", "terrain-1256.jpg", false, true)]
    [InlineData(2521, "Valanaar Skydocks", "terrain-16628.jpg", false, true)]
    [InlineData(2521, "Shen'dar Highlands", "terrain-16623.jpg", false, true)]
    [InlineData(2521, "Windsong Standing Stones", "terrain-17676.jpg", false, true)]
    [InlineData(2548, "Sunnyglade · Surface", "terrain-16723.jpg", false, true)]
    [InlineData(2548, "Eastwind Shore · Surface", "terrain-16728.jpg", false, true)]
    [InlineData(2548, "Krol'dok Stronghold · Surface", "terrain-17780.jpg", false, true)]
    [InlineData(1420, "Bandarion Keep · Surface", "terrain-16602.jpg", false, true)]
    [InlineData(1420, "Bandarion Keep · Lower rooms", "placement-65678505-section-2350.jpg", false, false)]
    [InlineData(1420, "Bandarion Keep · Upper rooms", "placement-65678505-section-2339.jpg", false, false)]
    [InlineData(1420, "Ruins of Lordaeron · Surface", "terrain-153.jpg", false, true)]
    [InlineData(1421, "The Greymane Wall", "terrain-230.jpg", false, true)]
    [InlineData(1421, "North Tide's Run", "terrain-305.jpg", false, true)]
    [InlineData(1421, "The Sepulcher · Surface", "terrain-228.jpg", false, true)]
    [InlineData(1412, "Red Rocks · Cave", "placement-310631.jpg", false, false)]
    [InlineData(1423, "Plaguewood · Tunnel", "placement-463649.jpg", false, false, true)]
    [InlineData(1428, "Draco'dar · North cave", "placement-66253.jpg", false, false)]
    [InlineData(1432, "The Farstrider Lodge · Cave", "placement-83004.jpg", false, false)]
    [InlineData(1442, "Mirkfallon Lake · Mine", "placement-70612836.jpg", false, false)]
    [InlineData(1438, "Rut'theran Village", "terrain-702.jpg", false, true)]
    [InlineData(1439, "Mist's Edge", "terrain-452.jpg", false, true)]
    [InlineData(1439, "Auberdine", "terrain-442.jpg", false, true)]
    [InlineData(1439, "Moonkin Caves · Northwest", "placement-462303.jpg", false, false)]
    [InlineData(1439, "Moonkin Caves · Southeast", "placement-462414.jpg", false, false)]
    [InlineData(1413, "The Crossroads", "terrain-380.jpg", false, true)]
    [InlineData(1413, "Southfury River", "terrain-815.jpg", false, true)]
    [InlineData(1434, "Yojamba Isle", "terrain-3357.jpg", false, true)]
    [InlineData(1434, "Jaguero Isle", "terrain-297.jpg", false, true)]
    [InlineData(1413, "Mor'shan Base Camp · Warsong Gulch entrance", "placement-593278.jpg", false, false)]
    [InlineData(1440, "Silverwing Grove · Warsong Gulch entrance", "placement-592624.jpg", false, false, true)]
    [InlineData(1417, "Thoradin's Wall", "terrain-1857.jpg", false, true)]
    [InlineData(1428, "Morgan's Vigil", "terrain-2418.jpg", false, true)]
    [InlineData(1416, "Dalaran Merchant's Bank", "placement-65105198-section-78387.jpg", false, false)]
    [InlineData(1416, "Dalaran · The Violet Gate", "placement-65105198-section-78386.jpg", false, false)]
    [InlineData(1416, "Dalaran · The Sky Enclave", "placement-65105198-section-83358.jpg", true, false)]
    [InlineData(1416, "Dalaran · The Violet Citadel", "placement-65105198-section-78405.jpg", true, false)]
    public void ForeverSupplementalArtworkUsesTheExactSurfaceMap(
        int parentId, string name, string entry, bool fragment, bool terrain, bool modelLocal = false)
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var maps = MapCatalog.For(state);
        var parent = Assert.Single(maps, map => map.Id == parentId);
        var chart = Assert.Single(ForeverCaveArtwork.Find(state, parent), view =>
            view.Resource == GameFiles.ForeverApproachArchive && view.Name == name);
        Assert.Equal(entry, chart.ArchiveName);
        Assert.Equal(fragment, chart.Fragment);
        Assert.Equal(terrain, chart.TerrainMinimap);
        Assert.Equal(modelLocal, chart.ModelLocal);
        using var image = ForeverCaveArtwork.Open(state, parent, chart);
        Assert.NotNull(image);
        Assert.Equal(new Size(1002, 668), image.Size);
        var otherParent = maps.First(map => map.Id != parentId && map.Instance is null);
        Assert.Null(ForeverCaveArtwork.Open(state, otherParent, chart));
        var dungeon = maps.FirstOrDefault(map => map.Instance is { Kind: "Dungeon" } && map.Instance.ParentMapId == parentId)
            ?? maps.First(map => map.Instance?.Kind == "Dungeon");
        Assert.Null(ForeverCaveArtwork.Open(state, dungeon, chart));
        Assert.Null(ForeverCaveArtwork.Open(RetailTests.State(), parent, chart));
        state.Sections["client"].Data!["build"] = "71618";
        Assert.Null(ForeverCaveArtwork.Open(state, parent, chart));
    }

    [Fact]
    public void ForeverIronforgeInteriorIncludesTheRegisteredRoomTile()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var map = Assert.Single(MapCatalog.For(state), map => map.Id == 1455);
        var chart = Assert.Single(ForeverCaveArtwork.Find(state, map), view => view.Name == "Ironforge interior");
        using var image = ForeverCaveArtwork.Open(state, map, chart);
        Assert.NotNull(image);
        Assert.InRange(image.GetPixel(631, 527).R, 100, 120);
    }

    [Theory]
    [InlineData(2970, 1434, 17046, "Atal'Byzal", true, false)]
    [InlineData(2970, 1434, 17037, "Sunken Hollow", true, false)]
    [InlineData(2974, 1447, 17311, "Blackmaw Grove cave", true, false)]
    [InlineData(2959, 1416, 16560, "The Underbelly", false, true, true)]
    [InlineData(3001, 1449, 16985, "Regrowth Vestibule", false, true)]
    [InlineData(3039, 2548, 16842, "Stronghold overview · Open interiors", false, false)]
    [InlineData(3039, 2548, 16842, "Overlord Mugg's hall", false, false)]
    public void ForeverDungeonInteriorArtworkUsesTheExactInstance(
        int gameMapId, int areaMapId, int areaId, string name, bool modelLocal, bool fragment, bool outdoor = false)
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var maps = MapCatalog.For(state);
        var floor = maps.First(map => map.Instance?.GameMapId == gameMapId);
        var zone = Assert.Single(maps, map => map.Id == areaMapId);
        var otherDungeon = maps.First(map => map.Instance is { Kind: "Dungeon" } other && other.GameMapId != gameMapId);
        var chart = Assert.Single(ForeverCaveArtwork.Find(state, floor), chart => chart.Name == name && chart.IsDungeonInterior);
        Assert.Equal(areaId, chart.AreaId);
        Assert.Equal(modelLocal, chart.ModelLocal);
        Assert.Equal(fragment, chart.Fragment);
        using var image = ForeverCaveArtwork.Open(state, floor, chart);
        Assert.NotNull(image);
        Assert.Equal(new Size(1002, 668), image.Size);
        using var outdoorImage = ForeverCaveArtwork.Open(state, zone, chart);
        if (outdoor)
            Assert.Equal(image.Size, Assert.IsType<Bitmap>(outdoorImage).Size);
        else
            Assert.Null(outdoorImage);
        Assert.Null(ForeverCaveArtwork.Open(state, otherDungeon, chart));
        foreach (var otherFloor in maps.Where(map => map.Instance?.GameMapId == gameMapId &&
                     chart.InstanceFloor > 0 && map.Instance.Floor != chart.InstanceFloor))
            Assert.Null(ForeverCaveArtwork.Open(state, otherFloor, chart));
        Assert.Empty(ForeverCaveArtwork.Find(RetailTests.State(), floor));

        state.Sections["client"].Data!["build"] = "71618";
        Assert.Null(ForeverCaveArtwork.Open(state, floor, chart));
        state.Sections["client"].Data!["build"] = "71619";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Null(ForeverCaveArtwork.Open(state, floor, chart));
    }

    [Fact]
    public void ForeverUnderbellyArtworkShowsTheOriginalFloorInTheWhiteGaps()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var floor = MapCatalog.For(state).First(map => map.Instance?.GameMapId == 2959);
        var chart = Assert.Single(ForeverCaveArtwork.Find(state, floor), chart => chart.Name == "The Underbelly");
        using var image = Assert.IsType<Bitmap>(ForeverCaveArtwork.Open(state, floor, chart));

        foreach (var point in new[] { new Point(414, 420), new Point(400, 434), new Point(555, 334) })
        {
            var sample = image.GetPixel(point.X, point.Y);
            Assert.InRange(sample.G, 30, 95);
        }
        var sewerEnd = image.GetPixel(111, 86);
        Assert.InRange(sewerEnd.R, 45, 80);
    }

    [Theory]
    [InlineData(69459371, "The Hidden Wash", false)]
    [InlineData(66215741, "Roguefeather Den", false)]
    [InlineData(66215725, "Fungal Rock", false)]
    [InlineData(69459489, "Maker's Perch · Tribunal of Ages", true)]
    [InlineData(69459363, "Terrace Overlook", true)]
    [InlineData(67635162, "Hall of Repose", true)]
    public void ForeverTerraceRoomArtworkUsesTheExactPlacementAndFloor(long placementId, string name, bool fragment)
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var maps = MapCatalog.For(state);
        var main = Assert.Single(maps, map => map.Id == 1371134617);
        var prismatic = Assert.Single(maps, map => map.Id == 1234471518);
        var chart = Assert.Single(ForeverCaveArtwork.Find(state, main), view => view.PlacementId == placementId);
        Assert.Equal(name, chart.Name);
        Assert.Equal(fragment, chart.Fragment);
        Assert.Equal($"instance-room-3001-{placementId}.jpg", chart.ArchiveName);
        using var bitmap = Assert.IsType<Bitmap>(ForeverCaveArtwork.Open(state, main, chart));
        Assert.Equal(new Size(1002, 668), bitmap.Size);
        Assert.Null(ForeverCaveArtwork.Open(state, prismatic, chart));
        Assert.Null(ForeverCaveArtwork.Open(RetailTests.State(), main, chart));
    }

    [Fact]
    public void ForeverBlackmawInteriorViewsRemainOnTheirOwnFloors()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var maps = MapCatalog.For(state);
        var floors = maps.Where(map => map.Instance?.GameMapId == 2974).OrderBy(map => map.Instance!.Floor).ToArray();
        Assert.Equal(6, floors.Length);
        string[] names = ["Festering Grotto", "Great Cave entrance", "Great Cave lower paths",
            "Great Cave central chamber", "Below the pool"];
        var surface = floors[0];
        Assert.DoesNotContain(ForeverCaveArtwork.Find(state, surface),
            chart => chart.InstanceFloor > 0 && !chart.ClientFloorArtwork);
        foreach (var floor in floors.Skip(1))
        {
            var number = floor.Instance!.Floor;
            var choices = ForeverCaveArtwork.Find(state, floor);
            Assert.Contains(choices, chart => chart.Name == "Blackmaw Grove cave" && chart.InstanceFloor == 0);
            var view = Assert.Single(choices, chart => chart.InstanceFloor > 0 && !chart.ClientFloorArtwork);
            Assert.Equal(number, view.InstanceFloor);
            Assert.Equal(names[number - 2], view.Name);
            Assert.True(view.ModelLocal);
            Assert.Equal(number == 2, view.Fragment);
            using var picture = ForeverCaveArtwork.Open(state, floor, view);
            Assert.NotNull(picture);
            Assert.Equal(new Size(1002, 668), picture.Size);
            foreach (var other in floors.Where(other => other.Id != floor.Id))
                Assert.Null(ForeverCaveArtwork.Open(state, other, view));
            Assert.Empty(ForeverCaveArtwork.Find(RetailTests.State(), floor));
        }

        state.Sections["client"].Data!["build"] = "71618";
        Assert.Empty(ForeverCaveArtwork.Find(state, floors[1]));
        state.Sections["client"].Data!["build"] = "71619";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Empty(ForeverCaveArtwork.Find(state, floors[1]));
    }

    [Theory]
    [InlineData(3065, 2)]
    [InlineData(289, 4)]
    [InlineData(230, 2)]
    [InlineData(429, 6)]
    public void ForeverPlacedDungeonSectionsStayOnTheExactAtlasMaps(int gameMapId, int sectionCount)
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var maps = MapCatalog.For(state);
        var floors = maps.Where(map => map.Instance?.GameMapId == gameMapId).ToArray();
        var sections = floors.SelectMany(map => ForeverCaveArtwork.Find(state, map)
            .Where(chart => chart.SourceFloor > 0).Select(chart => (Map: map, Chart: chart))).ToArray();
        Assert.Equal(sectionCount, sections.Length);
        Assert.Equal(Enumerable.Range(1, sectionCount), sections.Select(entry => entry.Chart.SourceFloor).Order());
        foreach (var (map, chart) in sections)
        {
            Assert.Equal(map.Id, chart.InstanceMapId);
            Assert.Equal(map.Instance!.Floor, chart.InstanceFloor);
            Assert.True(chart.ModelLocal);
            Assert.False(chart.Fragment);
            using var picture = ForeverCaveArtwork.Open(state, map, chart);
            Assert.NotNull(picture);
            Assert.Equal(new Size(1002, 668), picture.Size);
            foreach (var other in floors.Where(other => other.Id != map.Id))
                Assert.Null(ForeverCaveArtwork.Open(state, other, chart));
            Assert.Empty(ForeverCaveArtwork.Find(RetailTests.State(), map));
        }

        if (gameMapId == 429)
        {
            Assert.Equal("dire-maul-north", sections.Single(entry => entry.Chart.SourceFloor == 1).Map.Instance!.Slug);
            Assert.All(sections.Where(entry => entry.Chart.SourceFloor is >= 2 and <= 4),
                entry => Assert.Equal("dire-maul-west", entry.Map.Instance!.Slug));
            Assert.All(sections.Where(entry => entry.Chart.SourceFloor >= 5),
                entry => Assert.Equal("dire-maul-east", entry.Map.Instance!.Slug));
        }

        state.Sections["client"].Data!["build"] = "71618";
        Assert.Null(ForeverCaveArtwork.Open(state, sections[0].Map, sections[0].Chart));
        state.Sections["client"].Data!["build"] = "71619";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Null(ForeverCaveArtwork.Open(state, sections[0].Map, sections[0].Chart));
    }

    [Theory]
    [InlineData(33, 5, new[] { 3 })]
    [InlineData(48, 2, new int[] { })]
    [InlineData(70, 2, new int[] { })]
    [InlineData(90, 3, new[] { 3 })]
    [InlineData(109, 3, new int[] { })]
    [InlineData(189, 3, new[] { 1, 4 })]
    [InlineData(349, 2, new int[] { })]
    public void ForeverExpandedDungeonSectionsUseTheReviewedAtlasMap(int gameMapId, int count, int[] fragmentSections)
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var maps = MapCatalog.For(state).Where(map => map.Instance?.GameMapId == gameMapId).ToArray();
        var views = maps.SelectMany(map => ForeverCaveArtwork.Find(state, map)
            .Where(chart => chart.Resource == GameFiles.ForeverDungeonSectionsArchive)
            .Select(chart => (Map: map, Chart: chart))).ToArray();
        Assert.Equal(count, views.Length);
        Assert.Equal(fragmentSections, views.Where(entry => entry.Chart.Fragment)
            .Select(entry => entry.Chart.SourceFloor).Order());
        foreach (var (map, view) in views)
        {
            Assert.Equal(map.Id, view.InstanceMapId);
            Assert.Equal(map.Instance!.Floor, view.InstanceFloor);
            Assert.True(view.ModelLocal);
            using var picture = ForeverCaveArtwork.Open(state, map, view);
            Assert.NotNull(picture);
            Assert.Equal(new Size(1002, 668), picture.Size);
            foreach (var other in maps.Where(other => other.Id != map.Id))
                Assert.Null(ForeverCaveArtwork.Open(state, other, view));
            Assert.Empty(ForeverCaveArtwork.Find(RetailTests.State(), map));
        }

        if (gameMapId == 33)
        {
            Assert.Equal(1, views.Single(entry => entry.Chart.Name == "Dining Hall and kitchen").Chart.InstanceFloor);
            Assert.Equal("The Wall Walk", views.Single(entry => entry.Chart.Name == "The Wall Walk").Map.Instance!.FloorName);
        }
        if (gameMapId == 90)
        {
            var lowerLabs = views.Single(entry => entry.Chart.Name == "Engineering Labs · Lower level");
            Assert.Equal(3, lowerLabs.Map.Instance!.Floor);
            Assert.Equal(4, lowerLabs.Chart.SourceFloor);
        }
        if (gameMapId == 189)
        {
            Assert.Equal("scarlet-monastery-armory", views.Single(entry => entry.Chart.Name == "Armory").Map.Instance!.Slug);
            Assert.DoesNotContain(views, entry => entry.Map.Instance!.Slug == "scarlet-monastery-library");
        }

        state.Sections["client"].Data!["build"] = "71618";
        Assert.Null(ForeverCaveArtwork.Open(state, views[0].Map, views[0].Chart));
    }

    [Fact]
    public void BlackrockSpireExposesOriginalArtworkOnlyForTheSelectedForeverFloor()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var maps = MapCatalog.For(state).Where(map => map.Instance?.GameMapId == 229).ToArray();
        var lower = maps.Where(map => map.Instance!.Slug == "blackrock-spire").ToArray();
        Assert.Equal(6, lower.Length);
        var stadium = Assert.Single(maps, map => map.Instance is { Slug: "upper-blackrock-spire", FloorName: "Blackrock Stadium" });
        MapDefinition[] illustrated = [.. lower, stadium];
        foreach (var map in maps.Except(illustrated))
            Assert.DoesNotContain(ForeverCaveArtwork.Find(state, map), chart => chart.ClientFloorArtwork);
        foreach (var map in illustrated)
        {
            var chart = Assert.Single(ForeverCaveArtwork.Find(state, map), view => view.ClientFloorArtwork);
            Assert.Equal(map.Id, chart.InstanceMapId);
            Assert.Equal(map.Instance!.FloorName, chart.Name);
            using var picture = Assert.IsType<Bitmap>(ForeverCaveArtwork.Open(state, map, chart));
            Assert.Equal(new Size(1002, 668), picture.Size);
            foreach (var other in maps.Where(item => item.Id != map.Id))
                Assert.Null(ForeverCaveArtwork.Open(state, other, chart));
            Assert.Null(ForeverCaveArtwork.Open(RetailTests.State(), map, chart));
        }

        state.Sections["client"].Data!["build"] = "71618";
        Assert.All(illustrated, map => Assert.DoesNotContain(ForeverCaveArtwork.Find(state, map), chart => chart.ClientFloorArtwork));
    }

    [Theory]
    [InlineData(2981, 4, 1, "Hyjal Summit", false)]
    [InlineData(2981, 4, 2, "The Undergrove", false)]
    [InlineData(2981, 4, 2, "Hyjal Caverns · Connecting passages", true)]
    [InlineData(2981, 4, 3, "Emerald Antechamber", true)]
    [InlineData(2981, 4, 3, "The Rootspire · Entrance and descent", true)]
    [InlineData(2981, 4, 4, "Dreambound Pinnacle", false)]
    [InlineData(3052, 3, 1, "The Barrow Deeps", false)]
    [InlineData(43, 1, 1, "Level 1", false)]
    [InlineData(2970, 2, 1, "Level 1", false)]
    [InlineData(3001, 2, 1, "Level 1", false)]
    [InlineData(209, 1, 1, "Level 1", false)]
    [InlineData(3039, 1, 1, "Level 1", false)]
    [InlineData(2974, 6, 1, "Level 1", false)]
    [InlineData(2974, 6, 2, "Level 2", false)]
    [InlineData(2994, 2, 1, "Level 1", false)]
    [InlineData(2994, 2, 2, "Level 2", false)]
    public void ForeverInstanceArtworkStaysOnItsFloor(int world, int floorCount, int floor, string name, bool fragment)
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var maps = MapCatalog.For(state).Where(map => map.Instance?.GameMapId == world).ToArray();
        Assert.Equal(floorCount, maps.Length);
        var map = Assert.Single(maps, candidate => candidate.Instance!.Floor == floor);
        var chart = Assert.Single(ForeverCaveArtwork.Find(state, map), view => view.Name == name);
        Assert.Equal(map.Id, chart.InstanceMapId);
        Assert.Equal(floor, chart.InstanceFloor);
        Assert.Equal(name, chart.Name);
        Assert.Equal(fragment, chart.Fragment);
        Assert.Equal(!fragment, chart.ClientFloorArtwork);
        using var picture = Assert.IsType<Bitmap>(ForeverCaveArtwork.Open(state, map, chart));
        Assert.Equal(new Size(1002, 668), picture.Size);

        foreach (var other in maps.Where(candidate => candidate.Id != map.Id))
            Assert.Null(ForeverCaveArtwork.Open(state, other, chart));
        Assert.Null(ForeverCaveArtwork.Open(state, chart.ParentMapId, chart));
        Assert.Null(ForeverCaveArtwork.Open(RetailTests.State(), map, chart));
        state.Sections["client"].Data!["build"] = "71618";
        Assert.Null(ForeverCaveArtwork.Open(state, map, chart));
    }

    [Theory]
    [InlineData(2959, 1416, "City of Dalaran")]
    [InlineData(2998, 1437, "Excavation Site: Wetlands")]
    [InlineData(2999, 1420, "Ruins of Lordaeron")]
    [InlineData(3065, 1455, "The Hall of Thanes")]
    public void ForeverDungeonTerrainKeepsTheOriginalInstanceAndFloorArtwork(int gameMapId, int zoneId, string name)
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var maps = MapCatalog.For(state);
        var floors = maps.Where(map => map.Instance?.GameMapId == gameMapId).ToArray();
        Assert.NotEmpty(floors);
        var zone = Assert.Single(maps, map => map.Id == zoneId);
        var otherDungeon = maps.First(map => map.Instance is { Kind: "Dungeon" } other && other.GameMapId != gameMapId);
        foreach (var floor in floors)
        {
            var chart = Assert.Single(ForeverCaveArtwork.Find(state, floor), chart => chart.TerrainMinimap);
            Assert.Equal(gameMapId, chart.InstanceGameMapId);
            Assert.Equal(zoneId, chart.ParentMapId);
            Assert.Equal(name, chart.Name);
            Assert.True(chart.TerrainMinimap);
            using var image = ForeverCaveArtwork.Open(state, floor, chart);
            using var original = MapCatalog.Image(floor);
            Assert.NotNull(image);
            Assert.NotNull(original);
            Assert.Equal(new Size(1002, 668), image.Size);
            Assert.Null(ForeverCaveArtwork.Open(state, zone, chart));
            Assert.Null(ForeverCaveArtwork.Open(state, otherDungeon, chart));
            Assert.Empty(ForeverCaveArtwork.Find(RetailTests.State(), floor));
        }

        state.Sections["client"].Data!["build"] = "71618";
        Assert.Empty(ForeverCaveArtwork.Find(state, floors[0]));
        state.Sections["client"].Data!["build"] = "71619";
        using var missing = new GameFilesTests.IsolatedCache(keepBaseline: true);
        Assert.Empty(ForeverCaveArtwork.Find(state, floors[0]));
    }

    [Fact]
    public void ForeverDalaranTerrainUsesTheOutdoorAlteracFrame()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var chart = Assert.Single(ForeverCaveArtwork.Find(state, 1416), chart => chart.TerrainMinimap && chart.AreaId == 279);
        Assert.Equal(279, chart.AreaId);
        Assert.Equal("Dalaran", chart.Name);
        Assert.False(chart.IsIllustration);
        Assert.False(chart.Fragment);
        using var image = ForeverCaveArtwork.Open(state, 1416, chart);
        Assert.NotNull(image);
        Assert.Null(ForeverCaveArtwork.Open(state, 1421, chart));
        Assert.Null(ForeverCaveArtwork.Open(RetailTests.State(), 1416, chart));

        var sewers = Assert.Single(ForeverCaveArtwork.Find(state, 1416), view => view.Name == "The Underbelly");
        var placement = Assert.IsType<ForeverCaveArtwork.OutdoorPlacement>(sewers.OutdoorPlacement);
        Assert.Equal(279, placement.AreaId);
        Assert.Equal(65105198L, placement.PlacementId);
        var dungeon = MapCatalog.For(state).First(map => map.Instance?.GameMapId == 2959);
        Assert.Contains(sewers, ForeverCaveArtwork.Find(state, dungeon));
        using var sewerImage = ForeverCaveArtwork.Open(state, 1416, sewers);
        Assert.NotNull(sewerImage);
        Assert.Null(ForeverCaveArtwork.Open(state, 1421, sewers));
        Assert.Null(ForeverCaveArtwork.Open(RetailTests.State(), 1416, sewers));
        state.Sections["client"].Data!["build"] = "71618";
        Assert.Null(ForeverCaveArtwork.Open(state, 1416, chart));
        Assert.Null(ForeverCaveArtwork.Open(state, 1416, sewers));
    }

    [Theory]
    [InlineData(1459, "Dun Baldar", "Dun Baldar", "Stonehearth Outpost")]
    [InlineData(1460, "Silverwing Hold", "Warsong Lumber Mill")]
    [InlineData(1461, "Trollbane Hall")]
    public void ForeverBattlegroundInteriorsKeepTheirOwnMap(int mapId, params string[] names)
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var charts = ForeverCaveArtwork.Find(state, mapId);
        Assert.Equal(names, charts.Select(chart => chart.Name));
        Assert.All(charts, chart =>
        {
            Assert.True(chart.PlacementId > 0);
            Assert.False(chart.IsIllustration);
            Assert.False(chart.Fragment);
            Assert.Null(ForeverCaveArtwork.Open(state, 1416, chart));
        });
        Assert.Empty(ForeverCaveArtwork.Find(RetailTests.State(), mapId));
    }

    [Fact]
    public void ForeverCaveIllustrationsKeepTheirOriginalVariantsAndParentZones()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var durotar = ForeverCaveArtwork.Find(state, 1411);
        Assert.Contains(durotar, chart => chart.Name == "Burning Blade Coven" && chart.ArtId == 0);
        Assert.Contains(durotar, chart => chart.Name == "Burning Blade Coven" && chart.ArtId == 1195);
        Assert.Equal(new[] { 1197, 1198 }, durotar.Where(chart => chart.Name == "Tiragarde Keep").Select(chart => chart.ArtId));

        var blackrock = ForeverCaveArtwork.Find(state, 1428).Where(chart => chart.Name == "Blackrock Mountain").ToArray();
        Assert.Equal(new[] { 1221, 1222, 1223 }, blackrock.Select(chart => chart.ArtId));
        Assert.Equal(3, blackrock.Select(chart => chart.Sha256).Distinct().Count());
        Assert.DoesNotContain(ForeverCaveArtwork.Find(state, 1427), chart => chart.Name == "Blackrock Mountain");
        Assert.All(blackrock, chart => Assert.Null(ForeverCaveArtwork.Open(state, 1427, chart)));

        var deathknell = Assert.Single(ForeverCaveArtwork.Find(state, 1420), chart => chart.Name == "Night Web's Hollow");
        Assert.True(deathknell.IsIllustration);
        Assert.Equal(155, deathknell.AreaId);
        Assert.Equal(466, deathknell.SourceMapId);
        Assert.Equal(0, deathknell.ArtId);
        Assert.Null(ForeverCaveArtwork.Open(state, 1421, deathknell));

        var wailing = Assert.Single(ForeverCaveArtwork.Find(state, 1413), chart => chart.Name == "Wailing Caverns");
        Assert.Equal(718, wailing.AreaId);
        Assert.Equal(11, wailing.SourceMapId);
        Assert.Null(ForeverCaveArtwork.Open(state, 1412, wailing));
        Assert.DoesNotContain(ForeverCaveArtwork.Find(state, 1412), chart => chart.SourceMapId == 11);
        Assert.Equal(new[] { 67, 68 }, ForeverCaveArtwork.Find(state, 1443)
            .Where(chart => chart.Name == "Maraudon").Select(chart => chart.SourceMapId));
        Assert.Contains(ForeverCaveArtwork.Find(state, 1426),
            chart => chart.Name == "Frostmane Hovel" && chart.SourceMapId == 428);
    }

    [Fact]
    public void ForeverNativeInteriorsKeepSeparatePlacementsUnderTheirSurfaceZone()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var passages = ForeverCaveArtwork.Find(state, 1416).Where(chart => chart.Name == "Alterac Valley").ToArray();
        Assert.Equal(new long[] { 574090, 574091 }, passages.Select(chart => chart.PlacementId));
        Assert.All(passages, chart => Assert.Equal(2839, chart.AreaId));
        Assert.NotEqual(passages[0].Sha256, passages[1].Sha256);
        Assert.All(passages, chart => Assert.Null(ForeverCaveArtwork.Open(state, 1459, chart)));

        var maps = ForeverCaveArtwork.Find(state, 1446).Where(chart => chart.Name == "The Noxious Lair").ToArray();
        Assert.Single(maps, chart => chart.IsIllustration);
        Assert.Equal(new long[] { 24646413, 24646472 }, maps.Where(chart => !chart.IsIllustration).Select(chart => chart.PlacementId));
    }

    [Fact]
    public void ForeverPartialInteriorsAreDistinguishedFromTheOtherCaveViews()
    {
        var state = RetailTests.State(false);
        state.Sections["client"].Data!["build"] = "71619";
        var tirisfal = ForeverCaveArtwork.Find(state, 1420);
        var crypts = new (int MapId, string Name, string Image)[]
        {
            (1420, "Shadow Grave", "2117.jpg"),
            (1421, "The Sepulcher", "228.jpg"),
            (1423, "The Undercroft", "2261.jpg")
        };
        foreach (var (mapId, name, entry) in crypts)
        {
            var crypt = Assert.Single(ForeverCaveArtwork.Find(state, mapId), chart => chart.Name == name);
            Assert.Equal(entry, crypt.ArchiveName);
            Assert.False(crypt.Fragment);
            Assert.False(crypt.IsIllustration);
            using var image = ForeverCaveArtwork.Open(state, mapId, crypt);
            Assert.NotNull(image);
            Assert.Null(ForeverCaveArtwork.Open(state, 1459, crypt));
        }
        Assert.Contains(tirisfal, chart => chart.Name == "Brill Town Hall" && !chart.Fragment);
        Assert.Contains(tirisfal, chart => chart.Name == "Night Web's Hollow" && chart.IsIllustration && !chart.Fragment);

        var fortress = ForeverCaveArtwork.Find(state, 1443).Where(chart => chart.Name == "Thunder Axe Fortress").ToArray();
        Assert.Equal(2, fortress.Length);
        Assert.All(fortress, chart => Assert.False(chart.Fragment));
        var largerFortress = Assert.Single(fortress, chart => chart.PlacementId == 266726L);
        Assert.Equal("placement-266726.jpg", largerFortress.ArchiveName);
    }

    [Fact]
    public void ForeverStranglethornShowsZulGurubWithinItsReviewedWorldFrame()
    {
        var map = Assert.Single(MapCatalog.For(RetailTests.State(false)), map => map.Id == 1434);
        using var baseline = MapCatalog.BundledImage(map.Id, map.ArtSha256);
        using var revealed = MapCatalog.Image(map);
        Assert.NotNull(baseline);
        Assert.NotNull(revealed);
        Assert.Equal(baseline.Size, revealed.Size);
        Assert.Equal(baseline.GetPixel(300, 180), revealed.GetPixel(300, 180));
        Assert.NotEqual(baseline.GetPixel(599, 121), revealed.GetPixel(599, 121));
    }

    [Fact]
    public void ForeverAlteracValleyShowsItsAuthoredExplorationLayers()
    {
        var map = Assert.Single(MapCatalog.For(RetailTests.State(false)), map => map.Id == 1459);
        Assert.Equal("casc://wowf/1.60.1.71619/ui-map-art/2186", map.ImageSource);
        using var pack = GameFiles.Open("Maps.battlegrounds.json");
        Assert.NotNull(pack);
        using var manifest = System.Text.Json.JsonDocument.Parse(pack);
        var receipt = manifest.RootElement.GetProperty("authored").GetProperty("1459");
        Assert.Equal(2186, receipt.GetProperty("artId").GetInt32());
        Assert.Equal(new[] { 5517, 5518, 5519 }, receipt.GetProperty("overlayIds")
            .EnumerateArray().Select(value => value.GetInt32()));
        using var image = MapCatalog.Image(map);
        Assert.NotNull(image);
        Assert.InRange(image.GetPixel(700, 334).R, 70, 235);
    }

    [Theory]
    [InlineData(1459, 1424, "Alterac Valley")]
    [InlineData(1460, 1413, "Warsong Gulch")]
    [InlineData(1461, 1417, "Arathi Basin")]
    [InlineData(2524, 1414, "Darkspear Islands")]
    public void ForeverBattlegroundArtworkUsesItsOwnFrame(int id, int parentId, string name)
    {
        var state = RetailTests.State(false);
        var map = Assert.Single(MapCatalog.For(state), map => map.Id == id);
        Assert.Equal(name, map.Name);
        Assert.Empty(map.Points);
        using var image = MapCatalog.Image(map);
        Assert.NotNull(image);
        Assert.Equal((1002, 668), (image.Width, image.Height));
        var hierarchy = MapCatalog.Hierarchy(state);
        var link = Assert.IsType<MapLink>(hierarchy.Find(id));
        Assert.Equal(parentId, link.ParentMapId);
        Assert.Equal("Battleground", link.Kind);
        Assert.Null(hierarchy.Project(new(.5, .5), id, parentId));
        Assert.DoesNotContain(MapCatalog.WorldMaps, item => item.Id == id);
        Assert.DoesNotContain(MapCatalog.For(RetailTests.State()), item => item.ArtSha256 == map.ArtSha256);
    }

    [Fact]
    public void ForeverFlightArtworkStaysInItsOwnClientAndMapFrame()
    {
        var forever = RetailTests.State(false);
        Assert.Null(ForeverFlightArtwork.Find(forever, 2521));
        forever.Sections["client"].Data!["build"] = "71619";
        foreach (var (world, chart, art) in new[] { (1414, 1464, 1279), (1415, 1463, 2145), (2521, 2665, 2190) })
        {
            var source = Assert.IsType<ForeverFlightArtwork.Chart>(ForeverFlightArtwork.Find(forever, world));
            Assert.Equal((chart, art), (source.MapId, source.ArtId));
            using var image = MapCatalog.BundledImage(source.MapId, source.Sha256);
            Assert.NotNull(image);
            Assert.Equal(new Size(512, 512), image.Size);
            Assert.Null(ForeverFlightArtwork.Find(forever, chart));
            Assert.Null(ForeverFlightArtwork.Find(RetailTests.State(), world));
            Assert.Null(MapCatalog.Hierarchy(forever).Project(new(.5, .5), world, chart));
            Assert.DoesNotContain(MapCatalog.For(forever), map => map.Id == chart);
        }
        Assert.Null(ForeverFlightArtwork.Find(null, 2521));
        using var missing = new GameFilesTests.IsolatedCache();
        Assert.Null(ForeverFlightArtwork.Find(forever, 2521));
    }

    [Theory]
    [InlineData(1414)]
    [InlineData(1415)]
    [InlineData(2521)]
    public void ForeverFlightChartsDoNotOfferMapVersions(int mapId)
    {
        var directory = Directory.CreateTempSubdirectory("forever-flight-artwork-");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var forever = RetailTests.State(false) with
                {
                    Telemetry = new("available", now, new() { ["mapId"] = mapId, ["x"] = .2, ["y"] = .3 })
                };
                forever.Sections["client"].Data!["build"] = "71619";
                var retail = RetailTests.State() with
                {
                    Telemetry = new("available", now, new() { ["mapId"] = 14, ["x"] = .2, ["y"] = .3 })
                };
                using var form = new MapForm(() => [forever, retail], directory.FullName, forever.CharacterId,
                    useLocalRouting: false) { Opacity = 0, ShowInTaskbar = false };
                form.Show();
                var button = Descendants(form).OfType<MapVersionsButton>().Single();
                var menu = button.ContextMenuStrip!;
                Assert.Equal(mapId, form.Canvas.Tag);
                Assert.NotNull(ForeverFlightArtwork.Find(forever, mapId));
                var position = form.Canvas.Player;
                Assert.NotNull(position);
                void CheckForeverMenu()
                {
                    var current = Assert.Single(MapCatalog.For(forever), map => map.Id == mapId);
                    var hasOtherArtwork = ForeverCaveArtwork.Find(forever, current).Count > 0;
                    Assert.Equal(hasOtherArtwork, button.Visible);
                    menu.Show(form.Canvas, Point.Empty);
                    Assert.Equal(hasOtherArtwork, menu.Visible);
                    Assert.DoesNotContain(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Flight map");
                    if (!hasOtherArtwork) Assert.Empty(menu.Items);
                    menu.Close();
                }
                CheckForeverMenu();

                form.SelectCharacter(retail.CharacterId);
                Assert.Equal(14, form.Canvas.Tag);
                Assert.True(button.Visible);
                button.PerformClick();
                Assert.True(menu.Visible);
                Assert.DoesNotContain(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Flight map");

                form.SelectCharacter(forever.CharacterId);
                Assert.False(menu.Visible);
                CheckForeverMenu();
                Assert.Equal(mapId, form.Canvas.Tag);
                Assert.Equal(position, form.Canvas.Player);

                forever.Sections["client"].Data!["build"] = "71542";
                form.SelectCharacter(forever.CharacterId);
                Assert.Equal(mapId, form.Canvas.Tag);
                CheckForeverMenu();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
    }

    [Fact]
    public void RealmPathsUseOnlyTheSelectedAtlas()
    {
        using var bar = new MapBreadcrumb();
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var catalogue = MapCatalog.For(state);
        void Check(int id, string expected)
        {
            bar.Display(catalogue.Single(m => m.Id == id), catalogue, atlas.Hierarchy);
            Assert.Equal(expected, bar.AccessibleName);
        }
        Check(946, "Retail > The Great Dark Beyond");
        Check(84, "Retail > Azeroth > Eastern Kingdoms > Elwynn Forest > Stormwind City");
        Check(882, "Retail > Argus > Eredath");
        Check(101, "Retail > Outland");
        Check(572, "Retail > Draenor");
        Check(1550, "Retail > Shadowlands");
        Check(2200, "Retail > Emerald Dream");
        Check(2371, "Retail > Káresh");
        Assert.DoesNotContain(catalogue, m => m.Id == 645);
        Assert.DoesNotContain(RetailMapImage.Targets(atlas, 619, hasReferenceArtwork: true), m => m.MapId == 645);
        Assert.Equal(619, atlas.Hierarchy.Find(645)?.ParentMapId);
        Check(2202, "Retail > The Great Dark Beyond > Azewrath");
        bar.Display(MapCatalog.Maps.Single(m => m.Id == 1453), MapCatalog.Maps);
        Assert.Equal("Forever > Azeroth > Eastern Kingdoms > Elwynn Forest > Stormwind City", bar.AccessibleName);
        var unknown = new MapDefinition(905, "Unknown", "", "", "", []);
        bar.Display(unknown, [unknown], new MapHierarchy([]));
        Assert.Equal("Retail > Unknown", bar.AccessibleName);
    }

    [Fact]
    public void MapBreadcrumbSwitchesClientsAndBrowsesWorldsInSeparateMenus()
    {
        var directory = Directory.CreateTempSubdirectory("map-client-picker-");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var retail = RetailTests.State() with
                {
                    Telemetry = new("available", now, new() { ["mapId"] = 947, ["x"] = .2, ["y"] = .3 })
                };
                var forever = RetailTests.State(false) with
                {
                    Telemetry = new("available", now, new() { ["mapId"] = 1455, ["x"] = .4, ["y"] = .5 })
                };
                List<CharacterState> characters = [retail, forever];
                using var form = new MapForm(() => characters, directory.FullName, retail.CharacterId, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                var installations = new List<string>();
                form.SelectInstallation = installations.Add;
                form.Show();
                form.PerformLayout();
                var breadcrumb = Descendants(form).OfType<MapBreadcrumb>().Single();
                // Exercise the full path menu even when the desktop caps the form width.
                breadcrumb.MinimumSize = new(1100, 0);
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var menu = (ContextMenuStrip)typeof(MapBreadcrumb).GetField("menu", flags)!.GetValue(breadcrumb)!;
                void OpenClients() => typeof(MapBreadcrumb).GetMethod("OnMouseClick", flags)!
                    .Invoke(breadcrumb, [new MouseEventArgs(MouseButtons.Left, 1, 5, breadcrumb.Height / 2, 0)]);
                void Press(Keys key) => typeof(MapBreadcrumb).GetMethod("OnKeyDown", flags)!
                    .Invoke(breadcrumb, [new KeyEventArgs(key)]);
                ToolStripMenuItem Item(string label) => menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == label);

                Assert.Equal("Retail > Azeroth", breadcrumb.AccessibleName);
                Press(Keys.Down);
                Assert.Contains(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Azeroth");
                Assert.DoesNotContain(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Forever");
                Item("Outland").PerformClick();
                Assert.Equal("Retail > Outland", breadcrumb.AccessibleName);
                menu.Close();

                OpenClients();
                Assert.Equal(new[] { "Forever", "Retail" }, menu.Items.OfType<ToolStripMenuItem>().Select(item => item.Text));
                Assert.True(Item("Retail").Checked);
                Item("Forever").PerformClick();
                Assert.StartsWith("Forever > Azeroth", breadcrumb.AccessibleName);
                Assert.Equal(1455, form.Canvas.Tag);
                Assert.Equal(new MapPoint(.4, .5), form.Canvas.Player);
                menu.Close();

                OpenClients();
                Assert.True(Item("Forever").Checked);
                Item("Retail").PerformClick();
                Assert.Equal("Retail > Outland", breadcrumb.AccessibleName);
                Assert.Equal(101, form.Canvas.Tag);
                Assert.Null(form.Canvas.Player);
                Assert.Equal(new[] { forever.CharacterId, retail.CharacterId }, installations);
                menu.Close();

                characters = [retail];
                OpenClients();
                Assert.False(Item("Forever").Enabled);
                Assert.True(Item("Retail").Checked);
                menu.Close();
                form.Close();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
    }

    [Fact]
    public void RetailDisplayOnlyVariantsRetainTheirOwnArtworkAndMapIds()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        (int First, int Second)[] pairs =
        [
            (112, 397), (416, 483), (417, 449), (427, 834), (486, 498),
            (519, 1576), (714, 748), (717, 718), (971, 972), (1156, 1157)
        ];
        foreach (var (first, second) in pairs)
        {
            var choices = atlas.Versions(first);
            Assert.Equal(new[] { first, second }.Order(), choices.Select(choice => choice.MapId).Order());
            Assert.Equal(choices, atlas.Versions(second));
            Assert.NotEqual(choices[0].Label, choices[1].Label);
            Assert.Null(atlas.Hierarchy.Project(new(.2, .3), first, second));
            foreach (var choice in choices)
            {
                var map = Assert.Single(atlas.BrowseMaps, map => map.Id == choice.MapId);
                Assert.Null(map.Instance);
                Assert.Contains(atlas.LocationReferenceLinks, link => link.MapId == map.Id);
                Assert.True(ResearchCoordinates.Accepts(state, new MapPoi("fixture", map.Id, "Verified location",
                    "Landmark", .3, .4, "Fixture") { SourceMapName = map.Name }));
                using var background = RetailMapImage.IndexedBackground(atlas, map);
                Assert.NotNull(background);
            }
        }
    }

    [Theory]
    [InlineData(2404, 1470, "Horrific Vision of Stormwind")]
    [InlineData(2403, 1469, "Horrific Vision of Orgrimmar")]
    public void RetailVisionLabelsDistinguishExpansionsWithoutChangingMapIdentity(int revisited, int original, string name)
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        var versions = atlas.Versions(revisited);
        Assert.Equal(versions, atlas.Versions(original));
        Assert.Equal(name + " · The War Within", Assert.Single(versions, item => item.MapId == revisited).Label);
        Assert.Equal(name + " · Battle for Azeroth", Assert.Single(versions, item => item.MapId == original).Label);
        Assert.Null(atlas.Hierarchy.Project(new(.2, .3), original, revisited));
    }

    [Fact]
    public void MapVersionsUseDistinctReadableLabelsWithoutSourceIds()
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        foreach (var map in atlas.BrowseMaps)
        {
            var choices = atlas.Versions(map.Id);
            Assert.Equal(choices.Count, choices.Select(choice => choice.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.All(choices, choice => Assert.DoesNotMatch(@"\bMap \d+\b|Child of \d+", choice.Label));
        }
        Assert.Equal("Minimap overview", Assert.Single(atlas.Versions(1978), item => item.MapId == 2063).Label);
        Assert.Equal(new[] { "Temple of Kotmogu · Battleground", "Temple of Kotmogu · Scenario" },
            atlas.Versions(417).Select(item => item.Label));
        Assert.All(atlas.Versions(2118), item => Assert.DoesNotContain("Shadowlands", item.Label));
        Assert.All(atlas.Versions(85).Where(item => item.MapId != 1469),
            item => Assert.DoesNotContain("Battle for Azeroth", item.Label));
        var results = Place.Maps(atlas.BrowseMaps, atlas).Where(place => place.Name == "Torghast").ToList();
        Assert.True(results.Count > 1);
        Assert.Equal(results.Count, results.Select(place => place.Detail).Distinct().Count());
        Assert.All(results, place => Assert.DoesNotContain(place.MapId.ToString(), place.Detail));
    }

    [Fact]
    public void RetailCityScenariosUseTheCityBreadcrumbAndOpenAnExactAdviceLocation()
    {
        var directory = Directory.CreateTempSubdirectory("retail-city-versions-");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var state = RetailTests.State() with
                {
                    Telemetry = new("available", now, new() { ["mapId"] = 84, ["x"] = .2, ["y"] = .3 })
                };
                var points = new[]
                {
                    new MapPoi("vision-original", 1470, "Original vision objective", "Landmark",
                        .37, .49, "AI research", "https://example.test/vision/original", NextStep: true) { SourceMapName = "Vision of Stormwind" },
                    new MapPoi("vision-revisited", 2404, "Revisited vision objective", "Landmark",
                        .53, .62, "AI research", "https://example.test/vision/revisited", NextStep: true) { SourceMapName = "Vision of Stormwind" }
                };
                var itinerary = new ProgressionItinerary([
                    new("vision", 1, "Visit the vision objectives.", [], true, points.Select(point => point.Id).ToList(), [], "", [])
                ]);
                state = ResearchFixture.Ground(state with
                {
                    AssessedAt = now, Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary), AdviceMapPins = points.ToList()
                }, now);

                var atlas = RetailAtlas.For(state);
                Assert.All(new[] { 1469, 2403 }, id =>
                {
                    Assert.Equal(85, atlas.GeographicMapId(id));
                    Assert.Contains(atlas.Versions(85), version => version.MapId == id);
                });
                using var form = new MapForm(() => [state], directory.FullName, state.CharacterId, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                form.Show();
                form.PerformLayout();
                Assert.Equal(84, form.Canvas.Tag);
                var bar = Descendants(form).OfType<MapBreadcrumb>().Single();
                var cityPath = bar.AccessibleName;
                Assert.EndsWith(" > Stormwind City", cityPath);
                var button = Descendants(form).OfType<MapVersionsButton>().Single();
                var panel = Descendants(form).OfType<AdvicePanels>().Single();
                var briefing = panel.Controls.Find("QuestBriefing", true).OfType<RichTextBox>().Single();
                Assert.InRange(Assert.IsType<Bitmap>(form.Canvas.Art).GetPixel(764, 354).R, 218, 228);
                button.PerformClick();
                var versionsMenu = button.ContextMenuStrip!;
                var revisited = Assert.Single(atlas.Versions(84), version => version.MapId == 2404);
                Assert.Single(versionsMenu.Items.OfType<ToolStripMenuItem>(), item => item.Text == revisited.Label).PerformClick();
                Assert.Equal(2404, form.Canvas.Tag);
                Assert.Equal(cityPath, bar.AccessibleName);
                foreach (var point in points)
                {
                    Assert.Null(atlas.ProjectAdviceLocation(state, point, 84));
                    var coordinates = FormattableString.Invariant($"({point.X * 100:0.0}, {point.Y * 100:0.0})");
                    var index = briefing.Text.IndexOf(coordinates, StringComparison.Ordinal);
                    Assert.True(index >= 0, $"Missing coordinates for {point.MapId}: {briefing.Text}");
                    var position = briefing.GetPositionFromCharIndex(index + 1);
                    Assert.True(panel.ActivateStepInformation(new(position.X + 2, position.Y + 6)));
                    Assert.Equal(point.MapId, form.Canvas.Tag);
                    Assert.Equal(cityPath, bar.AccessibleName);
                    var visible = Assert.Single(form.Canvas.Points, pin => pin.Id == point.Id);
                    Assert.Equal((point.MapId, point.X, point.Y), (visible.MapId, visible.X, visible.Y));

                    var version = Assert.Single(atlas.Versions(84), candidate => candidate.MapId == point.MapId);
                    Assert.Equal(version.Label, button.AccessibleDescription);
                    Assert.InRange(Assert.IsType<Bitmap>(form.Canvas.Art).GetPixel(764, 354).R, 44, 54);
                    form.Dialogs().FirstOrDefault(dialog => dialog.Name == "PoiDialog")?.Close();
                    button.PerformClick();
                    var menu = button.ContextMenuStrip!;
                    Assert.True(Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == version.Label).Checked);
                    menu.Close();
                }
                typeof(MapBreadcrumb).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(bar, [new KeyEventArgs(Keys.Down)]);
                var geographicMenu = (ContextMenuStrip)typeof(MapBreadcrumb).GetField("menu",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(bar)!;
                Assert.DoesNotContain(geographicMenu.Items.OfType<ToolStripMenuItem>(),
                    item => item.Text?.Contains("Vision of Stormwind", StringComparison.Ordinal) == true);
                Assert.Single(geographicMenu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Stormwind City")
                    .PerformClick();
                Assert.Equal(84, form.Canvas.Tag);
                Assert.Equal(cityPath, bar.AccessibleName);
                form.Close();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
    }

    [Theory]
    [InlineData(2300, 2301, "The Sinkhole", "Dry", "Flooded illustration")]
    [InlineData(1500000192, 701, "Icecrown Citadel · The Frozen Throne", "Raid", "Legion artifact scenario")]
    [InlineData(1500000285, 1538, "Blackwing Descent · The Broken Hall", "Raid", "Beginning the Descent")]
    [InlineData(1500000298, 1541, "Halls of Origination · Tomb of the Earthrager", "Dungeon", "Black Empire campaign")]
    [InlineData(1500000352, 795, "Karazhan · The Banquet Hall", "Raid",
        "Hiding in the Stacks · The Grand Ballroom", "Karazhan · The Grand Ballroom")]
    [InlineData(1500000149, 746, "Ulduar · The Inner Sanctum of Ulduar", "Raid",
        "Quest scenario · The Observation Ring", "Ulduar · The Observation Ring")]
    [InlineData(2395, 2594, "Eversong Woods", "Eversong Woods", "Ritual Site · Daggerspine Point")]
    [InlineData(2437, 2585, "Zul'Aman", "Zul'Aman", "Ritual Site · Broken Throne")]
    [InlineData(1500000227, 840, "Gnomeregan · The Dormitory", "Dungeon",
        "Pet battle dungeon · Floor 1", "Gnomeregan · Floor 1")]
    [InlineData(1500000322, 742, "Throne of the Tides · Abyssal Halls", "Dungeon",
        "Legion artifact scenario", "Abyssal Maw · Abyssal Halls")]
    [InlineData(1500000279, 825, "Wailing Caverns", "Dungeon", "Pet battle dungeon")]
    [InlineData(1500000318, 1505, "Stratholme · The Gauntlet", "Dungeon", "Pet battle dungeon", "Stratholme")]
    [InlineData(1500000318, 827, "Stratholme · The Gauntlet", "Dungeon", "Stirring in the Shadows", "Stratholme")]
    [InlineData(1500000242, 1578, "Blackrock Depths · Detention Block", "Dungeon", "Pet battle dungeon", "Blackrock Depths")]
    [InlineData(2424, 2565, "Isle of Quel'Danas", "Isle of Quel'Danas", "Parhelion Plaza")]
    [InlineData(2424, 2566, "Isle of Quel'Danas", "Isle of Quel'Danas", "The Sunwell")]
    [InlineData(90, 998, "Undercity", "Undercity", "Battle for Lordaeron", null, false)]
    [InlineData(1500000346, 759, "Black Temple · Temple Summit", "Raid", "Confrontation at the Black Temple", "Black Temple")]
    [InlineData(1500000749, 798, "The Arcway", "Dungeon", "All In")]
    [InlineData(1500000705, 829, "Halls of Valor", "Dungeon", "The Trial of Rage", null, false)]
    [InlineData(1500000328, 857, "Throne of the Four Winds", "Raid", "Gathering of the Storms", null, false)]
    [InlineData(1500000141, 881, "The Eye of Eternity", "Raid", "Dispersion of the Discs")]
    [InlineData(1500002074, 2183, "The Azure Vault · Upper Chamber", "Dungeon", "The Last Conflict", "The Azure Vault")]
    [InlineData(1500002303, 2304, "Darkflame Cleft", "Dungeon", "New Candle, New Hope", "DarkFlame Cleft", false)]
    [InlineData(1500000367, 1958, "Firelands", "Raid", "Dark Iron recruitment")]
    [InlineData(1500000369, 1959, "Firelands · Sulfuron Keep", "Raid", "Dark Iron recruitment", null, false)]
    [InlineData(1500000232, 1160, "Molten Core", "Raid", "Dark Iron recruitment · The Molten Core", "Blackrock Depths · The Molten Core")]
    [InlineData(1500002166, 2171, "Aberrus, the Shadowed Crucible · Molten Crucible", "Raid", "A Flame, Extinguished", null, false)]
    [InlineData(1500002166, 2211, "Aberrus, the Shadowed Crucible · Molten Crucible", "Raid", "A Hero's Resolve", "Aberrus, the Shadowed Crucible", false)]
    [InlineData(1500002167, 2172, "Aberrus, the Shadowed Crucible · Onyx Laboratory", "Raid", "A Flame, Extinguished", null, false)]
    [InlineData(1500002169, 2173, "Aberrus, the Shadowed Crucible · Neltharion's Sanctum", "Raid", "A Flame, Extinguished", null, false)]
    [InlineData(1500002170, 2174, "Aberrus, the Shadowed Crucible · Edge of Oblivion", "Raid", "A Flame, Extinguished", null, false)]
    [InlineData(1500000140, 1375, "Halls of Stone", "Dungeon", "For Gnomeregan!", null, false)]
    [InlineData(1500001150, 1381, "Uldir · Ring of Containment", "Raid", "Necessity is the MOTHER", null, false)]
    [InlineData(1500001154, 1382, "Uldir · The Oblivion Door", "Raid", "Necessity is the MOTHER", null, false)]
    public void RetailModelArtworkVersionsKeepTheirExactAdviceLocations(int standardMap, int alternateMap,
        string mapName, string standardLabel, string alternateLabel, string? sourceMapName = null,
        bool distinctArtwork = true)
    {
        var directory = Directory.CreateTempSubdirectory("retail-model-versions-");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var point = new MapPoi("phase-objective", alternateMap, "Scenario objective", "Landmark",
                    .53, .62, "AI research", "https://example.test/scenario", NextStep: true) { SourceMapName = sourceMapName ?? mapName };
                var itinerary = new ProgressionItinerary(
                    [new("scenario", 1, "Visit the scenario objective.", [], true, [point.Id], [], "", [])]);
                var state = ResearchFixture.Ground(RetailTests.State() with
                {
                    Telemetry = new("available", now, new() { ["mapId"] = alternateMap, ["x"] = .2, ["y"] = .3 }),
                    AssessedAt = now, Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary), AdviceMapPins = [point]
                }, now);

                var atlas = RetailAtlas.For(state);
                Assert.Equal(standardMap, atlas.GeographicMapId(alternateMap));
                Assert.Contains(atlas.Versions(standardMap), version => version.MapId == standardMap);
                Assert.Contains(atlas.Versions(standardMap), version => version.MapId == alternateMap);
                Assert.Equal(atlas.Versions(standardMap), atlas.Versions(alternateMap));
                Assert.Null(atlas.ProjectAdviceLocation(state, point, standardMap));
                Assert.True(ResearchCoordinates.Accepts(state, point));
                using var form = new MapForm(() => [state], directory.FullName, state.CharacterId, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                form.Show();
                form.PerformLayout();
                Assert.Equal(alternateMap, form.Canvas.Tag);
                var bar = Descendants(form).OfType<MapBreadcrumb>().Single();
                var path = bar.AccessibleName;
                Assert.EndsWith($" > {mapName}", path);
                var button = Descendants(form).OfType<MapVersionsButton>().Single();
                var alternateSamples = SampleArtwork(Assert.IsType<Bitmap>(form.Canvas.Art));
                button.PerformClick();
                var menu = button.ContextMenuStrip!;
                Assert.True(Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == alternateLabel).Checked);
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == standardLabel).PerformClick();
                Assert.Equal(standardMap, form.Canvas.Tag);
                Assert.Equal(distinctArtwork,
                    !alternateSamples.SequenceEqual(SampleArtwork(Assert.IsType<Bitmap>(form.Canvas.Art))));
                Assert.Equal(path, bar.AccessibleName);

                var panel = Descendants(form).OfType<AdvicePanels>().Single();
                var briefing = panel.Controls.Find("QuestBriefing", true).OfType<RichTextBox>().Single();
                var index = briefing.Text.IndexOf("(53.0, 62.0)", StringComparison.Ordinal);
                Assert.True(index >= 0, briefing.Text);
                var position = briefing.GetPositionFromCharIndex(index + 1);
                Assert.True(panel.ActivateStepInformation(new(position.X + 2, position.Y + 6)));
                Assert.Equal(alternateMap, form.Canvas.Tag);
                Assert.Equal(path, bar.AccessibleName);
                var displayed = Assert.Single(form.Canvas.Points, pin => pin.Id == point.Id);
                Assert.Equal((alternateMap, .53, .62), (displayed.MapId, displayed.X, displayed.Y));
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
        static int[] SampleArtwork(Bitmap art) =>
            (from row in Enumerable.Range(1, 7)
             from column in Enumerable.Range(1, 7)
             select art.GetPixel(art.Width * column / 8, art.Height * row / 8).ToArgb()).ToArray();
    }

    [Theory]
    [InlineData(148, 744, 153, 769)]
    [InlineData(149, 746, 154, 771)]
    [InlineData(151, 745, 156, 770)]
    [InlineData(192, 701, 197, 725)]
    [InlineData(242, 1578, 253, 1345)]
    [InlineData(279, 825, 290, 850)]
    [InlineData(227, 840, 238, 865, 1372)]
    [InlineData(228, 841, 239, 866, 1380)]
    [InlineData(229, 842, 240, 867, 1374)]
    [InlineData(269, 889, 280, 914)]
    [InlineData(270, 890, 281, 915)]
    [InlineData(291, 835, 303, 860)]
    [InlineData(292, 836, 304, 861)]
    [InlineData(322, 742, 334, 767)]
    [InlineData(323, 743, 335, 768)]
    [InlineData(350, 794, 362, 819)]
    [InlineData(352, 795, 364, 820)]
    [InlineData(353, 796, 365, 821)]
    [InlineData(359, 797, 371, 822)]
    [InlineData(285, 1538, 297, 1324)]
    [InlineData(286, 1539, 298, 1325)]
    [InlineData(297, 1540, 309, 1326)]
    [InlineData(298, 1541, 310, 1327)]
    [InlineData(299, 1542, 311, 1328)]
    [InlineData(429, 791, 441, 816)]
    [InlineData(430, 792, 442, 817)]
    [InlineData(453, 1544, 465, 1330)]
    [InlineData(454, 1545, 466, 1331)]
    [InlineData(455, 1546, 467, 1332)]
    [InlineData(471, 1547, 483, 1333)]
    [InlineData(472, 1548, 484, 1334)]
    [InlineData(473, 1549, 485, 1335)]
    [InlineData(339, 490, 351, 507)]
    [InlineData(340, 491, 352, 508)]
    [InlineData(341, 492, 353, 509)]
    [InlineData(342, 493, 354, 510)]
    [InlineData(343, 494, 355, 511)]
    [InlineData(344, 495, 356, 512)]
    [InlineData(345, 496, 357, 513)]
    [InlineData(346, 497, 358, 514, 759)]
    [InlineData(704, 2230, 728, 728)]
    [InlineData(705, 2231, 729, 729, 829)]
    [InlineData(346, 759, 358, 784, 497)]
    [InlineData(749, 798, 774, 823)]
    [InlineData(705, 829, 729, 854, 2231)]
    [InlineData(328, 857, 340, 882)]
    [InlineData(141, 881, 146, 906)]
    [InlineData(2074, 2183, 1732, 1735)]
    [InlineData(2303, 2304, 1875, 1875)]
    [InlineData(367, 1958, 379, 763)]
    [InlineData(369, 1959, 381, 381)]
    [InlineData(232, 1160, 243, 1140)]
    [InlineData(2166, 2171, 1787, 1787, 2211)]
    [InlineData(2166, 2211, 1787, 1787, 2171)]
    [InlineData(2167, 2172, 1788, 1788)]
    [InlineData(2169, 2173, 1789, 1789)]
    [InlineData(2170, 2174, 1790, 1790)]
    [InlineData(140, 1375, 145, 145)]
    [InlineData(1150, 1381, 1128, 1128)]
    [InlineData(1154, 1382, 1132, 1132)]
    [InlineData(226, 1371, 237, 237)]
    [InlineData(227, 1372, 238, 238, 840)]
    [InlineData(228, 1380, 239, 239, 841)]
    [InlineData(229, 1374, 240, 240, 842)]
    public void RetailScenarioFloorsKeepTheirOwnAuthoredCounterparts(
        int standardUi, int scenarioUi, int standardArt, int scenarioArt, int otherScenarioUi = 0)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var standard = Assert.Single(atlas.Floors, map => map.Instance?.UiMapId == standardUi);
        var versions = atlas.Versions(standard.Id);
        Assert.NotEmpty(versions);
        Assert.Equal(standard.Id, versions[0].MapId);
        int[] scenarios = otherScenarioUi == 0 ? [scenarioUi] : [scenarioUi, otherScenarioUi];
        Assert.Equal(scenarios.Order(), versions.Skip(1).Select(version => version.MapId).Order());
        Assert.Equal(atlas.Versions(standard.Id), atlas.Versions(scenarioUi));
        Assert.Equal(standard.Id, atlas.GeographicMapId(scenarioUi));
        Assert.Equal(standardArt, atlas.BaseArtId(standardUi));
        Assert.Equal(scenarioArt, atlas.BaseArtId(scenarioUi));
        var location = Assert.Single(atlas.LocationReferenceLinks, link => link.MapId == scenarioUi);
        var point = new MapPoi("scenario", scenarioUi, "Campaign objective", "Landmark", .3, .4, "Fixture")
            { SourceMapName = location.Name };
        Assert.True(ResearchCoordinates.Accepts(state, point));
        Assert.Null(atlas.ProjectAdviceLocation(state, point, standard.Id));
    }

    [Fact]
    public void RetailStratholmeScenarioVersionsShareOnlyTheGauntlet()
    {
        var atlas = RetailAtlas.For(RetailTests.State());
        var gauntlet = Assert.Single(atlas.Floors, map => map.Instance?.UiMapId == 318);
        var crusadersSquare = Assert.Single(atlas.Floors, map => map.Instance?.UiMapId == 317);
        var versions = atlas.Versions(gauntlet.Id);
        Assert.Equal(new[] { gauntlet.Id, 1505, 827 }, versions.Select(version => version.MapId));
        Assert.Equal(versions, atlas.Versions(1505));
        Assert.Equal(versions, atlas.Versions(827));
        Assert.Equal(330, atlas.BaseArtId(318));
        Assert.Equal(1299, atlas.BaseArtId(1505));
        Assert.Equal(852, atlas.BaseArtId(827));
        Assert.DoesNotContain(atlas.Versions(crusadersSquare.Id), version => version.MapId is 1505 or 827);
    }

    [Theory]
    [InlineData(1, 1305, 2, "Adventure Map")]
    [InlineData(101, 1467, 1280, "Adventure Map")]
    [InlineData(1525, 1734, 1447, "Adventure Map · View 2 of 3")]
    [InlineData(1525, 1738, 1447, "Adventure Map · View 3 of 3")]
    [InlineData(1533, 1569, 1450, "Adventure Map · View 1 of 2")]
    [InlineData(1533, 1813, 1461, "Adventure Map · View 2 of 2")]
    [InlineData(1536, 1741, 1451, "Adventure Map · View 1 of 2")]
    [InlineData(1536, 1814, 1462, "Adventure Map · View 2 of 2")]
    [InlineData(1565, 1739, 1448, "Adventure Map · View 2 of 2")]
    [InlineData(1565, 1740, 1449, "Adventure Map · View 1 of 2")]
    [InlineData(2022, 2127, 1769, "Adventure Map")]
    [InlineData(2023, 2129, 1767, "Adventure Map")]
    [InlineData(110, 1269, 115, "Adventure Map")]
    [InlineData(875, 1011, 1164, "Adventure Map")]
    [InlineData(876, 1014, 1163, "Adventure Map")]
    [InlineData(1978, 2057, 1848, "Adventure Map")]
    [InlineData(2437, 2568, 2073, "Adventure Map")]
    public void RetailAdventureMapVariantsKeepTheirGeographicZoneAndOriginalArtwork(
        int mapId, int versionId, int artId, string label)
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var versions = atlas.Versions(mapId);
        Assert.Equal(mapId, versions[0].MapId);
        Assert.Equal(versions, atlas.Versions(versionId));
        Assert.Equal(label, Assert.Single(versions, version => version.MapId == versionId).Label);
        Assert.Equal(mapId, atlas.GeographicMapId(versionId));
        Assert.Equal(artId, atlas.BaseArtId(versionId));

        var map = Assert.Single(atlas.BrowseMaps, item => item.Id == versionId);
        var pin = new MapPoi("adventure-objective", versionId, "Sourced objective", "Landmark", .3, .4, "Fixture")
            { SourceMapName = map.Name };
        Assert.True(ResearchCoordinates.Accepts(state, pin));
        Assert.Null(atlas.ProjectAdviceLocation(state, pin, mapId));
        Assert.Null(atlas.ProjectAdviceLocation(state, pin with { MapId = mapId }, versionId));
    }

    [Fact]
    public void NokhudVariantsShareThePlainsInTheMapsBarAndKeepDungeonIdentity()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var instance = Assert.Single(atlas.Floors, map => map.Instance?.UiMapId == 2093);
        Assert.Equal(2516, instance.Instance!.GameMapId);
        var versions = atlas.Versions(2023);
        Assert.Equal(new[] { 2023, 2129, instance.Id, 2149 }, versions.Select(version => version.MapId));
        Assert.Equal(versions, atlas.Versions(instance.Id));
        Assert.Equal(versions, atlas.Versions(2149));
        Assert.Equal(2023, atlas.GeographicMapId(instance.Id));
        Assert.Equal(2023, atlas.GeographicMapId(2149));
        Assert.Contains(Place.Maps(atlas.BrowseMaps, atlas), place =>
            place.MapId == instance.Id && place.Name == "The Nokhud Offensive");
        var quest = new MapPoi("nokhud-objective", instance.Id, "Dungeon objective", "Quest", .4, .5, "Fixture");
        Assert.Null(atlas.ProjectAdviceLocation(state, quest, 2023));
        Assert.Null(atlas.ProjectAdviceLocation(state, quest with { MapId = 2149 }, 2023));
        Assert.DoesNotContain(MapCatalog.For(RetailTests.State(false)), map => map.Id == instance.Id || map.Id == 2149);
    }

    [Fact]
    public void MapVersionDropdownSwitchesOnlyTheBrowsedMap()
    {
        var directory = Directory.CreateTempSubdirectory("retail-map-versions-");
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var state = RetailTests.State() with
                {
                    Telemetry = new("available", now, new() { ["mapId"] = 14, ["x"] = .2, ["y"] = .3 })
                };
                var atlas = RetailAtlas.For(state);
                Assert.Equal(new[] { 249, 1527, 1330 }, atlas.Versions(249).Select(v => v.MapId));
                Assert.Empty(atlas.Versions(947));
                Assert.DoesNotContain(atlas.Versions(14), v => v.MapId == 1244);
                var alternate = Assert.Single(atlas.Versions(14), v => v.MapId == 2372);
                var spot = new MapPoi("fixture-overview-point", 1978, "Sourced fixture stop",
                    "Landmark", .2, .3, "AI research", "https://example.com/stop", NextStep: true);
                var arathi = new MapPoi("fixture-void-zone", 2257, "Void Zone objective",
                    "Landmark", .33, .42, "AI research", "https://example.com/void-zone", NextStep: true)
                    { SourceMapName = "Arathi Highlands" };
                var finale = new MapPoi("fixture-campaign-finale", 2443, "Campaign finale objective",
                    "Landmark", .45, .56, "AI research", "https://example.com/finale", NextStep: true)
                    { SourceMapName = "Silvermoon City" };
                var battleground = new MapPoi("fixture-slayers-rise", 2397, "Battleground objective",
                    "Landmark", .54, .38, "AI research", "https://example.com/slayers-rise", NextStep: true)
                    { SourceMapName = "Slayer's Rise" };
                var housing = new MapPoi("fixture-house-finder", 2401, "House Finder objective",
                    "Landmark", .61, .44, "AI research", "https://example.com/house-finder", NextStep: true)
                    { SourceMapName = "Alliance Housing District" };
                var itinerary = new ProgressionItinerary([
                    new("visit", 1, "Visit the sourced stop.", [], true, [spot.Id], [], "", []),
                    new("void-zone", 2, "Visit the Void Zone objective.", [], true, [arathi.Id], [], "", []),
                    new("finale", 3, "Visit the campaign finale objective.", [], true, [finale.Id], [], "", []),
                    new("battleground", 4, "Visit the battleground objective.", [], true, [battleground.Id], [], "", []),
                    new("housing", 5, "Visit the House Finder objective.", [], true, [housing.Id], [], "", [])
                ]);
                state = ResearchFixture.Ground(state with
                {
                    AssessedAt = now, Advice = new(NextSteps: itinerary.Text, Itinerary: itinerary),
                    AdviceMapPins = [spot, arathi, finale, battleground, housing]
                }, now);
                var projected = Assert.IsType<MapPoint>(atlas.ProjectAdviceLocation(state, spot, 2063));
                Assert.NotEqual(new MapPoint(spot.X, spot.Y), projected);
                var roundTrip = Assert.IsType<MapPoint>(atlas.ProjectAdviceLocation(state,
                    spot with { MapId = 2063, X = projected.X, Y = projected.Y }, 1978));
                Assert.Equal(spot.X, roundTrip.X, 10);
                Assert.Equal(spot.Y, roundTrip.Y, 10);
                Assert.Null(atlas.ProjectAdviceLocation(state, spot with { MapId = 14 }, 2372));
                Assert.Null(atlas.ProjectAdviceLocation(state, spot with { Geometry = "Area" }, 2063));
                Assert.Contains("Minimap overview", Assert.Single(AdvicePanels.FormatStepLocations(
                    MainAdvice.StepLocations(state, now)[1], _ => "Dragon Isles", state), line => line.Contains("Also on")));

                using var form = new MapForm(() => [state], directory.FullName, state.CharacterId, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                form.Show();
                form.PerformLayout();
                var button = Descendants(form).OfType<MapVersionsButton>().Single();
                Assert.Equal(14, form.Canvas.Tag);
                Assert.True(button.Visible);
                Assert.Same(form.Canvas, button.Parent);
                Assert.True(button.Left > form.Canvas.Width / 2);
                var breadcrumb = Descendants(form).OfType<MapBreadcrumb>().Single();
                var geographicPath = breadcrumb.AccessibleName;
                button.PerformClick();
                var menu = button.ContextMenuStrip!;
                Assert.True(menu.Visible);
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Checked);
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == alternate.Label).PerformClick();
                Assert.Equal(2372, form.Canvas.Tag);
                Assert.Equal(alternate.Label, button.AccessibleDescription);
                Assert.Equal(geographicPath, breadcrumb.AccessibleName);
                typeof(MapBreadcrumb).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(breadcrumb, [new KeyEventArgs(Keys.Down)]);
                var geographicMenu = (ContextMenuStrip)typeof(MapBreadcrumb).GetField("menu",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(breadcrumb)!;
                Assert.Single(geographicMenu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Arathi Highlands");
                geographicMenu.Close();
                Assert.Equal(14, PlayerMapSnapshot.From(state).MapId);
                Assert.Null(form.Canvas.Player);
                Assert.Null(atlas.Hierarchy.Project(new(.2, .3), 14, 2372));

                var player = Descendants(form).OfType<Button>().Single(b => b.Name == "PlayerLocation");
                player.PerformClick();
                Assert.Equal(14, form.Canvas.Tag);
                var showMap = typeof(MapForm).GetMethod("ShowMap", BindingFlags.Instance | BindingFlags.NonPublic)!;
                showMap.Invoke(form, [249]);
                var uldumPath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > Uldum", uldumPath);
                button.PerformClick();
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Adventure Map").PerformClick();
                Assert.Equal(1330, form.Canvas.Tag);
                Assert.Equal(uldumPath, breadcrumb.AccessibleName);
                Assert.NotNull(form.Canvas.Art);
                showMap.Invoke(form, [1533]);
                var bastionPath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > Bastion", bastionPath);
                Assert.Equal(new Size(1920, 1280), form.Canvas.Art?.Size);
                button.PerformClick();
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Adventure Map · View 2 of 2")
                    .PerformClick();
                Assert.Equal(1813, form.Canvas.Tag);
                Assert.Equal(bastionPath, breadcrumb.AccessibleName);
                Assert.Equal(new Size(1920, 1280), form.Canvas.Art?.Size);
                showMap.Invoke(form, [2023]);
                var plainsPath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > Ohn'ahran Plains", plainsPath);
                button.PerformClick();
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "The Nokhud Offensive")
                    .PerformClick();
                Assert.Equal(RetailAtlas.FloorBase + 2093, form.Canvas.Tag);
                Assert.Equal(plainsPath, breadcrumb.AccessibleName);
                Assert.Equal(new Size(1920, 1280), form.Canvas.Art?.Size);
                button.PerformClick();
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "The Nokhud Offensive · Adventure Map")
                    .PerformClick();
                Assert.Equal(2149, form.Canvas.Tag);
                Assert.Equal(plainsPath, breadcrumb.AccessibleName);
                Assert.Equal(new Size(1920, 1280), form.Canvas.Art?.Size);

                showMap.Invoke(form, [2404]);
                button.PerformClick();
                var visions = menu.Items.OfType<ToolStripMenuItem>().ToArray();
                Assert.Equal("Horrific Vision of Stormwind · The War Within", Assert.Single(visions, item => item.Checked).Text);
                Assert.Single(visions, item => item.Text == "Horrific Vision of Stormwind · Battle for Azeroth").PerformClick();
                Assert.Equal(1470, form.Canvas.Tag);
                Assert.Equal("Horrific Vision of Stormwind · Battle for Azeroth", button.AccessibleDescription);
                showMap.Invoke(form, [174]);
                button.PerformClick();
                var phases = Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Phase artwork");
                phases.ShowDropDown();
                Assert.Equal(2, phases.DropDownItems.Count);
                Assert.All(phases.DropDownItems.OfType<ToolStripMenuItem>(), item =>
                {
                    Assert.NotNull(item.Image);
                    Assert.DoesNotContain("Phase", item.Text);
                });
                menu.Close();
                showMap.Invoke(form, [1978]);
                Assert.Equal(1978, form.Canvas.Tag);
                var dragonIslesPath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > Dragon Isles", dragonIslesPath);
                var visible = Assert.Single(form.Canvas.Points, pin => pin.Id == spot.Id);
                Assert.Equal((spot.MapId, spot.X, spot.Y), (visible.MapId, visible.X, visible.Y));
                var dragonIsles = atlas.Versions(1978);
                Assert.Equal(new[] { 1978, 2057, 2063 }, dragonIsles.Select(v => v.MapId));
                Assert.Equal(dragonIsles, atlas.Versions(2063));
                Assert.Equal(dragonIsles, atlas.Versions(2057));
                Assert.Empty(atlas.Versions(2252));
                Assert.True(button.Visible);
                button.PerformClick();
                Assert.True(menu.Visible);
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == dragonIsles[1].Label).PerformClick();
                Assert.Equal(2057, form.Canvas.Tag);
                Assert.Equal(dragonIslesPath, breadcrumb.AccessibleName);
                Assert.DoesNotContain(form.Canvas.Points, pin => pin.Id == spot.Id);
                button.PerformClick();
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == dragonIsles[2].Label).PerformClick();
                Assert.Equal(2063, form.Canvas.Tag);
                visible = Assert.Single(form.Canvas.Points, pin => pin.Id == spot.Id);
                Assert.Equal((2063, projected.X, projected.Y), (visible.MapId, visible.X, visible.Y));
                Assert.Equal(1978, visible.AdviceSourceMapId);
                Assert.Equal(1, form.Canvas.StepNumbers[visible.Id]);
                Assert.Equal(1978, Assert.Single(state.AdviceMapPins, pin => pin.Id == spot.Id).MapId);
                Assert.Equal(1978, atlas.GeographicMapId(2063));
                Assert.Equal(dragonIslesPath, breadcrumb.AccessibleName);
                Assert.Null(atlas.Hierarchy.Project(new(.2, .3), 1978, 2063));
                Assert.Null(form.Canvas.Player);
                button.PerformClick();
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == dragonIsles[0].Label).PerformClick();
                Assert.Equal(1978, form.Canvas.Tag);
                Assert.Equal(14, PlayerMapSnapshot.From(state).MapId);
                showMap.Invoke(form, [2118]);
                var reachPath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > The Forbidden Reach", reachPath);
                foreach (var id in new[] { 2026, 2107, 2118 })
                {
                    Assert.True(button.Visible);
                    var version = Assert.Single(atlas.Versions(2118), choice => choice.MapId == id);
                    button.PerformClick();
                    Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == version.Label).PerformClick();
                    Assert.Equal(id, form.Canvas.Tag);
                    Assert.Equal(reachPath, breadcrumb.AccessibleName);
                    Assert.Equal(new Size(1920, 1280), form.Canvas.Art?.Size);
                }
                var reachArtwork = form.Canvas.Art;
                button.PerformClick();
                var reachDetails = Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Terrain details");
                Assert.Single(reachDetails.DropDownItems.OfType<ToolStripMenuItem>(), item => item.Text == "Dracthyr starting area")
                    .PerformClick();
                var startingArea = Assert.Single(form.Dialogs(), dialog => dialog.Name == "MapArtworkPreview");
                Assert.Equal(new Size(1002, 877), Assert.IsType<Bitmap>(Assert.Single(startingArea.Controls.OfType<PictureBox>()).Image).Size);
                Assert.Equal(2118, form.Canvas.Tag);
                Assert.Equal(reachPath, breadcrumb.AccessibleName);
                Assert.Same(reachArtwork, form.Canvas.Art);
                startingArea.Close();
                showMap.Invoke(form, [1715]);
                Assert.Equal(1715, form.Canvas.Tag);
                Assert.Equal(new Size(1002, 668), form.Canvas.Art?.Size);
                var chillsReachPath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > Chill's Reach", chillsReachPath);
                Assert.True(button.Visible);
                button.PerformClick();
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Chill's Reach").PerformClick();
                Assert.Equal(1717, form.Canvas.Tag);
                Assert.Equal(chillsReachPath, breadcrumb.AccessibleName);
                button.PerformClick();
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Client minimap").PerformClick();
                Assert.Equal(1715, form.Canvas.Tag);
                Assert.Equal(chillsReachPath, breadcrumb.AccessibleName);

                showMap.Invoke(form, [416]);
                Assert.Equal(416, form.Canvas.Tag);
                Assert.True(button.Visible);
                button.PerformClick();
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Theramore's Fall (A)").PerformClick();
                Assert.Equal(483, form.Canvas.Tag);
                Assert.Null(form.Canvas.Player);
                foreach (var (standardMap, variantMap, caption) in new[]
                         { (646, 858, "Broken Shore"), (62, 1343, "Darkshore") })
                {
                    showMap.Invoke(form, [standardMap]);
                    Assert.EndsWith(" > " + caption, breadcrumb.AccessibleName);
                    var path = breadcrumb.AccessibleName;
                    Assert.Equal(standardMap, atlas.GeographicMapId(variantMap));
                    var variant = Assert.Single(atlas.Versions(standardMap), choice => choice.MapId == variantMap);
                    button.PerformClick();
                    Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == variant.Label).PerformClick();
                    Assert.Equal(variantMap, form.Canvas.Tag);
                    Assert.Equal(path, breadcrumb.AccessibleName);
                    var artwork = Assert.IsType<Bitmap>(form.Canvas.Art);
                    if (variantMap == 858)
                    {
                        Assert.InRange(artwork.GetPixel(507, 303).R, 163, 173);
                        Assert.True(ResearchCoordinates.Accepts(state, new MapPoi("assault", 858, "Scenario objective",
                            "Landmark", .3, .4, "Fixture") { SourceMapName = "Assault on Broken Shore" }));
                    }
                    else
                    {
                        Assert.Equal(new Size(668, 1002), artwork.Size);
                    }
                }
                foreach (var (standardMap, variantMap, caption, x, y, red) in new[]
                         {
                             (217, 179, "Ruins of Gilneas", 254, 456, 76),
                             (218, 202, "Ruins of Gilneas City", 220, 150, 150),
                             (218, 1577, "Ruins of Gilneas City", 509, 269, 120)
                         })
                {
                    showMap.Invoke(form, [standardMap]);
                    var path = breadcrumb.AccessibleName;
                    Assert.EndsWith(" > " + caption, path);
                    Assert.Equal(standardMap, atlas.GeographicMapId(variantMap));
                    var variants = atlas.Versions(standardMap);
                    Assert.Equal(standardMap, variants[0].MapId);
                    Assert.Equal(variants, atlas.Versions(variantMap));
                    var variant = Assert.Single(variants, entry => entry.MapId == variantMap);
                    Assert.Equal(275, atlas.GeographicMapId(275));
                    Assert.DoesNotContain(variants, entry => entry.MapId == 275);
                    button.PerformClick();
                    Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == variant.Label).PerformClick();
                    Assert.Equal(variantMap, form.Canvas.Tag);
                    Assert.Equal(path, breadcrumb.AccessibleName);
                    Assert.InRange(Assert.IsType<Bitmap>(form.Canvas.Art).GetPixel(x, y).R, red - 5, red + 5);
                    var source = atlas.BrowseMaps.Single(map => map.Id == variantMap);
                    var associated = new MapPoi("gilneas-variant", variantMap, "Scenario objective",
                        "Landmark", .3, .4, "Fixture") { SourceMapName = source.Name };
                    Assert.True(ResearchCoordinates.Accepts(state, associated));
                    Assert.Null(atlas.ProjectAdviceLocation(state, associated, standardMap));
                }
                var panel = Descendants(form).OfType<AdvicePanels>().Single();
                var briefing = panel.Controls.Find("QuestBriefing", true).OfType<RichTextBox>().Single();
                showMap.Invoke(form, [2351]);
                Assert.Equal(new Size(1920, 1280), form.Canvas.Art?.Size);
                var razorwindPath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > Razorwind Shores", razorwindPath);
                Assert.Equal(2351, atlas.GeographicMapId(2402));
                Assert.Equal(new[] { 2351, 2402 }, atlas.Versions(2351).Select(version => version.MapId));
                button.PerformClick();
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "House Finder").PerformClick();
                Assert.Equal(2402, form.Canvas.Tag);
                Assert.Equal(razorwindPath, breadcrumb.AccessibleName);
                Assert.Equal(new Size(1920, 1280), form.Canvas.Art?.Size);
                foreach (var (standardMap, point, artId, label) in new[]
                         {
                             (14, arathi, 1865, "Void Zone"),
                             (2393, finale, 1965, "Midnight campaign finale"),
                             (2444, battleground, 1934, "Battleground"),
                             (2352, housing, 2056, "House Finder")
                         })
                {
                    showMap.Invoke(form, [standardMap]);
                    var path = breadcrumb.AccessibleName;
                    Assert.EndsWith(" > " + atlas.Hierarchy.Find(standardMap)?.Name, path);
                    Assert.Equal(standardMap, atlas.GeographicMapId(point.MapId));
                    Assert.Equal(standardMap, atlas.Versions(standardMap)[0].MapId);
                    Assert.Equal(label, Assert.Single(atlas.Versions(standardMap), entry => entry.MapId == point.MapId).Label);
                    Assert.True(ResearchCoordinates.Accepts(state, point));
                    if (point == housing)
                    {
                        Assert.Equal(new Size(1920, 1280), form.Canvas.Art?.Size);
                        var samePlace = Assert.IsType<MapPoint>(atlas.ProjectAdviceLocation(state, point, standardMap));
                        Assert.Equal(point.X, samePlace.X, 10);
                        Assert.Equal(point.Y, samePlace.Y, 10);
                    }
                    else
                        Assert.Null(atlas.ProjectAdviceLocation(state, point, standardMap));
                    button.PerformClick();
                    Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == label).PerformClick();
                    Assert.Equal(point.MapId, form.Canvas.Tag);
                    Assert.Equal(path, breadcrumb.AccessibleName);
                    Assert.Equal(artId, atlas.BaseArtId(point.MapId));
                    Assert.NotNull(form.Canvas.Art);
                    if (point.MapId == 2397)
                    {
                        Assert.Equal(2066, atlas.BaseArtId(standardMap));
                        Assert.Equal(new Size(1002, 668), form.Canvas.Art.Size);
                        Assert.Null(atlas.Hierarchy.Project(new(.54, .38), point.MapId, standardMap));
                    }

                    showMap.Invoke(form, [standardMap]);
                    var coordinates = FormattableString.Invariant($"({point.X * 100:0.0}, {point.Y * 100:0.0})");
                    var index = briefing.Text.IndexOf(coordinates, StringComparison.Ordinal);
                    Assert.True(index >= 0, $"Missing coordinates for {point.MapId}: {briefing.Text}");
                    briefing.Select(index + 1, 0);
                    briefing.ScrollToCaret();
                    Application.DoEvents();
                    var position = briefing.GetPositionFromCharIndex(index + 1);
                    Assert.True(panel.ActivateStepInformation(new(position.X + 2, position.Y + 6)));
                    Assert.Equal(point.MapId, form.Canvas.Tag);
                    Assert.Equal(path, breadcrumb.AccessibleName);
                    var visiblePoint = Assert.Single(form.Canvas.Points, pin => pin.Id == point.Id);
                    Assert.Equal((point.MapId, point.X, point.Y), (visiblePoint.MapId, visiblePoint.X, visiblePoint.Y));
                    form.Dialogs().FirstOrDefault(dialog => dialog.Name == "PoiDialog")?.Close();
                }
                var citadel = atlas.Floors.Single(map => map.Instance?.UiMapId == 1611);
                typeof(MapForm).GetMethod("NavigateToMap", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(form, [citadel.Id, false]);
                Assert.Equal(citadel.Id, form.Canvas.Tag);
                var floorArt = Assert.IsType<Bitmap>(form.Canvas.Art);
                Assert.Equal(new Size(1002, 668), floorArt.Size);
                Assert.Equal("World map", form.Canvas.AccessibleName);
                Assert.InRange(floorArt.GetPixel(550, 400).R, 150, 185);
                Assert.DoesNotContain(Descendants(form).OfType<Label>(), label =>
                    label.Visible && label.Text.Contains("Floor artwork · Partial imagery", StringComparison.Ordinal));
                Assert.True(button.Visible);
                button.PerformClick();
                var details = Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Minimap details");
                var previews = details.DropDownItems.Cast<ToolStripMenuItem>().ToArray();
                Assert.Equal(["View 1 of 2", "View 2 of 2", "Floor artwork (partial)"],
                    previews.Select(item => item.Text));
                details.ShowDropDown();
                Assert.All(previews.Take(2), item => Assert.NotNull(item.Image));
                foreach (var item in previews)
                {
                    item.PerformClick();
                    var preview = Assert.Single(form.Dialogs(), dialog => dialog.Name == "MapArtworkPreview");
                    var size = item.Text == "Floor artwork (partial)" ? new Size(1002, 668) : new Size(512, 512);
                    var image = Assert.IsType<Bitmap>(Assert.Single(preview.Controls.OfType<PictureBox>()).Image);
                    Assert.Equal(size, image.Size);
                    if (size == floorArt.Size)
                    {
                        Assert.InRange(image.GetPixel(492, 612).R, 125, 145);
                        Assert.InRange(image.GetPixel(550, 400).R, 15, 25);
                    }
                    Assert.Equal(citadel.Id, form.Canvas.Tag);
                    Assert.Null(form.Canvas.Player);
                    Assert.Equal(1978, Assert.Single(state.AdviceMapPins, pin => pin.Id == spot.Id).MapId);
                    preview.Close();
                }
                showMap.Invoke(form, [1705]);
                var entrancePath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > Torghast - Entrance", entrancePath);
                Assert.Equal(1911, atlas.GeographicMapId(1705));
                Assert.Equal(1705, form.Canvas.Tag);
                Assert.Equal(new Size(1002, 668), form.Canvas.Art?.Size);
                var entrance = Assert.Single(atlas.Maps, map => map.Id == 1705);
                var expanded = Assert.Single(RetailMapImage.TerrainDetails(state, entrance),
                    item => item.Name == "Torghast Entrance · Expanded corridor view");
                using var expandedArt = RetailMapImage.TerrainDetailBackground(state, entrance, expanded);
                var entranceArt = Assert.IsType<Bitmap>(form.Canvas.Art);
                Assert.NotNull(expandedArt);
                Assert.Equal(expandedArt.GetPixel(533, 38), entranceArt.GetPixel(533, 38));
                Assert.True(form.Canvas.View.ContainArtwork);
                var logical = new MapPoint(.43, .28);
                var entrancePixel = form.Canvas.View.Project(logical, 1002, 668);
                Assert.Equal(150 + (200 + 1002 * logical.X - 292) * 702 / 843, entrancePixel.X, 8);
                Assert.Equal(18 + (200 + 668 * logical.Y - 136) * 632 / 759, entrancePixel.Y, 8);
                Assert.Null(form.Canvas.View.Unproject(530, 20, 1002, 668));
                var entrancePoint = Assert.IsType<MapPoint>(form.Canvas.View.Unproject(entrancePixel.X, entrancePixel.Y, 1002, 668));
                Assert.Equal(logical.X, entrancePoint.X, 8);
                Assert.Equal(logical.Y, entrancePoint.Y, 8);
                button.PerformClick();
                Assert.True(Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Entrance minimap").Checked);
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Illustrated entrance").PerformClick();
                Assert.Equal(1911, form.Canvas.Tag);
                Assert.Equal(entrancePath, breadcrumb.AccessibleName);
                Assert.Equal(new Size(1920, 1280), form.Canvas.Art?.Size);
                Assert.Null(form.Canvas.View.ArtworkMapFrame);
                Assert.False(form.Canvas.View.ContainArtwork);
                Assert.Null(form.Canvas.Player);
                button.PerformClick();
                Assert.True(Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Illustrated entrance").Checked);
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Entrance minimap").PerformClick();
                Assert.Equal(1705, form.Canvas.Tag);

                var legacy = Assert.Single(atlas.Maps, map => (map.Instance?.UiMapId ?? map.Id) == 1658);
                typeof(MapForm).GetMethod("NavigateToMap", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(form, [legacy.Id, false]);
                Assert.Equal(legacy.Id, form.Canvas.Tag);
                Assert.Equal("Terrain fragment", form.Canvas.AccessibleName);
                Assert.True(form.Canvas.View.ContainArtwork);
                Assert.Null(form.Canvas.HitTestMap(new Point(120, 120)));
                var legacyArt = Assert.IsType<Bitmap>(form.Canvas.Art);
                button.PerformClick();
                var terrainDetails = Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Terrain details");
                Assert.Single(terrainDetails.DropDownItems.OfType<ToolStripMenuItem>(),
                    item => item.Text == "Torghast · Legacy floor fragment").PerformClick();
                var legacyPreview = Assert.Single(form.Dialogs(), dialog => dialog.Name == "MapArtworkPreview");
                var legacyPreviewArt = Assert.IsType<Bitmap>(Assert.Single(legacyPreview.Controls.OfType<PictureBox>()).Image);
                Assert.Equal(legacyArt.Size, legacyPreviewArt.Size);
                Assert.Equal(legacyPreviewArt.GetPixel(501, 334), legacyArt.GetPixel(501, 334));
                legacyPreview.Close();

                showMap.Invoke(form, [1838]);
                typeof(MapBreadcrumb).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(breadcrumb, [new KeyEventArgs(Keys.Down)]);
                Assert.Single(geographicMenu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Torghast - Map Floor 26")
                    .PerformClick();
                var floorPath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > Torghast - Map Floor 26", floorPath);
                Assert.Equal(1836, atlas.GeographicMapId(1624));
                Assert.Equal(1624, form.Canvas.Tag);
                Assert.InRange(Assert.IsType<Bitmap>(form.Canvas.Art).GetPixel(100, 640).R, 165, 190);
                showMap.Invoke(form, [1836]);
                Assert.Equal(1836, form.Canvas.Tag);
                Assert.InRange(Assert.IsType<Bitmap>(form.Canvas.Art).GetPixel(100, 640).R, 0, 10);
                button.PerformClick();
                Assert.True(Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Client minimap").Checked);
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Illustrated floor").PerformClick();
                Assert.Equal(1624, form.Canvas.Tag);
                Assert.Equal(floorPath, breadcrumb.AccessibleName);
                Assert.InRange(Assert.IsType<Bitmap>(form.Canvas.Art).GetPixel(100, 640).R, 165, 190);
                Assert.Null(form.Canvas.Player);
                button.PerformClick();
                Assert.True(Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Illustrated floor").Checked);
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Client minimap").PerformClick();
                Assert.Equal(1836, form.Canvas.Tag);
                showMap.Invoke(form, [423]);
                var silvershardPath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > Silvershard Mines", silvershardPath);
                var silvershardArt = Assert.IsType<Bitmap>(form.Canvas.Art);
                button.PerformClick();
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "East to North Track").PerformClick();
                var trackPreview = Assert.Single(form.Dialogs(), dialog => dialog.Name == "MapArtworkPreview");
                Assert.Equal(silvershardArt.Size, trackPreview.Controls.OfType<PictureBox>().Single().Image?.Size);
                Assert.Equal(423, form.Canvas.Tag);
                Assert.Equal(silvershardPath, breadcrumb.AccessibleName);
                Assert.Same(silvershardArt, form.Canvas.Art);
                trackPreview.Close();

                foreach (var (warfront, label) in new[]
                         { (943, "High Perch · Horde"), (1044, "Circle of Elements · Alliance") })
                {
                    showMap.Invoke(form, [14]);
                    var path = breadcrumb.AccessibleName;
                    Assert.EndsWith(" > Arathi Highlands", path);
                    var version = Assert.Single(atlas.Versions(14), item => item.MapId == warfront);
                    button.PerformClick();
                    Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == version.Label).PerformClick();
                    Assert.Equal(warfront, form.Canvas.Tag);
                    Assert.Equal(path, breadcrumb.AccessibleName);
                    button.PerformClick();
                    Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == label).PerformClick();
                    var footholdPreview = Assert.Single(form.Dialogs(), dialog => dialog.Name == "MapArtworkPreview");
                    Assert.Equal(new Size(1002, 668), footholdPreview.Controls.OfType<PictureBox>().Single().Image?.Size);
                    Assert.Equal(warfront, form.Canvas.Tag);
                    Assert.Equal(path, breadcrumb.AccessibleName);
                    footholdPreview.Close();
                }

                foreach (var (normal, assault, label) in new[]
                         { (249, 1527, "Aqir assault"), (390, 1530, "Mantid assault") })
                {
                    showMap.Invoke(form, [normal]);
                    var path = breadcrumb.AccessibleName;
                    Assert.Empty(RetailMapImage.ConditionalArtwork(state, atlas.Maps.Single(map => map.Id == normal)));
                    var version = Assert.Single(atlas.Versions(normal), item => item.MapId == assault);
                    button.PerformClick();
                    Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == version.Label).PerformClick();
                    Assert.Equal(assault, form.Canvas.Tag);
                    Assert.Equal(path, breadcrumb.AccessibleName);
                    var zoneArt = form.Canvas.Art;
                    button.PerformClick();
                    Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == label).PerformClick();
                    var assaultPreview = Assert.Single(form.Dialogs(), dialog => dialog.Name == "MapArtworkPreview");
                    Assert.Equal(zoneArt?.Size, assaultPreview.Controls.OfType<PictureBox>().Single().Image?.Size);
                    Assert.Equal(assault, form.Canvas.Tag);
                    Assert.Equal(path, breadcrumb.AccessibleName);
                    Assert.Same(zoneArt, form.Canvas.Art);
                    assaultPreview.Close();
                }

                showMap.Invoke(form, [1536]);
                var maldraxxusPath = breadcrumb.AccessibleName;
                var maldraxxusArt = Assert.IsType<Bitmap>(form.Canvas.Art);
                button.PerformClick();
                var terrainMenu = Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Terrain details");
                Assert.Single(terrainMenu.DropDownItems.OfType<ToolStripMenuItem>(),
                    item => item.Text == "Exoramas · Exterior").PerformClick();
                var exterior = Assert.Single(form.Dialogs(), dialog => dialog.Name == "MapArtworkPreview");
                Assert.Equal(new Size(1002, 668), exterior.Controls.OfType<PictureBox>().Single().Image?.Size);
                Assert.Equal(1536, form.Canvas.Tag);
                Assert.Equal(maldraxxusPath, breadcrumb.AccessibleName);
                Assert.Same(maldraxxusArt, form.Canvas.Art);
                exterior.Close();

                showMap.Invoke(form, [1728]);
                var oubliettePath = breadcrumb.AccessibleName;
                Assert.EndsWith(" > The Runecarver's Oubliette", oubliettePath);
                Assert.Equal(1912, atlas.GeographicMapId(1728));
                Assert.Equal("Model minimap", form.Canvas.AccessibleName);
                button.PerformClick();
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Oubliette illustration").PerformClick();
                Assert.Equal(1912, form.Canvas.Tag);
                Assert.Equal(oubliettePath, breadcrumb.AccessibleName);
                Assert.Equal(new Size(1920, 1280), form.Canvas.Art?.Size);
                Assert.Null(form.Canvas.Player);
                button.PerformClick();
                Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), item => item.Text == "Runecarver model").PerformClick();
                Assert.Equal(1728, form.Canvas.Tag);
                Assert.Equal("Model minimap", form.Canvas.AccessibleName);
                Assert.Equal(1978, Assert.Single(state.AdviceMapPins, pin => pin.Id == spot.Id).MapId);
                showMap.Invoke(form, [947]);
                Assert.False(button.Visible);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); directory.Delete(true); }
    }

    [Fact]
    public void OffsetLabelArrowHasARedHeadAtTheLandAndADarkShadow()
    {
        using var bitmap = new Bitmap(64, 48);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var label = new RectangleF(4, 12, 16, 16);
        MapCanvas.DrawTargetArrow(graphics, label, new(12, 20), 1);
        Assert.Equal(0, bitmap.GetPixel(12, 20).A);
        MapCanvas.DrawTargetArrow(graphics, label, new(52, 20), 1);
        Assert.True(bitmap.GetPixel(30, 20).R > 200);
        Assert.True(bitmap.GetPixel(46, 22).R > 180);
        var shadow = bitmap.GetPixel(30, 22);
        Assert.True(shadow.A > 0 && shadow.R < 60);
        Assert.Equal(0, bitmap.GetPixel(55, 20).A);
    }

    [Fact]
    public void NeighborLandAndCroppedEdgesUseTheViewportWithoutAddingLabels()
    {
        using var canvas = new MapCanvas { Size = new Size(1002, 668), Neighbors = new(1426) };
        Assert.Empty(canvas.MapTargets);
        Assert.Equal(1437, canvas.HitTestMap(new(790, 53))?.MapId);
        Assert.Equal(1427, canvas.HitTestMap(new(620, 553))?.MapId);
        Assert.Equal(1432, canvas.HitTestMap(new(962, 334))?.MapId);
        Assert.Null(canvas.HitTestMap(new(500, 334)));
        Assert.Null(canvas.HitTestMap(new(0, 334)));
        canvas.View.ZoomAt(2, 501, 334, 1002, 668);
        Assert.Null(canvas.HitTestMap(new(950, 334)));
        Assert.Equal(1432, canvas.HitTestMap(new(999, 260))?.MapId);
        // Just south of the three-zone junction, the Badlands outline comes first.
        Assert.Equal(1418, canvas.HitTestMap(new(999, 334))?.MapId);
        Assert.Null(canvas.HitTestMap(new(1002, 334)));
        canvas.View.Fit();
        canvas.Neighbors = new(1432);
        Assert.Equal(1426, canvas.HitTestMap(new(10, 334))?.MapId);
        Assert.Equal(1437, canvas.HitTestMap(new(501, 6))?.MapId);
        Assert.Null(canvas.HitTestMap(new(501, 45)));
        canvas.Neighbors = new(1455);
        Assert.Null(canvas.HitTestMap(new(1, 334)));
    }

    [Fact]
    public void ContinentalSelectionFollowsArtworkAndPreservesCityTargets()
    {
        var hierarchy = MapCatalog.Hierarchy(ContextMerger.Apply(null, ContextTests.Update()));
        using var canvas = new MapCanvas { Size = new Size(1002, 668) };
        foreach (var parent in new[] { 947, 1414, 1415 })
        {
            canvas.MapTargets = hierarchy.Targets(parent).ToList();
            foreach (var target in canvas.MapTargets.Where(t => t.Bounds != null))
            {
                var anchor = target.Kind == "City" ? target.Bounds!.Apply(new(.5, .5))
                    : Assert.IsType<MapSelectionArea>(MapSelectionArea.For(target)).Anchor;
                var point = new Point((int)Math.Round(anchor.X * 1002), (int)Math.Round(anchor.Y * 668));
                Assert.Equal(target.MapId, canvas.HitTestLand(point)?.MapId);
            }
        }
        canvas.MapTargets = hierarchy.Targets(1414).ToList();
        Assert.Equal(1456, canvas.HitTestMap(new(465, 381))?.MapId);
        Assert.Equal(1456, canvas.HitTestLand(new(465, 394))?.MapId);
        Assert.Null(canvas.HitTestLand(new(620, 560)));
        Assert.Equal(1449, canvas.HitTestLand(new(508, 566))?.MapId);
        Assert.Equal(1446, canvas.HitTestLand(new(538, 566))?.MapId);
        canvas.View.ZoomAt(3, 510, 566, canvas.Width, canvas.Height);
        Assert.Equal(1449, canvas.HitTestMap(new(504, 566))?.MapId);
        Assert.Equal(1446, canvas.HitTestMap(new(594, 566))?.MapId);
        Assert.Contains("48–55", MapSelectionArea.Tooltip(hierarchy.Find(1449)!));
        Assert.Equal("Open Thunder Bluff", MapSelectionArea.Tooltip(hierarchy.Find(1456)!));
    }

    [Fact]
    public void CurrentClientTablesProvideCityRegionContinentWorldAndAllBundledRegions()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        var hierarchy = MapCatalog.Hierarchy(state);
        foreach (var (city, region, continent) in new[] { (1453, 1429, 1415), (1454, 1411, 1414),
                     (1455, 1426, 1415), (1456, 1412, 1414), (1457, 1438, 1414), (1458, 1420, 1415) })
        {
            Assert.Equal(region, hierarchy.Find(city)!.ParentMapId);
            Assert.Equal(continent, hierarchy.Find(region)!.ParentMapId);
            Assert.Equal(947, hierarchy.Find(continent)!.ParentMapId);
            var origin = new MapPoint(.43, .57);
            var world = hierarchy.Project(origin, city, 947)!;
            var roundTrip = hierarchy.Project(world, 947, city)!;
            Assert.Equal(origin.X, roundTrip.X, 10); Assert.Equal(origin.Y, roundTrip.Y, 10);
            Assert.Contains(hierarchy.Targets(continent), m => m.MapId == city);
        }
        foreach (var map in MapCatalog.Maps.Where(m => m.Id != 947)) Assert.NotNull(hierarchy.Find(map.Id));
        Assert.Null(hierarchy.Project(new(.5, .5), 2521, 947)); // No client world placement for this separate map.
        Assert.Contains(hierarchy.Targets(947), m => m.MapId == 2521 && m.Bounds is null);
        Assert.Null(MapCatalog.Hierarchy(state with { Sections = [] }).Find(1455));
        var otherBuild = ContextMerger.Apply(null, ContextTests.Update());
        otherBuild.Sections["client"].Data!["build"] = "99999";
        Assert.NotNull(MapCatalog.Hierarchy(otherBuild).Find(1455));
    }

    [Fact]
    public void RoutesProjectAcrossAncestorsAndClipWithoutJoiningUnseenExcursions()
    {
        var hierarchy = new MapHierarchy([new(1, null, "World", null),
            new(2, 1, "Region", new(.2, .3, .4, .4)), new(3, 2, "City", new(.25, .25, .5, .5))]);
        var route = new MapPoi("route", 3, "Sourced road", "Route", .2, .4, "Fixture",
            Geometry: "Path", ShapePoints: [new(.2, .4), new(.8, .6)], RouteDestination: true);
        var world = Assert.Single(hierarchy.Routes([route], 1));
        Assert.Equal(1, world.MapId); Assert.False(world.RouteDestination); Assert.True(world.Valid);
        Assert.Equal(.34, world.ShapePoints![0].X, 10); Assert.Equal(.48, world.ShapePoints[0].Y, 10);
        Assert.Equal(route, Assert.Single(hierarchy.Routes([route], 3)));
        var excursion = route with { MapId = 2, ShapePoints = [new(.3, .4), new(.9, .4), new(.9, .6), new(.3, .6)] };
        var fragments = hierarchy.Routes([excursion], 3).ToList();
        Assert.Equal(2, fragments.Count); Assert.All(fragments, p => Assert.True(p.Valid));
        Assert.Equal(1, fragments[0].ShapePoints![^1].X); Assert.Equal(1, fragments[1].ShapePoints![0].X);
        Assert.Empty(hierarchy.Routes([route], 99));
        var overlap = new MapHierarchy([new(1, null, "World", null),
            new(2, 1, "Region", new(.2, .3, .4, .4)), new(3, 1, "Region", new(.2, .3, .4, .4))]);
        Assert.Empty(overlap.Routes([route with { MapId = 2 }], 3));
        Assert.Single(overlap.Routes([route with { MapId = 2 }], 1));
        Assert.Null(hierarchy.VisiblePosition(new(.1, .1), 2, 3));
        Assert.Null(new MapHierarchy([new(1, 2, "A", new(0, 0, 1, 1)), new(2, 1, "B", new(0, 0, 1, 1))])
            .Project(new(.5, .5), 1, 99));
    }

    [Fact]
    public void ActualMouseNavigationAndPlayerButtonKeepBrowsingLocalAndRestorePlayerMap()
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-map-navigation-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var state = ContextMerger.Apply(null, ContextTests.Update()) with
                { Telemetry = new("available", now, new() { ["mapId"] = 1455, ["x"] = .2, ["y"] = .3 }) };
                using var form = new MapForm(() => [state], directory, state.CharacterId) { Opacity = 0, ShowInTaskbar = false };
                form.Show(); form.PerformLayout();
                var canvas = form.Canvas;
                void Mouse(string method, MouseButtons button, Point point) => typeof(MapCanvas)
                    .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(canvas,
                        [new MouseEventArgs(button, 1, point.X, point.Y, 0)]);
                void Right() => Mouse("OnMouseUp", MouseButtons.Right, new(400, 300));
                void Open(int id)
                {
                    var target = canvas.MapTargets.Single(t => t.MapId == id);
                    var bounds = target.Bounds!;
                    var pixel = canvas.View.Project(bounds.Apply(new(.5, .5)), canvas.Width, canvas.Height);
                    var point = new Point((int)Math.Round(pixel.X), (int)Math.Round(pixel.Y));
                    Assert.Equal(id, canvas.HitTestMap(point)!.MapId);
                    Mouse("OnMouseDown", MouseButtons.Left, point); Mouse("OnMouseUp", MouseButtons.Left, point);
                    Assert.Equal(id, canvas.Tag);
                }
                Assert.Equal(1455, canvas.Tag);
                Right(); Assert.Equal(1426, canvas.Tag); Assert.NotNull(canvas.Player);
                void Neighbor(int id, int x)
                {
                    // A POI can cover the edge midpoint at smaller viewport sizes and takes click priority.
                    var point = Enumerable.Range(0, canvas.Height)
                        .OrderBy(y => Math.Abs(y - canvas.Height / 2))
                        .Select(y => new Point(x, y))
                        .First(p => canvas.HitTest(p) is null && canvas.HitTestTravel(p) is null
                            && canvas.HitTestMap(p)?.MapId == id);
                    Mouse("OnMouseMove", MouseButtons.None, point);
                    Assert.Equal(Cursors.Hand, canvas.Cursor);
                    Assert.DoesNotContain(canvas.MapTargets, t => t.MapId == id);
                    Mouse("OnMouseDown", MouseButtons.Left, point);
                    Mouse("OnMouseUp", MouseButtons.Left, point);
                    Assert.Equal(id, canvas.Tag);
                    Assert.NotEqual(Cursors.Hand, canvas.Cursor);
                }
                Neighbor(1432, canvas.Width - 3);
                Neighbor(1426, 3);
                Right(); Assert.Equal(1415, canvas.Tag);
                Right(); Assert.Equal(947, canvas.Tag);
                Right(); Assert.Equal(947, canvas.Tag);
                Open(1415); Open(1426); Open(1455);
                Right(); Right();
                Assert.False(new SqliteMapPreferencesStore(directory).Read(state.CharacterId)!.FollowPlayer);
                typeof(MapForm).GetMethod("RefreshMap", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
                Assert.Equal(1415, canvas.Tag);
                Open(1455); // A major city can also be opened directly on its continent.
                Right(); Right();
                var button = Descendants(form).OfType<Button>().Single(b => b.Name == "PlayerLocation");
                Assert.True(button.Visible);
                button.PerformClick();
                Assert.False(button.Visible);
                var path = Descendants(form).OfType<MapBreadcrumb>().Single();
                Assert.True(path.Visible);
                Assert.Equal("Forever > Azeroth > Eastern Kingdoms > Dun Morogh > Ironforge", path.AccessibleName);
                void Press(Keys key) => typeof(MapBreadcrumb).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(path, [new KeyEventArgs(key)]);
                // Hidden ancestors are added to the menu on narrow screens.
                path.MinimumSize = new(1100, 0);
                form.PerformLayout();
                Press(Keys.Left);
                Press(Keys.Left);
                Press(Keys.Down);
                var menu = (ContextMenuStrip)typeof(MapBreadcrumb).GetField("menu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(path)!;
                Assert.Equal(new[] { "Eastern Kingdoms", "Kalimdor", "Zephras Isle" },
                    menu.Items.OfType<ToolStripMenuItem>().Select(item => item.Text));
                menu.Close();
                Assert.False(button.Visible);
                Press(Keys.Right);
                Press(Keys.Down);
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Elwynn Forest").PerformClick();
                Assert.Equal(1429, canvas.Tag);
                Assert.EndsWith("Elwynn Forest", path.AccessibleName);
                Press(Keys.Down);
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "Stormwind City").PerformClick();
                Assert.Equal(1453, canvas.Tag);
                Assert.Equal("Forever > Azeroth > Eastern Kingdoms > Elwynn Forest > Stormwind City", path.AccessibleName);
                Assert.True(button.Visible);
                Press(Keys.Left); Press(Keys.Left); Press(Keys.Left); Press(Keys.Enter);
                Assert.Equal(947, canvas.Tag);
                button.PerformClick();
                Assert.False(button.Visible);
                Assert.Equal(1455, canvas.Tag); Assert.Equal(new MapPoint(.2, .3), canvas.Player);
                // Reset fits the artwork, then pans only as needed to keep the player in view.
                var expected = new MapViewport();
                expected.KeepPlayerVisible(new(.2, .3), canvas.Width, canvas.Height);
                Assert.Equal(expected.Rectangle(canvas.Width, canvas.Height),
                    canvas.View.Rectangle(canvas.Width, canvas.Height));
                Assert.True(new SqliteMapPreferencesStore(directory).Read(state.CharacterId)!.FollowPlayer);
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } preview)
                {
                    Directory.CreateDirectory(preview);
                    foreach (var name in new[] { "city", "region", "continent", "world" })
                    {
                        using var bitmap = new Bitmap(form.Width, form.Height);
                        form.DrawToBitmap(bitmap, new(Point.Empty, form.Size));
                        bitmap.Save(Path.Combine(preview, "map-navigation-" + name + ".png"));
                        Right();
                    }
                }
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("available")]
    [InlineData("unavailable")]
    [InlineData("missing")]
    public void ParentBrowsingWorksWithoutProjectionMetadataAndOverTravelCaptions(string clientStatus)
    {
        Exception? failure = null;
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-parent-browsing-" + Guid.NewGuid());
        var thread = new Thread(() =>
        {
            try
            {
                var state = ContextMerger.Apply(null, ContextTests.Update()) with
                { Telemetry = new("available", 1000, new() { ["mapId"] = 1453, ["x"] = .2, ["y"] = .3 }) };
                state.Sections["client"].Data!["build"] = "99999";
                if (clientStatus == "missing") state.Sections.Remove("client");
                else state.Sections["client"] = state.Sections["client"] with { Status = clientStatus };
                using var form = new MapForm(() => [state], directory, state.CharacterId, useLocalRouting: false)
                    { Opacity = 0, ShowInTaskbar = false };
                form.Show(); form.PerformLayout();
                var canvas = form.Canvas;
                var title = (Label)typeof(MapForm).GetField("mapTitle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(form)!;
                Assert.Equal(1453, canvas.Tag);
                Assert.Empty(title.Text);
                Assert.Contains("Right-click: Elwynn Forest", title.AccessibleName);
                if (clientStatus != "available")
                {
                    Assert.Null(MapCatalog.Hierarchy(state).Find(1453));
                    Assert.Null(MapCatalog.Hierarchy(state).Project(new(.2, .3), 1453, 1429));
                }
                canvas.TravelNotes = [new("fixture", "Sail to arrival", new(.5, .5), "Boat", 1439)];
                var caption = Assert.Single(canvas.TravelLabels).Bounds;
                var click = new Point(caption.Left + 3, caption.Top + 3);
                void Right()
                {
                    foreach (var method in new[] { "OnMouseDown", "OnMouseUp" }) typeof(MapCanvas)
                        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(canvas,
                            [new MouseEventArgs(MouseButtons.Right, 1, click.X, click.Y, 0)]);
                }
                Right(); Assert.Equal(1429, canvas.Tag);
                if (clientStatus != "available") Assert.Null(canvas.Player); // Browsing does not authorize cross-map projection.
                typeof(MapForm).GetMethod("RefreshMap", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null);
                Assert.Equal(1429, canvas.Tag);
                var menu = form.ViewItem("Map");
                menu.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "Parent map (right-click)").PerformClick();
                Assert.Equal(1415, canvas.Tag);
                Right(); Assert.Equal(947, canvas.Tag);
                Right(); Assert.Equal(947, canvas.Tag);
                Assert.Empty(title.Text);
                Assert.DoesNotContain("Right-click:", title.AccessibleName);
                Assert.False(new SqliteMapPreferencesStore(directory).Read(state.CharacterId)!.FollowPlayer);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join();
        try { Assert.Null(failure); }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>()
        .SelectMany(c => new[] { c }.Concat(Descendants(c)));
}
