using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class TravelComparisonTests
{
    private const long Now = 1000;
    private static readonly PlayerMapSnapshot Roost = new(84,"City",new(.70943,.72592),null,Now,[],"");
    private static readonly PlayerMapSnapshot Camp = new(1442,"Camp",new(.3709,.0784),null,Now,[],"");

    private static CharacterState Rider()
    {
        var state = AdviceTravelContinuityTests.Trip(true,(84,"Training court",.812,.66));
        state.Sections["mounts"] = new("partial",Now,new()
        {
            ["clientKey"]=RetailAtlas.Client,
            ["collected"]=new JsonArray(new JsonObject {["id"]=7,["active"]=true,["usable"]=true})
        });
        state.Sections["travel"] = new("partial",Now,new()
        {
            ["clientKey"]=RetailAtlas.Client,
            ["transport"]=new JsonObject {["onTaxi"]=false,["inVehicle"]=false},
            ["flightArea"]=new JsonObject {["mapId"]=84,["advanced"]=true,["unlocked"]=true,["steady"]=false},
            ["riding"]=new JsonObject {["mapId"]=84,["observedAt"]=Now,["outdoors"]=true,["mounted"]=true,
                ["equipmentItemId"]=99,["onDryLand"]=true,["runSpeed"]=14}
        });
        return state with {AssessedSections=new(state.Sections)};
    }

    [Fact]
    public void UsableMountAndAreaUnlockDoNotGrantFlightOrWaterWalking()
    {
        var state=Rider();
        var result=TravelComparison.Compare(state,Roost,Now);
        Assert.Equal(1,result.Profile!.Journal!.ReportedUsable);
        Assert.True(result.Profile.Mobility.AdvancedArea);
        Assert.True(result.Profile.Mobility.SkyridingUnlocked);
        Assert.False(result.Profile.Mobility.SteadyArea);
        Assert.Null(result.Profile.Mobility.AirSpeed);
        Assert.Equal(14,result.Profile.Mobility.GroundSpeed);
        Assert.Equal(99,result.Profile.Mobility.EquipmentItemId);
        Assert.Contains(result.Selected.Segments,s=>s.Mode=="Mount");
        var walk=Assert.Single(result.Alternatives);
        Assert.Equal("OnFoot",walk.Variant);
        Assert.All(walk.Segments,s=>Assert.Equal("Walk",s.Mode));
        Assert.True(walk.ExtraSeconds>0);
        Assert.Equal(walk.TotalSeconds-result.Selected.TotalSeconds,walk.ExtraSeconds);
        Assert.Equal(LocalNavigationPlanner.Build(state,Roost,Now).Route.Seconds,result.Selected.TotalSeconds);

        var snapshot=Roost with {ObservedAt=Now-121};
        var expired=TravelInputs.Capture(state,snapshot,Now,false).Describe(state,snapshot,Now);
        Assert.Null(expired.Mobility.GroundSpeed);
        Assert.Null(expired.Mobility.AdvancedArea);
        Assert.Null(expired.Mobility.EquipmentItemId);
        var switched=RetailTests.State(false);
        foreach (var section in new[]{"travel","mounts"}) switched.Sections[section]=state.Sections[section];
        var other=TravelInputs.Capture(switched,Roost,Now,false).Describe(switched,Roost,Now);
        Assert.Null(other.Journal);
        Assert.Null(other.Mobility.GroundSpeed);
        Assert.Null(other.Mobility.SkyridingUnlocked);
    }

    [Fact]
    public void VerifiedFlightHasSeparateWalkingAndGroundAlternatives()
    {
        var state=Rider();
        state.Sections["travel"].Data!["riding"]!["flight"]=new JsonObject {["mountId"]=7,["active"]=true,
            ["unlocked"]=true,["canGlide"]=true,["usable"]=true,["advanced"]=true};
        var result=TravelComparison.Compare(state,Roost,Now);
        Assert.Equal("Skyriding",result.Profile!.Mobility.FlightStyle);
        Assert.Contains(result.Selected.Segments,s=>s.Mode=="PersonalFlight");
        var ground=Assert.Single(result.Alternatives,a=>a.Variant=="WithoutPersonalFlight");
        Assert.Contains(ground.Segments,s=>s.Mode=="Mount");
        Assert.DoesNotContain(ground.Segments,s=>s.Mode=="PersonalFlight");
        Assert.True(ground.ExtraSeconds>0);
        Assert.Contains(result.Alternatives,a=>a.Variant=="OnFoot" && a.TotalSeconds>ground.TotalSeconds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TaxiComparisonUsesTheSameBudgetAndDoesNotConvertMissingPricesToZero(bool quoted)
    {
        var state=HearthstoneNavigationTests.NativeState(1000,900);
        if (!quoted) state.TravelKnowledge!.Fares.Clear();
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var result=TravelComparison.Compare(state,Camp,Now);
        Assert.Equal(100,result.Profile!.SpendableCopper);
        Assert.Equal(900,result.Profile.ReservedCopper);
        Assert.Equal(2,result.Profile.LearnedFlights.Length);
        Assert.True(result.Profile.HasSourcedBindLanding);
        Assert.Contains(result.Selected.Segments,s=>s.Mode=="Hearthstone");
        Assert.Contains(result.Selected.Segments,s=>s.Mode=="Flight");
        Assert.Equal(!quoted,result.Selected.HasUnknownFare);
        Assert.Equal(quoted ? 100L : (long?)null,result.Selected.TotalCopper);
        Assert.Equal(quoted ? null : (long?)100,result.Selected.EstimatedMinimumCopper);
        Assert.Equal(quoted ? null : (long?)500,result.Selected.EstimatedMaximumCopper);
        var free=Assert.Single(result.Alternatives,a=>a.Variant=="KnownFree");
        Assert.All(free.Segments,s=>Assert.Equal(0,s.FareCopper));
        Assert.DoesNotContain(free.Segments,s=>s.Mode=="Flight");
        var withoutStone=Assert.Single(result.Alternatives,a=>a.Variant=="WithoutHearthstone");
        Assert.DoesNotContain(withoutStone.Segments,s=>s.Mode=="Hearthstone");
        Assert.True(withoutStone.ExtraSeconds>0);
        Assert.True(withoutStone.WaitSeconds>0);
        Assert.Equal(withoutStone.WaitSeconds,withoutStone.Segments.Sum(s=>s.WaitSeconds));
        Assert.Contains(result.Alternatives,a=>a.Variant=="OnFoot" && !a.Connected && a.ExtraSeconds==null);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }

    [Fact]
    public void IncompleteTransferGetsNoTimeOrCostAdvantage()
    {
        var state=AdviceTravelContinuityTests.Trip(true,(2339,"Remote contact",.40,.12));
        var result=TravelComparison.Compare(state,Roost with {Position=new(.495,.8674)},Now);
        Assert.False(result.Selected.Connected);
        Assert.Contains("Arrival",result.Selected.Gaps);
        Assert.Equal(1,result.Selected.FirstBlockedAdviceStep);
        Assert.Contains(result.Selected.Segments,s=>s.Mode=="Portal");
        Assert.True(result.Selected.RoutedSeconds>0);
        Assert.Null(result.Selected.TotalSeconds);
        Assert.Null(result.Selected.TotalCopper);
        Assert.All(result.Alternatives,a=>Assert.Null(a.ExtraSeconds));
    }

    [Fact]
    public void IncompatibleTravelObservationCannotSupplyAHearthstoneOrReadyPortal()
    {
        var state=HearthstoneNavigationTests.NativeState();
        var travel=state.Sections["travel"].Data!;
        travel["clientKey"]=RetailAtlas.Client;
        travel["readyAccess"]=new JsonArray("ready:spell:123");
        var inputs=TravelInputs.Capture(state,Camp,Now,false);
        Assert.Null(inputs.Context.Hearthstone!.Owned);
        Assert.DoesNotContain("ready:spell:123",inputs.Access);
        Assert.DoesNotContain(inputs.Transfers,e=>e.Mode=="Hearthstone");
    }

    [Fact]
    public void DisabledMissingOrCancelledRoutesDoNotCompareFabricatedJourneys()
    {
        var state=Rider();
        var missing=TravelComparison.Compare(state,Roost with {Position=null},Now);
        Assert.Null(missing.Selected.TotalSeconds);
        Assert.Contains("Position",missing.Selected.Gaps);
        Assert.Null(missing.Profile!.Mobility.AirSpeed);
        Assert.Empty(missing.Alternatives);
        var disabled=TravelComparison.Compare(state with {NavigationOptions=new(Enabled:false)},Roost,Now);
        Assert.Null(disabled.Profile);
        Assert.Empty(disabled.Alternatives);
        Assert.Throws<OperationCanceledException>(()=>TravelComparison.Compare(state,Roost,Now,new(true)));
    }
}
