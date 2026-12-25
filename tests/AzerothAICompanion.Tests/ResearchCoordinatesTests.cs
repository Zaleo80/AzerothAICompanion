using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ResearchCoordinatesTests
{
    private static readonly MapPoi Area = new("area", 1431, "Stranglethorn Vale tiger search area",
        "Enemy", .46, .1689, "Research", "https://example.org/place", QuestId: 186, Geometry: "Area", Radius: .02);

    [Fact]
    public void ContradictoryLegacyAreaCannotReturnThroughSavedResearch()
    {
        var state = RetailTests.State(false);
        var valid = Area with { Id = "correct", MapId = 1434 };
        var key = SqliteKnowledgeStore.ClientKey(state)!;
        state = state with { AdviceMapPins = [Area, valid], Research = [
            new(key,100,200,Area,OwnerCharacterId:state.CharacterId),
            new(key,100,200,valid,OwnerCharacterId:state.CharacterId)] };
        Assert.Equal(valid, Assert.Single(ResearchMapPins.ForPlan(state, 110)));
        Assert.Equal(2, state.Research.Count);
    }

    [Fact]
    public void NamedFrameAppliesToGenericPointsAndCannotCrossEditions()
    {
        var forever = RetailTests.State(false);
        var retail = RetailTests.State();
        var point = new MapPoi("p",1431,"Meeting point","Landmark",.3,.4,"Research")
            { SourceMapName = "Duskwood" };
        Assert.True(ResearchCoordinates.Accepts(forever, point));
        Assert.False(ResearchCoordinates.Accepts(forever, point with { MapId = 1434 }));
        Assert.False(ResearchCoordinates.Accepts(retail, point));
        var zone = RetailAtlas.For(retail).WorldLinks.First(m => m.MapId == 37);
        var other = point with { MapId = zone.MapId, SourceMapName = zone.Name };
        Assert.True(ResearchCoordinates.Accepts(retail, other));
        Assert.False(ResearchCoordinates.Accepts(forever, other));
        Assert.False(ResearchCoordinates.Accepts(new(), point));
        Assert.False(ResearchCoordinates.Accepts(forever, point with { X = 1.1 }));
        Assert.True(ResearchCoordinates.Accepts(forever, point with { Name = "Road to Stranglethorn Vale" }));
    }
}
