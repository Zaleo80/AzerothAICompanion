using AzerothAICompanion.Core;
using AzerothAICompanion.Bridge;
using System.Windows.Forms;
using System.Text.Json;

namespace AzerothAICompanion.Tests;

public sealed class TransportDirectionsTests
{
    [Theory]
    [InlineData(50, "1m")]
    [InlineData(5340, "1h 29m")]
    [InlineData(192720, "2d 5h 32m")]
    public void TransportWaitsUseReadableDurationsWithoutChangingRoundedEstimates(double seconds, string expected)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        var plan=Plan();var leg=plan.Route.Legs[0];
        plan=plan with {Route=plan.Route with {Legs=[leg with {WaitSeconds=seconds}]}};
        Assert.Contains("Wait about "+expected,TransportDirections.For(plan,state,150,[]).Text);
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void SeparateFlightMasterActionStillShowsTheSelectedOnwardFlight(bool atAction,bool retained)
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());
        var flight=Plan().Route.Legs[0];
        var approach=flight with {AdviceStep=1,To=flight.From,
            Edge=flight.Edge with {Mode="Walk",CostCopper=0}};
        var plan=Plan() with {Route=Plan().Route with {Legs=[approach,flight with {AdviceStep=2}]},Retained=retained};
        if(atAction)plan=plan with {Route=plan.Route with {Legs=[flight with {AdviceStep=2}]},
            Paths=[],TravelProgress=new(AtAction:true,LocationName:flight.From.Name)};
        var before=JsonSerializer.Serialize(state,Protocol.Json);
        var notice=TransportDirections.For(plan,state,150,[]);
        Assert.Contains("After this action:",notice.Text);
        Assert.Contains("Fly to Lakeshire, Redridge",notice.Text);
        Assert.Contains("From Departure",notice.Text);Assert.Contains("Fare: 2s 10c",notice.Text);
        if(atAction)Assert.Contains("Follow the current next-step action here.",notice.Text);
        Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
    }
    private static NavigationPresentation Plan(string mode="Flight")
    {
        const string url="https://example.com/route";
        var a=new NavigationNode("a","Departure",1431,.776,.444,url,"flight:12");
        var b=new NavigationNode("b","Lakeshire, Redridge",1433,.253,.59,url,"flight:5");
        var edge=new NavigationEdge("chosen","a","b",mode,70,210,"Alliance",[],[],url,"");
        return new(new([new(edge,a,b,1)],70,210,1,1,"Selected route"),
            [new("path",1431,"Approach","Route",.77,.44,"Fixture")],"",[new("Route source",url)]);
    }
    [Fact]
    public void VisibleDirectionsUseTheChosenTransportAndVerifiedArrivalIdentityWithoutChangingState()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());var before=JsonSerializer.Serialize(state,Protocol.Json);
        var identity=new TransportIdentity(LocalTerrain.Client,"flight:5","Arrival Keeper","Destination Region","https://example.com/identity",100,200,"Fixture");
        var notice=TransportDirections.For(Plan(),state,150,[identity]);
        Assert.StartsWith("Fly to Lakeshire, Redridge",notice.Text);Assert.Contains("From Departure",notice.Text);
        Assert.Contains("Arrival: Arrival Keeper — Destination Region",notice.Text);Assert.Contains("Fare: 2s 10c",notice.Text);
        Assert.Equal(2,notice.Sources.Count);Assert.Equal(before,JsonSerializer.Serialize(state,Protocol.Json));
        Assert.StartsWith("Previous route · Fly",TransportDirections.For(Plan() with{Retained=true},state,150,[identity]).Text);
        Assert.DoesNotContain("Arrival Keeper",TransportDirections.For(Plan(),state,200,[identity]).Text);
        Assert.DoesNotContain("Arrival Keeper",TransportDirections.For(Plan(),state,150,[identity with{ClientKey="Forever/1.60.1/71140"}]).Text);
        Assert.Empty(TransportDirections.For(Plan() with{Paths=[]},state,150,[identity]).Text);
        Assert.Empty(TransportDirections.For(Plan(),state with{NavigationOptions=new(Enabled:false)},150,[identity]).Text);
    }
    [Fact]
    public void CurrentConfirmedLabelNamesArienaWithoutImportingOldFlightFares()
    {
        var state=ContextMerger.Apply(null,ContextTests.Update());var notice=TransportDirections.For(Plan(),state,1796237636);
        Assert.Contains("Ariena Stormfeather — Redridge Mountains",notice.Text);
        Assert.Contains("2s 10c",notice.Text); // Fare is from the selected edge, never the identity reference.
        Assert.Contains(notice.Sources,source=>source.Url=="https://wowfah.com/npc/ariena-stormfeather-931");
        Assert.StartsWith("Sail to",TransportDirections.For(Plan("Boat"),state,1796237636).Text);
        Assert.StartsWith("Walk to",TransportDirections.For(Plan("Walk"),state,1796237636).Text);
    }
    [Fact]
    public void LeadingConnectorFromPreviousStepCannotEmptyTheNextTravelGroup()
    {
        var state = ContextMerger.Apply(null, ContextTests.Update());
        foreach (var mode in new[] { "Walk", "Flight" })
        {
            var plan = Plan(mode);
            var selected = plan.Route.Legs[0];
            var connector = selected with { AdviceStep = 1, Edge = selected.Edge with { LocalJoin = true, Mode = "Walk" } };
            plan = plan with { Route = plan.Route with { Legs = [connector, selected with { AdviceStep = 2 }] } };
            var notice = TransportDirections.For(plan, state, 150, []);
            Assert.StartsWith(mode == "Flight" ? "Fly to" : "Walk to", notice.Text);
            Assert.Contains("Lakeshire", notice.Text);
            var progress = new LocalRouteProgress();
            progress.Reset(plan);
            var shown = progress.Apply(state, PlayerMapSnapshot.From(state), 150, locationIsCurrent: false);
            Assert.Equal(notice.Text, shown.Text);
            Assert.Equal(2, shown.Route.Legs.Count);
            Assert.Empty(state.NextStepChecks);
        }
    }
}
