using AzerothAICompanion.Core;
using AzerothAICompanion.Bridge;

namespace AzerothAICompanion.Tests;

public sealed class ReviewedMapReferenceTests
{
    [Fact]
    public void CurrentReviewedBuildShowsEligibleBoatsAndLinksWithoutCertifyingOldTerrain()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        state.Sections["client"].Data!["build"]="71309";
        state.Sections["character"].Data!["faction"]="Alliance";
        var boats=TransportMapReferences.MapPoints(state,1439).Where(point=>point.Category=="Boat").ToList();
        Assert.Equal(3,boats.Count);
        Assert.All(boats,point=>
        {
            Assert.True(MapRelevance.Includes(point,state));Assert.Contains("71309",point.SourceUrl);
            Assert.NotEmpty(TransportMapReferences.Destinations(point,state));
        });
        Assert.True(LocalTerrain.Available(state));Assert.Contains(NavigationPlanner.Access(state),token=>token.StartsWith("portal:fixed:"));
        Assert.Equal(1414,MapCatalog.Hierarchy(state).Find(1439)!.ParentMapId);
        Assert.Contains(TransportMapReferences.MapPoints(state,1414),point=>point.Id=="spf:dock:24");
        state.Sections["character"].Data!["faction"]="Horde";
        Assert.All(boats,point=>Assert.False(MapRelevance.Includes(point,state)));
        Assert.Contains(TransportMapReferences.MapPoints(state,1413),point=>point.Id=="spf:dock:1"&&MapRelevance.Includes(point,state));
        state.Sections["client"].Data!["build"]="71310";
        Assert.NotEmpty(TransportMapReferences.MapPoints(state,1439));Assert.True(LocalTerrain.Available(state));
        Assert.NotNull(MapCatalog.Hierarchy(state).Find(1439));
        Assert.Equal("",PublicReferenceVersions.MapNotice(state,LocalTerrain.Client));
        state.Sections["client"].Data!["version"]="1.61.0";
        Assert.True(LocalTerrain.Available(state));Assert.NotEmpty(TransportMapReferences.MapPoints(state,1439));
        Assert.Contains("needs updating",PublicReferenceVersions.MapNotice(state,LocalTerrain.Client));
    }
}
