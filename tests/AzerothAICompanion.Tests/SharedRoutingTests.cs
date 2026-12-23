using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class SharedRoutingTests
{
    private const long Now=2000000000;
    private static CharacterState Plan(CharacterState state,int map,MapPoint point)
    {
        const string url="https://example.com/retail";
        state=state with { Advice=new(NextSteps:"1. Visit the contact."),AssessedAt=Now };
        return state with {NavigationNetwork=new(RetailAtlas.Client,Now,Now+3600,
            [new("contact","Contact",map,point.X,point.Y,url)],[],[new(1,"contact")],[new("Fixture",url)],
            AdviceFingerprint:NavigationNetworks.Fingerprint(state.Advice.NextSteps))};
    }

    [Fact]
    public void AutomaticWalkUsesSameGridAsRetailPreview()
    {
        var state=RetailTests.State();
        Assert.True(RouteSources.Available(state));
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var a=region.At(4321,6399);
        var b=region.At(4032,6298);
        state=Plan(state,37,b.Position);
        var plan=LocalNavigationPlanner.Build(state,new(37,"Forest",a.Position,null,Now,[],""),Now);
        Assert.True(plan.Route.CompletedStops==1,plan.Route.Status);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path"&&p.MapId==37);
        Assert.All(plan.Sources,s=>Assert.DoesNotContain("Forever",s.Title,StringComparison.OrdinalIgnoreCase));
        Assert.True(plan.Route.Conditional);
        Assert.Empty(state.AutomaticAttempts);
        state.Sections["client"].Data!["build"]="71587";
        Assert.False(RouteSources.Available(state));
        Assert.Empty(LocalNavigationPlanner.Build(state,new(37,"Forest",a.Position,null,Now,[],""),Now).Paths);
    }

    [Fact]
    public void WalkFlightWalkUsesCharacterEvidenceAndCurrentBudget()
    {
        var state=RetailTests.State();
        var data=RouteSources.Travel(state);
        var terrain=RouteSources.Terrain(state);
        var nodes=data.Nodes.ToDictionary(n=>n.Id);
        // Locate an actual connected sample beside each terminal in the pinned Retail grid.
        (int Map,MapPoint Point)? Approach(LocalTravelNode node)
        {
            if(terrain.OnMap(node.Position) is not {} mapped)return null;
            var map=RetailRoads.For(state,mapped.Map)!;
            var cell=map.Nearest(mapped.Point,true);
            if(cell is null)return null;
            var frame=cell.Region;
            foreach(var dx in new[]{-6,6})
            {
                if(!frame.Contains(cell.X+dx,cell.Y))continue;
                int left=Math.Min(cell.X,cell.X+dx);
                if(Enumerable.Range(left,6).All(x=>(frame.Data.Value.Flags(x,cell.Y)&4)!=0))
                    return (mapped.Map,frame.At(cell.X+dx,cell.Y).Position);
            }
            return null;
        }
        foreach(var edge in data.Edges.Where(e=>e.Mode=="Flight"&&!e.RequiresQuote))
        {
            var a=nodes[edge.From];
            var b=nodes[edge.To];
            if(a.Position.Map!=b.Position.Map||Math.Abs(a.Position.X-b.Position.X)<1000||
                Approach(a) is not {} start||Approach(b) is not {} goal)continue;
            state=Plan(state,goal.Map,goal.Point);
            state.Sections["character"].Data!["moneyCopper"]=5000;
            state=state with{TravelKnowledge=new(RetailAtlas.Client,[
                new(a.Id,a.Name,start.Map,false,Now,"TaxiWindow"),new(b.Id,b.Name,goal.Map,false,Now,"TaxiWindow")],
                [new(a.Id,b.Id,123,Now,TravelEvidence.FareContext(state),RetailAtlas.Client)])};
            var origin=new PlayerMapSnapshot(start.Map,"Origin",start.Point,null,Now,[],"");
            var plan=LocalNavigationPlanner.Build(state,origin,Now);
            Assert.Equal(new[]{"Walk","Flight","Walk"},plan.Route.Legs.Where(l=>!l.Edge.LocalJoin).Select(l=>l.Edge.Mode));
            Assert.Equal(123,plan.Route.CostCopper);
            Assert.Contains("Flight",plan.Text);
            Assert.Contains(TransportDirections.For(plan,state,Now).MapNotes!,note=>note.Mode=="Flight");
            state.Sections["character"].Data!["moneyCopper"]=100;
            var poor=LocalNavigationPlanner.Build(state,origin,Now);
            Assert.DoesNotContain(poor.Route.Legs,l=>l.Edge.Mode=="Flight");
            return;
        }
        Assert.Fail("No eligible Retail flight with linked walking approaches.");
    }

    [Fact]
    public void EligibilityDoesNotCrossGamesOrGrantQuestAndFactionAccess()
    {
        var state=RetailTests.State();
        var data=RouteSources.Travel(state);
        Assert.NotSame(data,RouteSources.Travel(RetailTests.State(false)));
        var restricted=data.Edges.First(e=>e.Mode=="Portal"&&e.Quest>0&&e.Faction=="Alliance");
        state.Sections["character"].Data!["level"]=90;
        bool Allowed()=>LocalNavigationPlanner.EligibleEdges(state,Now,NavigationPlanner.Access(state,Now)).Contains(restricted);
        Assert.False(Allowed());
        state.Sections["character"].Data!["faction"]="Alliance";
        Assert.False(Allowed());
        state.Sections["completedQuests"]=new("available",Now,new(){["historicalCompletedIds"]=new System.Text.Json.Nodes.JsonArray(restricted.Quest)});
        Assert.True(Allowed());
        state.Sections["character"].Data!["faction"]="Horde";
        Assert.False(Allowed());
    }

    [Fact]
    public async Task DisplaySelectsLocalRouteAndDiscardsItOnProductSwitch()
    {
        using var display=new NavigationDisplay(useLocal:true);
        var state=RetailTests.State();
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        state=Plan(state,37,region.At(4032,6298).Position);
        var snapshot=new PlayerMapSnapshot(37,"Forest",region.At(4321,6399).Position,null,Now,[],"");
        var result=display.Update(state,snapshot,Now).Active;
        for(int i=0;i<200 && result.Paths.Count==0;i++)
        {
            await Task.Delay(20);
            result=display.Update(state,snapshot,Now).Active;
        }
        Assert.True(result.LocalDirections && result.Paths.Any(p=>p.Geometry=="Path"),result.Route.Status);
        Assert.Contains("Walk",result.Text);
        var switched=display.Update(RetailTests.State(false),snapshot,Now).Active;
        Assert.Empty(switched.Paths);
        Assert.DoesNotContain(switched.Sources,s=>s.Url==RetailTerrain.Source);
    }

    [Fact]
    public void MountedSegmentRequiresKnownAbilityAndMatchingLocalCells()
    {
        var state=RetailTests.State();
        var region=Assert.Single(RetailRoads.For(state,37)!.Regions);
        var start=region.At(4321,6399);
        var end=region.At(4322,6399);
        state=Plan(state,37,end.Position);
        var network=state.NavigationNetwork!;
        var url=network.Sources.Single().Url;
        network.Nodes.Add(new("start","Start",37,start.Position.X,start.Position.Y,url));
        network.Edges.Add(new("ride","start","contact","Mount",.3,0,"Any",["spell:42"],
            [start.Position,end.Position],url,"Sourced ride",GeometryKind:"Road"));
        var origin=new PlayerMapSnapshot(37,"Forest",start.Position,null,Now,[],"");
        Assert.Contains(LocalNavigationPlanner.Build(state,origin,Now).Route.Legs,l=>l.Edge.Mode=="Walk");
        state.Sections["spells"]=new("available",Now,new(){["known"]=System.Text.Json.Nodes.JsonNode.Parse("""[{"spellId":42}]""")});
        Assert.Contains(LocalNavigationPlanner.Build(state,origin,Now).Route.Legs,l=>l.Edge.Mode=="Mount");
    }

    [Theory]
    [InlineData("Boat")]
    [InlineData("Zeppelin")]
    [InlineData("Tram")]
    [InlineData("Portal")]
    [InlineData("Flight")]
    public void NativeSolverUsesEligibleRetailTransport(string mode)
    {
        var state=RetailTests.State();
        state.Sections["character"].Data!["faction"]="Alliance";
        var data=RouteSources.Travel(state);
        var terrain=RouteSources.Terrain(state);
        var nodes=data.Nodes.ToDictionary(n=>n.Id);
        var edge=data.Edges.First(e=>e.Mode==mode && e.Faction is "Any" or "Alliance" &&
            e.MinimumLevel==0 && e.Quest==0 && !e.RequiresQuote &&
            (mode!="Flight" || nodes[e.From].Position.Map==nodes[e.To].Position.Map
             && Math.Abs(nodes[e.From].Position.X-nodes[e.To].Position.X)>500));
        var from=terrain.OnMap(nodes[edge.From].Position)!.Value;
        var to=terrain.OnMap(nodes[edge.To].Position)!.Value;
        state=Plan(state,to.Map,to.Point);
        if(mode=="Flight")
        {
            Assert.DoesNotContain(edge,LocalNavigationPlanner.EligibleEdges(state,Now,NavigationPlanner.Access(state,Now)));
            state=state with {TravelKnowledge=new(RetailAtlas.Client,[
                new(edge.From,"Departure",from.Map,false,Now,"TaxiWindow"),
                new(edge.To,"Arrival",to.Map,false,Now,"TaxiWindow")],[])};
        }
        Assert.Contains(edge,LocalNavigationPlanner.EligibleEdges(state,Now,NavigationPlanner.Access(state,Now)));
        var plan=LocalNavigationPlanner.Build(state,new(from.Map,"Origin",from.Point,null,Now,[],""),Now);
        Assert.True(plan.Route.Legs.Any(l=>l.Edge.Mode==mode),mode+" / "+plan.Route.Status+" / "+plan.Text);
        Assert.All(plan.Route.Legs.Where(l=>l.Edge.Mode==mode),l=>Assert.Empty(l.Edge.ShapePoints));
        if(mode=="Flight")
        {
            Assert.Equal(-1,plan.Route.CostCopper);
            Assert.Contains("fare unknown",plan.Route.Status);
        }
    }
}
