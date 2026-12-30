using AzerothAICompanion.Core;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Tests;

public sealed class AdviceTravelContinuityTests
{
    private const long Now=1000;
    private const string Source="https://example.test/locations";
    private static readonly PlayerMapSnapshot Roost=new(84,"Stormwind City",new(.70943,.72592),null,Now,[],"");
    internal static CharacterState Trip(bool retail, params (int Map,string Name,double X,double Y)[] destinations)
    {
        var state=RetailTests.State(retail);
        state.Sections["character"].Data!["faction"]="Alliance";
        state.Sections["character"].Data!["level"]=retail?71:35;
        return ResearchFixture.Ground(state with
        {
            Advice=new(NextSteps:string.Join("\n",destinations.Select((p,i)=>$"{i+1}. Visit {p.Name}."))),
            AdviceMapPins=destinations.Select((p,i)=>new MapPoi("pin-"+i,p.Map,p.Name,"Landmark",p.X,p.Y,
                "Sourced fixture destinations",Source,NextStep:true)).ToList(),
            AssessedAt=Now,AssessedSections=new(state.Sections)
        },Now);
    }

    [Theory]
    [InlineData(true,84)]
    [InlineData(false,1453)]
    public void NewTransferResearchCanReuseOnlyTheExactCitedAdviceStop(bool retail,int map)
    {
        var state=Trip(retail,(map,"Public square",.51,.49));
        var entry=Assert.Single(state.Research);
        var pin=entry.Location;
        var stop=new NavigationStop(1,pin.Id);
        var node=new NavigationNode(pin.Id,pin.Name,map,pin.X,pin.Y,Source);
        var sources=new List<Citation>{new("New research","https://example.test/service")};
        NavigationNetwork? Read(CharacterState captured,NavigationNode destination,NavigationStop action,bool searched=true)
        {
            var response=System.Text.Json.JsonSerializer.SerializeToNode(new {navigationNetwork=new
                {nodes=new[]{destination},stops=new[]{action}}},Protocol.Json);
            return NavigationNetworks.Read(response,sources,searched,captured,Now+60,true,reuseCachedGraph:true);
        }
        var result=Assert.IsType<NavigationNetwork>(Read(state,node,stop));
        Assert.Contains(result.Sources,s=>s.Url==Source);
        Assert.Single(sources);
        Assert.Equal(entry.ResearchedAt,result.ResearchedAt);
        Assert.Equal(entry.ExpiresAt,result.ExpiresAt);
        Assert.Null(Read(state,node,stop,false));
        Assert.Null(Read(state,node with{X=.52},stop));
        Assert.Null(Read(state,node with{AccessToken="flight:1"},stop));
        Assert.Null(Read(state,node,stop with{QuestPhase="TurnIn"}));
        Assert.Null(Read(state,node,stop with{AdviceStep=2}));
        Assert.Null(Read(state,node,stop with{Completion="Arrival"}));
        Assert.Null(Read(state with{Research=[entry with{ExpiresAt=Now+60}]},node,stop));
        Assert.Null(Read(state with{Research=[entry with{ClientKey="Other/1/1"}]},node,stop));
        Assert.Null(Read(state with{Research=[entry with{OwnerCharacterId="other"}]},node,stop));
    }

    [Fact]
    public void CityActionsUseWalkableSurfacesAndKeepInteriorTransferSeparate()
    {
        var state=Trip(true,(84,"Training court",.812,.66),(84,"Tower entrance",.495,.8674),
            (2339,"Enchanting tutor",.518,.485));
        var plan=LocalNavigationPlanner.Build(state,Roost,Now);
        Assert.Equal(3,plan.Route.RequestedStops);
        Assert.Equal(3,plan.Route.CompletedStops);
        Assert.True(plan.WalkingGap);
        Assert.False(plan.Complete);
        Assert.Contains("Tower entrance",plan.LocalRouteNotice);
        Assert.Contains(TransportDirections.For(plan,state,Now).MapNotes!,m=>m.Title?.Contains("floor at Tower entrance")==true);
        Assert.Equal(["Walk","Walk","Walk","Portal","Walk"],plan.Route.Legs
            .Where(l=>!l.Edge.LocalJoin).Select(l=>l.Edge.Mode));
        Assert.All(plan.Route.Legs.Where(l=>l.Edge.HasGroundGeometry),l=>
        {
            Assert.True(l.Edge.ShapePoints.Count>2);
            Assert.Equal(l.From.MapId,l.To.MapId);
            Assert.Contains("building",l.Edge.Notes);
        });
        Assert.All(plan.Paths.Where(p=>p.Geometry=="Path"),p=>Assert.Equal(84,p.MapId));
        Assert.DoesNotContain(plan.Route.Legs,l=>l.Edge.Mode=="Portal" && l.Edge.ShapePoints.Count>0);
        Assert.Empty(state.NextStepChecks);
    }

    [Fact]
    public void CitySurfacesRespectMeasuredHeightCancellationAndEditionSwitches()
    {
        var terrain=RouteSources.Terrain(RetailTests.State());
        var a=terrain.World(84,Roost.Position!)!;
        var b=terrain.World(84,new(.812,.66))!;
        var city=terrain.Surfaces(a,b)!;
        Assert.NotNull(city);
        var walk=city.Find(a,b,default)!;
        Assert.True(walk.CityPath);
        Assert.True(city.Connected(a,walk.Points[^1]));
        Assert.False(city.Connected(a,b with{Z=400}));
        Assert.False(terrain.MissingFlightApproach(a,walk.Points[^1]));
        Assert.InRange(walk.Yards,190,900);
        Assert.InRange(walk.Points[0].Z!.Value,107,112);
        Assert.Null(city.Find(a with{Z=-300},b,default));
        Assert.Null(city.Find(a,b with{Z=400},default));
        Assert.Throws<OperationCanceledException>(()=>city.Find(a,b,new(true)));
        Assert.Null(terrain.Surfaces(a,b with{Map=2552}));
        Assert.Null(RouteSources.Terrain(RetailTests.State(false)).Surfaces(a,b));
        Assert.Same(city,RouteSources.Terrain(RetailTests.State()).Surfaces(a,b));
    }

    [Fact]
    public void PersonalFlightRequiresCurrentOutdoorAccessAndEndsAtAWalkableLanding()
    {
        var state=Trip(true,(84,"Training court",.812,.66));
        var flight=new JsonObject {["mountId"]=77,["active"]=true,["unlocked"]=true,["canGlide"]=true,
            ["usable"]=true,["advanced"]=true};
        var riding=new JsonObject {["flight"]=flight,["mapId"]=84,["observedAt"]=Now,["outdoors"]=true,["mounted"]=true};
        var data=new JsonObject {["riding"]=riding,["clientKey"]=RetailAtlas.Client,
            ["transport"]=new JsonObject {["onTaxi"]=false,["inVehicle"]=false}};
        state.Sections["travel"]=new("partial",Now,data);
        state=state with{AssessedSections=new(state.Sections)};
        var plan=LocalNavigationPlanner.Build(state,Roost,Now);
        var leg=Assert.Single(plan.Route.Legs,l=>l.Edge.Mode=="PersonalFlight");
        Assert.Empty(leg.Edge.ShapePoints);
        Assert.Equal(1,plan.Route.CompletedStops);
        Assert.Contains("your mount",TransportDirections.For(plan,state,Now).Text);
        Assert.DoesNotContain(plan.Route.Legs,l=>l.Edge.Mode=="Flight");
        Assert.Null(RidingAccess.Current(state,Now+121));
        var other=RetailTests.State(false);
        other.Sections["travel"]=state.Sections["travel"];
        Assert.Null(RidingAccess.Current(other,Now));
        data["clientKey"]="Retail/12.1.7/71585";
        Assert.Null(RidingAccess.Current(state,Now));
        data["clientKey"]=RetailAtlas.Client;
        foreach(var key in new[]{"unlocked","canGlide","active","advanced"})
        {
            flight[key]=false;
            Assert.Null(RidingAccess.Current(state,Now));
            flight[key]=true;
        }
        flight["usable"]=false;
        Assert.Null(RidingAccess.Current(state,Now));
        Assert.DoesNotContain(LocalNavigationPlanner.Build(state,Roost,Now).Route.Legs,l=>l.Edge.Mode=="PersonalFlight");
    }

    [Fact]
    public void CollectorChecksCollectedFlightMountAndCurrentPermissionWithoutChangingFilters()
    {
        var lua=AddonTests.Runtime();
        lua.DoString("""
            A.collectors.client=function()return {flavor="Retail",version="12.1.7",build=71586} end
            A.state={};time=function()return 1000 end
            C_Map={GetBestMapForUnit=function()return 84 end}
            local yes=function()return true end
            local no=function()return false end
            IsOutdoors=yes;IsAdvancedFlyableArea=yes;UnitOnTaxi=no;UnitInVehicle=no
            UnitIsDeadOrGhost=no;UnitAffectingCombat=no;IsMounted=yes;IsFlying=no;IsSwimming=no;IsSubmerged=no
            GetUnitSpeed=function()return 0,14,30,8 end
            C_PlayerInfo={GetGlidingInfo=function()return false,true,0 end}
            C_MountJournal={IsDragonridingUnlocked=yes,GetCollectedDragonridingMounts=function()return {3,7}end,
                GetMountInfoByID=function(mount)return nil,nil,nil,mount==7 end,
                GetMountUsabilityByID=function(mount,indoors)return mount==7 and indoors end}
            """);
        foreach(var file in new[]{"MapCollector.lua","RetailCollectors.lua"})
            lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector",file)));
        lua.DoString("""
            local function yes()return true end
            local function no()return false end
            local riding=A.collectors.travel().riding
            assert(riding.flight.mountId==7 and riding.mapId==84 and riding.flight.advanced and riding.observedAt==1000)
            IsOutdoors=no
            assert(A.collectors.travel().riding==nil)
            IsOutdoors=yes
            IsFlyableArea=yes
            C_PlayerInfo.GetGlidingInfo=function()return false,false,0 end
            assert(A.collectors.travel().riding.flight==nil and A.collectors.travel().riding.runSpeed==14)
            IsFlying=yes
            assert(A.collectors.travel().riding.flight.steady)
            IsFlyableArea=no
            assert(A.collectors.travel().riding==nil)
            IsFlying=no
            C_PlayerInfo.GetGlidingInfo=function()return false,true,0 end
            C_MountJournal.IsDragonridingUnlocked=no
            assert(A.collectors.travel().riding.flight==nil)
            C_MountJournal.IsDragonridingUnlocked=yes
            IsAdvancedFlyableArea=no
            assert(A.collectors.travel().riding.flight==nil)
            IsAdvancedFlyableArea=yes
            C_MountJournal.GetMountUsabilityByID=function()error("restricted")end
            assert(A.collectors.travel().riding.flight==nil)
            IsSwimming=yes
            riding=A.collectors.travel().riding
            assert(riding.swimSpeed==8 and not riding.runSpeed and not riding.flight)
            IsMounted=no
            local foot=A.collectors.travel()
            assert(foot.riding==nil and foot.flightArea.mapId==84 and foot.flightArea.steady==false)
            assert(foot.flightArea.advanced and foot.flightArea.unlocked)
            IsAdvancedFlyableArea=function()error("restricted")end
            assert(A.collectors.travel().flightArea.advanced==nil)
            """);
    }

    [Theory]
    [InlineData(true,84)]
    [InlineData(false,1431)]
    public void ActiveGroundSpeedIsLocalToTheFirstDepartureAndNeverGrantsFlight(bool retail,int map)
    {
        var state=retail?Trip(true,(map,"Training court",.812,.66)):Trip(false,(map,"Contact",.737,.49));
        var origin=retail?Roost:new PlayerMapSnapshot(map,"Town",new(.73,.46),null,Now,[],"");
        var riding=new JsonObject {["mounted"]=true,["outdoors"]=true,["onDryLand"]=true,
            ["runSpeed"]=11.2,["mapId"]=map,["observedAt"]=Now};
        var data=new JsonObject {["riding"]=riding,["clientKey"]=SqliteKnowledgeStore.ClientKey(state),
            ["transport"]=new JsonObject {["onTaxi"]=false,["inVehicle"]=false}};
        state.Sections["travel"]=new("partial",Now,data);
        state=state with{AssessedSections=new(state.Sections)};
        var ordinary=LocalNavigationPlanner.Build(state,origin,Now);
        Assert.Contains(ordinary.Route.Legs,l=>l.Edge.Mode=="Mount");
        riding["runSpeed"]=14;
        var fast=LocalNavigationPlanner.Build(state,origin,Now);
        Assert.True(fast.Route.Seconds<ordinary.Route.Seconds);
        Assert.DoesNotContain(fast.Route.Legs,l=>l.Edge.Mode=="PersonalFlight");
        riding["mapId"]=map+1;
        Assert.DoesNotContain(LocalNavigationPlanner.Build(state,origin,Now).Route.Legs,l=>l.Edge.Mode=="Mount");
        riding["mapId"]=map;
        riding["swimming"]=true;
        riding["swimSpeed"]=10;
        var swim=RidingAccess.Current(state,Now)!;
        Assert.Equal(0,swim.AirSpeed);
        Assert.Equal(0,swim.GroundSpeed);
        var mixed=new TerrainWalk([],70+30*IRouteTerrain.SwimCost,true){WaterYards=30};
        Assert.Equal(13,mixed.TravelSeconds(swim.SwimSpeed));
        Assert.Equal(mixed.Yards/7,mixed.TravelSeconds(0));
    }

    [Fact]
    public void CityOnlyBindOffersReturnWithoutInventingAnInnOrAuthorizingArrival()
    {
        var state=Trip(false,(1453,"City contact",.489,.496));
        var stone=new JsonObject {["bindName"]="Stormwind City",["owned"]=true,["itemId"]=6948,
            ["observedAt"]=Now,["readyAt"]=0,["cooldownKnown"]=true};
        state.Sections["travel"]=new("partial",Now,new(){["hearthstone"]=stone});
        state=state with{AssessedSections=new(state.Sections)};
        var camp=new PlayerMapSnapshot(1434,"Camp",new(.356,.106),null,Now,[],"");
        var plan=LocalNavigationPlanner.Build(state,camp,Now);
        Assert.Equal(1453,plan.ReturnHome?.MapId);
        var comparison=TravelComparison.Compare(state,camp,Now);
        Assert.Equal(1453,comparison.UncostedReturn?.MapId);
        Assert.False(comparison.Profile!.HasSourcedBindLanding);
        Assert.DoesNotContain(comparison.Selected.Segments,s=>s.Mode=="Hearthstone");
        Assert.Equal(camp.Position,plan.Hearthstone?.Position);
        Assert.DoesNotContain(plan.Route.Legs,l=>l.Edge.Mode=="Hearthstone");
        var progress=new LocalRouteProgress();
        progress.Reset(plan);
        var shown=progress.Apply(state,camp,Now,true);
        Assert.Contains("Use Hearthstone",shown.Text);
        Assert.Contains("alternative",shown.Text);
        var note=Assert.Single(TransportDirections.For(shown,state,Now).MapNotes!,m=>m.Mode=="Hearthstone");
        Assert.Null(note.Arrival);
        var landed=new PlayerMapSnapshot(1453,"City",new(.61,.71),null,Now+1,[],"");
        Assert.Null(progress.Apply(state,landed,Now+1,true).Hearthstone);
        Assert.Null(LocalNavigationPlanner.Build(state,landed,Now+1).ReturnHome);
        Assert.Empty(state.NextStepChecks);
        LocalDestination[] stops=[new(1,"City contact",1453,new(.489,.496))];
        CityReturn? Resolve(long when=Now)=>CityReturn.Find(state,when,1434,camp.Position!,stops,plan.Route);
        Assert.NotNull(Resolve());
        Assert.Null(Resolve(Now+121));
        stone["bindMapId"]=1433;
        Assert.Null(Resolve());
        stone["bindMapId"]=1453;
        stone["readyAt"]=Now+600;
        Assert.Null(Resolve());
        stone["readyAt"]=0;
        stone["owned"]=false;
        Assert.Null(Resolve());
        Assert.Empty(state.AutomaticAttempts);
    }

    [Fact]
    public void PortalPrefixRetainsVerifiedRideWithoutClaimingAnUnreachableContact()
    {
        var state=Trip(true,(2339,"Remote contact",.40,.12));
        var entrance=new PlayerMapSnapshot(84,"Tower",new(.495,.8674),null,Now,[],"");
        var plan=LocalNavigationPlanner.Build(state,entrance,Now);
        Assert.Equal(0,plan.Route.CompletedStops);
        Assert.True(plan.UnresolvedApproach,plan.Route.Status);
        Assert.False(plan.Complete);
        Assert.Equal("Portal",plan.Route.Legs.Last().Edge.Mode);
        Assert.Contains("onward",TransportDirections.For(plan,state,Now).Text);
        Assert.Contains(plan.Paths,p=>p.Geometry=="Path" && p.MapId==84);
        Assert.DoesNotContain(plan.Paths,p=>p.Geometry=="Path" && p.MapId==2339);
        Assert.Empty(state.NextStepChecks);
    }

    [Fact]
    public void ApproximateObjectiveCanUseAnAdjacentStreetButNamedServicesCannotMove()
    {
        var terrain=RouteSources.Terrain(RetailTests.State());
        var a=terrain.World(84,Roost.Position!)!;
        var hint=terrain.World(84,new(.68081516,.62604332))!;
        var contact=terrain.World(84,new(.51,.72))!;
        var city=terrain.Surfaces(a,hint)!;
        Assert.Null(city.Find(a,hint,default));
        var approach=city.Find(a,hint,default,toArea:true)!;
        var onward=city.Find(hint,contact,default,fromArea:true)!;
        Assert.Equal(approach.Points[^1],onward.Points[0]);
        Assert.InRange(Math.Sqrt(Math.Pow(hint.X-onward.Points[0].X,2)+Math.Pow(hint.Y-onward.Points[0].Y,2)),2,100d/24);
        Assert.Null(city.Find(a,hint with{Z=-250},default,toArea:true));
    }
}
