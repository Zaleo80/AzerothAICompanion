using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class RetailSeparationTests
{
    [Fact]
    public void TerrainIsExactBuildAndNeverBridgesMissingRoads()
    {
        var state = RetailTests.State();
        var roads = Assert.IsType<RetailRoads>(RetailRoads.For(state,37));
        Assert.Null(RetailRoads.For(RetailTests.State(false),37));
        Assert.NotNull(RetailRoads.For(state,84));
        Assert.Null(RetailRoads.For(state,38));
        Assert.Null(RetailRoads.For(state,946));
        state.Sections["client"].Data!["build"]="71587";
        Assert.Null(RetailRoads.For(state,37));
        var region = Assert.Single(roads.Regions);
        RetailRoads.Cell At(int x,int y) => region.At(x,y);
        // The original height sample is a test fixture only.
        var vendor = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "game-fixtures.txt")).Trim();
        using var pilot = File.OpenRead(Path.Combine(vendor, "retail", "roads-37.json"));
        using var json = System.Text.Json.JsonDocument.Parse(pilot);
        var heights = json.RootElement.GetProperty("cells").EnumerateArray()
            .ToDictionary(c => (c[0].GetInt32(),c[1].GetInt32()),c => c[2].GetInt32());
        var start = At(4321,6399);
        var path = roads.Route(start,At(4032,6298));
        Assert.True(path.Count >= 290);
        Assert.All(path.Zip(path.Skip(1)), pair =>
        {
            Assert.InRange(Math.Abs(pair.First.X-pair.Second.X),0,1);
            Assert.InRange(Math.Abs(pair.First.Y-pair.Second.Y),0,1);
            var a = pair.First;
            var b = pair.Second;
            Assert.Equal(1,Math.Abs(a.X-b.X)+Math.Abs(a.Y-b.Y));
            Assert.True(a.Painted && b.Painted);
            int flags = region.Data.Value.Flags(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y));
            Assert.NotEqual(0,flags & (a.Y == b.Y ? 4 : 8));
            if (heights.TryGetValue((a.X,a.Y),out int first) && heights.TryGetValue((b.X,b.Y),out int second))
                Assert.InRange(Math.Abs(first-second),0,250);
        });
        Assert.True(path.Count(c => heights.ContainsKey((c.X,c.Y))) >= 290);
        Assert.Empty(roads.Route(start,At(4480,6410)));
        Assert.Null(roads.Nearest(new(0,0)));
    }

    [Fact]
    public void EveryCoveredOutdoorMapHasAnActualPathOnItsOwnGrid()
    {
        var state = RetailTests.State();
        var worlds = new HashSet<int>();
        var covered = new HashSet<int>();
        var hundredYards = new HashSet<int>();
        foreach (var map in RetailAtlas.For(state).World)
        {
            if (RetailRoads.For(state,map.Id) is not { } roads) continue;
            foreach (var region in roads.Regions)
            {
                var cell = Linked(region);
                var next = region.At(cell.X+1,cell.Y);
                Assert.True(cell.Position.Valid && next.Position.Valid);
                Assert.Equal(new[] { cell,next },roads.Route(cell,next,true));
                Assert.Equal(new[] { next,cell },roads.Route(next,cell,true));
                if (!hundredYards.Contains(map.Id) && StraightSegment(region) is { } segment)
                {
                    var path = roads.Route(segment.From,segment.To,true);
                    Assert.True(path.Count >= 25);
                    Assert.Equal(segment.From,path[0]);
                    Assert.Equal(segment.To,path[^1]);
                    hundredYards.Add(map.Id);
                }
                worlds.Add(region.World);
                covered.Add(map.Id);
            }
        }
        Assert.Equal(40,worlds.Count);
        Assert.Equal(208,covered.Count);
        Assert.True(hundredYards.Count >= 206);
    }

    // Exercise at least 100 yards when the terrain has a straight run of 24 edges.
    private static (RetailRoads.Cell From,RetailRoads.Cell To)? StraightSegment(RetailRoads.Frame region)
    {
        var grid = region.Data.Value;
        foreach (var (tx,ty) in grid.Tiles())
        for (int y = Math.Max(ty,region.Top); y <= Math.Min(ty+127,region.Bottom); y++)
        for (int x = Math.Max(tx,region.Left); x <= Math.Min(tx+127,region.Right); x++)
        {
            if (x+24 <= region.Right)
            {
                int i = 0;
                while (i < 24 && (grid.Flags(x+i,y)&4) != 0) i++;
                if (i == 24) return (region.At(x,y),region.At(x+24,y));
            }
            if (y+24 <= region.Bottom)
            {
                int i = 0;
                while (i < 24 && (grid.Flags(x,y+i)&8) != 0) i++;
                if (i == 24) return (region.At(x,y),region.At(x,y+24));
            }
        }
        return null;
    }

    [Theory]
    [InlineData(12,1)]
    [InlineData(13,0)]
    [InlineData(101,530)]
    [InlineData(113,571)]
    [InlineData(424,870)]
    [InlineData(572,1116)]
    [InlineData(619,1220)]
    [InlineData(875,1642)]
    [InlineData(876,1643)]
    [InlineData(1550,2222)]
    [InlineData(1978,2444)]
    [InlineData(2371,2738)]
    [InlineData(2566,2858)]
    [InlineData(2215,2601)]
    [InlineData(882,1669)]
    [InlineData(2274,2552)]
    [InlineData(2274,2601)]
    public void EachContinentUsesItsOwnMainlineGrid(int map, int world)
    {
        var roads = Assert.IsType<RetailRoads>(RetailRoads.For(RetailTests.State(),map));
        var region = roads.Regions.First(r => r.World == world);
        var cell = Linked(region);
        var next = region.At(cell.X+1,cell.Y);
        Assert.Equal(2,roads.Route(cell,next,true).Count);
        Assert.Empty(roads.Route(cell,next with { Position = new(-1,-1) },true));
        Assert.Throws<OperationCanceledException>(() => roads.Route(cell,next,true,new(true)));
        Assert.Null(RetailRoads.For(RetailTests.State(false),map));
    }

    private static RetailRoads.Cell Linked(RetailRoads.Frame region)
    {
        var grid = region.Data.Value;
        foreach (var (tx,ty) in grid.Tiles())
        for (int y = Math.Max(ty,region.Top); y <= Math.Min(ty+127,region.Bottom); y++)
        for (int x = Math.Max(tx,region.Left); x <= Math.Min(tx+127,region.Right-1); x++)
            if ((grid.Flags(x,y)&5) == 5) return region.At(x,y);
        throw new InvalidDataException("Missing linked terrain");
    }

    [Fact]
    public void InsetWorldsAndTerrainNeverBecomeRoadConnections()
    {
        var state = RetailTests.State();
        var overview = RetailRoads.For(state,2274)!;
        var regions = overview.Regions.ToArray();
        Assert.NotEqual(regions[0].World,regions[1].World);
        Assert.Empty(overview.Route(Linked(regions[0]),Linked(regions[1]),true));
        var dragon = RetailRoads.For(state,1978)!;
        var cell = Linked(Assert.Single(dragon.Regions));
        Assert.Equal(cell,dragon.Nearest(cell.Position,true));
        Assert.False(cell.Painted);
        Assert.Empty(dragon.Route(cell,cell));
        Assert.Contains(dragon.Overlay(256,160,default),pixel => pixel != 0);
        Assert.Throws<OperationCanceledException>(() => dragon.Overlay(256,160,new(true)));
    }

    [Fact]
    public void CrossingsRespectCharacterAndDoNotDrawStraightLines()
    {
        var state = RetailTests.State();
        var atlas = RetailAtlas.For(state);
        var pin = atlas.World.Single(m=>m.Id == 84).Points.Single(p=>p.Id=="retail:STORMWIND_PORTAL_ROOM_LOWER");
        Assert.Empty(atlas.WalksFrom(pin,state));
        state.Sections["character"].Data!["faction"]="Alliance";
        Assert.Contains(atlas.WalksFrom(pin,state), p => p.Count > 1);
        Assert.Empty(atlas.WalksFrom(pin,RetailTests.State(false)));
        Assert.DoesNotContain(TravelMapPage.Create(pin,state,[]).SelectMany(p=>p.Lines),
            line => line.To == "retail:STORMWIND_MAGE_TOWER_ENTRANCE");
    }

    [Fact]
    public void BundledInstanceFloorsHaveExactJournalAndArtIdentity()
    {
        var atlas=RetailAtlas.For(RetailTests.State());
        int[] ids=[2494,2497,2498,2499,2529,2530,2533,2534,2588,2589,2590,2606,2607,2608,2609,2610];
        foreach(var id in ids)
        {
            var floor = Assert.Single(atlas.Floors,f=>f.Instance?.UiMapId==id);
            using var image = RetailMapImage.InstanceBackground(atlas,floor);
            Assert.NotNull(image);
            Assert.Equal(1002,image.Width);
            Assert.Equal(668,image.Height);
        }
        Assert.Null(RetailMapImage.InstanceBackground(atlas,atlas.World.First()));
    }

    [Fact]
    public async Task PlayerStrategiesAreScopedEvenWithTheSameLocalDatabase()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var store=new SqliteCharacterStore(root.FullName);
            var forever=await store.LoadPlayerStrategyAsync(default);
            var retail=await store.LoadPlayerStrategyAsync(default,true);
            Assert.NotEqual(forever.Id,retail.Id);
            await store.SavePlayerStrategyAsync(retail with {Version=1,Description="Retail only"},0,default);
            Assert.Equal("Retail only",(await store.LoadPlayerStrategyAsync(default,true)).Description);
            Assert.Equal(forever,await store.LoadPlayerStrategyAsync(default));
            await Assert.ThrowsAsync<ProtocolException>(()=>store.SaveStrategicStateAsync(
                RetailTests.State(), forever with { Version=1 },0,default));
        }
        finally {root.Delete(true);}
    }

    [Theory]
    [InlineData(true,"https://www.wowhead.com/de/forever/quest=7")]
    [InlineData(true,"https://nether.wowhead.com/tooltip/item/7?dataEnv=16")]
    [InlineData(false,"https://wago.tools/db2/UiMap?build=12.1.7.71586")]
    [InlineData(false,"https://thesaltybobber.com/data/catch-tables-retail.json")]
    [InlineData(true,"https://github.com/tr0tsky0/Mapzeroth/tree/main/Data/Forever")]
    public void ConflictingSourceIsRejectedInBothDirections(bool retail,string url)
    {
        Assert.True(GameProduct.ConflictingSource(new(url),retail));
        Assert.False(GameProduct.ConflictingSource(new(url),!retail));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MismatchedObservationsAndReferencesDoNotEnterTheOtherProduct(bool retail)
    {
        var state = RetailTests.State(retail);
        var current = SqliteKnowledgeStore.ClientKey(state)!;
        var other = SqliteKnowledgeStore.ClientKey(RetailTests.State(!retail))!;
        var foreignSource = GameProduct.Wowhead(!retail) + "quest=1";
        var snapshot = new GameDataSnapshot([
            new("pois","valid","Same edition",new {},new("fixture",current)),
            new("pois","same-id","Different edition",new {},new("fixture",other)),
            new("pois","wrong-url","Mislabelled",new {},new("fixture",current,
                Sources:[new(foreignSource,"",100)]))
        ],current,100);
        Assert.Equal("valid", Assert.Single(snapshot.Rows).Id);
        Assert.Empty(WorldProgress.Network(state,FlightReferences.For(RetailTests.State(!retail))).Eligible);
        state.Sections["travel"] = new("available",100,new()
        {
            ["clientKey"] = current,
            ["fares"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["sourceClientKey"] = other })
        });
        var update = new ContextUpdate(1,"snapshot",state.CharacterId,"one","batch",0,1,100,state.Sections,[]);
        Assert.Throws<ProtocolException>(() => ContextMerger.Apply(null,update));
        Assert.Throws<ProtocolException>(() => GameProduct.ResearchContext(state));
    }

    [Fact]
    public void EveryPublicRecordHasAnExplicitEditionEvenWhenPublisherBuildIsUnknown()
    {
        var retail = RetailTests.State();
        var forever = RetailTests.State(false);
        var retailRecords = GameDataReferenceCatalog.Capture(retail,"").ToList();
        Assert.NotEmpty(retailRecords);
        Assert.All(retailRecords, r => Assert.Equal("Retail", r.Provenance.SourceEdition));
        var unknown = new GameDataRecord("pois","ambiguous","Ambiguous",new {},new("Unknown publisher"));
        Assert.Empty(new GameDataSnapshot([unknown], RetailAtlas.Client,100).Rows);
        Assert.Empty(new GameDataSnapshot([unknown], SqliteKnowledgeStore.ClientKey(forever),100).Rows);
        Assert.Empty(new GameDataSnapshot(retailRecords, null,100).Rows);
        Assert.Empty(new GameDataSnapshot(retailRecords,SqliteKnowledgeStore.ClientKey(forever),100).Rows);
        var general = new CharacterState { CharacterId = ObservationEngine.GeneralChat };
        Assert.Empty(GameDataReferenceCatalog.Capture(general,""));
        Assert.Empty(GameDataReferences.Capture(general));
    }

    [Fact]
    public void OptionalMatFinderArchiveRejectsUnreviewedData()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var bad=Path.Combine(root.FullName,"other.zip");
            File.WriteAllBytes(bad,new byte[856827]);
            Assert.Throws<InvalidDataException>(()=>RetailMaterials.Import(root.FullName,bad));
            var state=RetailTests.State();
            var atlas=RetailAtlas.For(state);
            Assert.Empty(RetailMaterials.Load(root.FullName,atlas));
            if (Environment.GetEnvironmentVariable("RETAIL_MATFINDER_FIXTURE") is not {} path) return;
            RetailMaterials.Import(root.FullName,path);
            var data=RetailMaterials.Load(root.FullName,atlas);
            Assert.Contains(data,e=>e.Kind=="Mining");
            Assert.Contains(data,e=>e.Kind=="Herbalism" && e.MapId==2395);
            Assert.Contains(data,e=>e.Kind=="Fishing" && e.MapId==2395 && e.ReportedPercent>0);
            Assert.Contains(data,e=>e.Kind=="Fishing" && e.ObjectId>0);
            Assert.Empty(RetailMaterials.Records(root.FullName,RetailTests.State(false),atlas));
            Assert.All(RetailMaterials.Records(root.FullName,state,atlas),r=>Assert.Equal("fishing",r.Dataset));
            Assert.Equal(3768,data.Count(e=>e.Kind=="Mining"));
            Assert.Equal(1645,data.Count(e=>e.Kind=="Herbalism"));
            Assert.Equal(1287,data.Count(e=>e.Kind=="Fishing" && e.ReportedPercent.HasValue));
            Assert.Equal(259,data.Count(e=>e.Kind=="Fishing" && e.ObjectId.HasValue));
        }
        finally {root.Delete(true);}
    }
}
