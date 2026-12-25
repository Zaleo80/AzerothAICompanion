using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MapCollectorTests
{
    [Fact]
    public void MapSizeUsesOnlyAvailableUnrestrictedGameApiResultsAndDoesNotBreakOtherMapLayers()
    {
        var lua=AddonTests.Runtime();
        var root=TestRepository.Root;
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(root,"addon/AzerothAICompanion_Collector/MapCollector.lua")));
        lua.DoString("""
            time=function()return 1000 end
            C_Map={GetMapWorldSize=function(id)assert(id==1432);return 4000,3000 end}
            local map=A.ObserveMap(1432)
            assert(map.data.worldSize.width==4000 and map.data.worldSize.height==3000)
            C_Map.GetMapWorldSize=function()error('Restricted observation')end
            assert(A.ObserveMap(1432).data.worldSize==nil)
            C_Map.GetMapWorldSize=function()return 0,3000 end
            assert(A.ObserveMap(1432).data.worldSize==nil)
            C_Map.GetMapWorldSize=nil
            assert(A.ObserveMap(1432).data.worldSize==nil)
            """);
    }
    [Fact]
    public void MissingConvenienceResultDoesNotHideAnObservedBagHearthstoneOrItsCooldown()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector/MapCollector.lua")));
        lua.DoString("""
            A.state={};time=function()return 1000 end;GetTime=function()return 500 end
            GetBindLocation=function()return 'Observed Inn'end
            HEARTHSTONE_ITEM_ID=900099;NUM_BAG_SLOTS=4
            C_Container={PlayerHasHearthstone=function()return nil end,
                GetContainerNumSlots=function(bag)return bag==0 and 2 or 0 end,
                GetContainerItemInfo=function(bag,slot)return{itemID=slot==1 and 900099 or 12345}end,
                GetContainerItemCooldown=function(bag,slot)assert(bag==0 and slot==1);return 480,60,1 end}
            C_Item={GetItemSpell=function(item)assert(item==900099);return 'Observed spell',321 end}
            local value=A.ObserveHearthstone('client')
            assert(value.owned==true and value.itemId==900099 and value.spellId==321)
            assert(value.cooldownKnown==true and value.remainingSeconds==40 and value.readyAt==1040)
            assert(value.identitySource=='Game bag item API and HEARTHSTONE_ITEM_ID')
            C_Container.GetContainerItemCooldown=function()return 0,0,1 end
            local ready=A.ObserveHearthstone('client');assert(ready.remainingSeconds==0 and ready.cooldownKnown)
            C_Container.GetContainerItemCooldown=function()return nil end
            local unknown=A.ObserveHearthstone('client');assert(unknown.owned and not unknown.cooldownKnown)
            C_Container.GetContainerItemInfo=function()return nil end
            local missing=A.ObserveHearthstone('client');assert(missing.owned==nil and not missing.cooldownKnown and missing.diagnostic)
            C_Container.GetContainerItemInfo=function()error('restricted observation')end
            assert(A.ObserveHearthstone('client').owned==nil)
            """);
    }

    [Fact]
    public void HearthstoneUsesObservedItemAndGameTimeAndOnlyAnActualBindEventEstablishesItsMap()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector/MapCollector.lua")));
        lua.DoString("""
            clock=1000;uptime=2030;bindName='Old Inn';map=1;A.state={}
            time=function()return clock end;GetServerTime=function()return clock end;GetTime=function()return uptime end
            GetBindLocation=function()return bindName end;GetZoneText=function()return 'Observed zone'end
            C_Map={GetBestMapForUnit=function()return map end}
            A.collectors.client=function()return{flavor='Forever',version='1.60.1',build='71139'}end
            C_Container={PlayerHasHearthstone=function()return 900001 end,
                GetItemCooldown=function(item)assert(item==900001);return 2000,60,1 end}
            C_Item={GetItemSpell=function(item)assert(item==900001);return 'Hearthstone',123 end}
            local key='Forever/1.60.1/71139'
            local first=A.ObserveHearthstone(key)
            assert(first.owned and first.itemId==900001 and first.spellId==123)
            assert(first.bindName=='Old Inn' and first.bindMapId==nil)
            assert(first.currentTime==1000 and first.remainingSeconds==30 and first.readyAt==1030)
            clock=1001;uptime=2031
            local tick=A.ObserveHearthstone(key)
            assert(tick.remainingSeconds==29 and tick.readyAt==1030)
            A.CaptureHearthstoneBind()
            assert(A.ObserveHearthstone(key).bindMapId==1)
            bindName='New Inn';map=2
            local changed=A.ObserveHearthstone(key)
            assert(changed.bindName=='New Inn' and changed.bindMapId==nil)
            A.CaptureHearthstoneBind()
            assert(A.ObserveHearthstone(key).bindMapId==2)
            """);
    }

    [Fact]
    public void TravelCollectorRetainsLearnedFlightsAndDirectionalGameFareWithoutCoordinatesOrOpeningUi()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector/MapCollector.lua")));
        lua.DoString("""
            clock=1000; map=1; scanning=true; time=function()return clock end
            A.state={}; A.collectors.client=function()return{flavor='Forever',version='1.60.1',build='71139'}end
            C_Map={GetBestMapForUnit=function()return map end,GetMapInfo=function()return{parentMapID=0}end}
            C_TaxiMap={GetTaxiNodesForMap=function()return scanning and{{nodeID=3,name='Origin',isUndiscovered=true}}or{}end,
                GetAllTaxiNodes=function()return{{nodeID=3,name='Origin',state=0,slotIndex=1},
                {nodeID=4,name='Destination',state=1,slotIndex=2},{nodeID=5,name='Unreachable',state=2,slotIndex=3}}end}
            Enum={FlightPathState={Current=0,Reachable=1,Unreachable=2}}
            GetTaxiMapID=function()return 1 end;TaxiNodeCost=function(slot)assert(slot==2);return 55 end
            local unknown=A.collectors.travel(); assert(unknown.flights[1].undiscovered==true and #unknown.fares==0)
            A.taxiOpen=true
            local quoted=A.collectors.travel()
            assert(#quoted.flights==2 and #quoted.fares==1)
            assert(quoted.fares[1].from=='flight:3' and quoted.fares[1].to=='flight:4' and quoted.fares[1].costCopper==55)
            assert(quoted.flights[1].undiscovered==false and quoted.flights[2].undiscovered==false)
            assert(quoted.flights[1].evidence=='TaxiWindow' and quoted.flights[2].evidence=='TaxiWindow')
            C_TaxiMap.GetAllTaxiNodes=function()return{{nodeID=3,name='Origin',state=0,slotIndex=1},
                {nodeID=6,name='Not learned',state=1,slotIndex=3}}end
            TaxiNodeGetType=function(slot)return slot==1 and 'CURRENT' or 'UNREACHABLE'end
            assert(#A.collectors.travel().flights==2,'A contradictory passive marker cannot override the real flight-window row')
            scanning=false;A.taxiOpen=false;map=2;clock=1100
            local retained=A.collectors.travel()
            assert(#retained.flights==2 and retained.flights[1].observedAt==1000 and retained.fares[1].observedAt==1000)
            for _,row in ipairs(retained.flights)do assert(row.x==nil and row.y==nil and row.position==nil)end
            A.collectors.client=function()return{flavor='Forever',version='1.60.1',build='new-build'}end
            assert(#A.collectors.travel().flights==0)
            """);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FullFlightCatalogueSurvivesNewerPassiveHintsAndReload(bool retail)
    {
        var state=RetailTests.State(retail);
        var catalogue=retail ? RetailAtlas.For(state).FlightMapNodes.Count : FlightReferences.Catalogue.Flights.Count;
        Assert.InRange(catalogue,retail?880:1,TravelEvidence.FlightLimit);
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector/MapCollector.lua")));
        lua.Globals["client"]=lua.DoString("return "+(retail
            ? "{flavor='Retail',version='12.1.7',build='71586'}"
            : "{flavor='Forever',version='1.60.1',build='71542'}"));
        lua.Globals["count"]=catalogue;
        lua.Globals["limit"]=TravelEvidence.FlightLimit;
        lua.DoString("""
            A.collectors.client=function()return client end
            A.state={}; A.taxiOpen=true
            time=function()return 1000 end
            GetTaxiMapID=function()return 1 end
            Enum={FlightPathState={Current=1,Reachable=2}}
            C_TaxiMap={GetAllTaxiNodes=function()
                local rows={}
                for i=1,count do rows[i]={nodeID=i,name='Learned '..i,state=i==1 and 1 or 2} end
                return rows
            end}
            assert(#A.collectors.travel().flights==count)
            A.taxiOpen=false
            time=function()return 2000 end
            C_Map={GetBestMapForUnit=function()return 1 end}
            C_TaxiMap.GetTaxiNodesForMap=function()
                local rows={}
                for i=1,limit do rows[i]={nodeID=i+limit,name='Hint '..i,isUndiscovered=true} end
                return rows
            end
            local mixed=A.collectors.travel()
            assert(#mixed.flights==limit and mixed.flights[1].observedAt==2000)
            A.state=A.Json.decode(A.Json.encode(A.state))
            C_TaxiMap=nil
            exported=A.Json.encode(A.collectors.travel())
            """);
        var data=System.Text.Json.Nodes.JsonNode.Parse(lua.Globals.Get("exported").String)!.AsObject();
        state.Sections["travel"]=new("partial",2000,data);
        var saved=TravelEvidence.Merge(state);
        Assert.Equal(TravelEvidence.FlightLimit,saved.Flights.Count);
        Assert.Equal(catalogue,saved.Flights.Count(f=>f is {Undiscovered:false,Evidence:"TaxiWindow",ObservedAt:1000}));
        Assert.Empty(saved.Fares);
        state.Sections.Remove("travel");
        state=state with {TravelKnowledge=saved};
        var hints=Enumerable.Range(1,TravelEvidence.FlightLimit).Select(i=>new FlightObservation(
            "flight:"+(i+3000),"Recent hint",1,true,3000,"MapHint")).ToArray();
        state.Sections["travel"]=new("partial",3000,new(){
            ["flights"]=System.Text.Json.JsonSerializer.SerializeToNode(hints,Protocol.Json)});
        var merged=TravelEvidence.Merge(state);
        Assert.Equal(TravelEvidence.FlightLimit,merged.Flights.Count);
        Assert.Equal(3000,merged.Flights.First().ObservedAt);
        Assert.Equal(catalogue,merged.Flights.Count(f=>f.Undiscovered==false && f.ObservedAt==1000));
        Assert.Empty(TravelEvidence.Merge(RetailTests.State(!retail) with {TravelKnowledge=merged}).Flights);
    }

    [Fact]
    public void FlightUnlocksMigrateAcrossCompatiblePatchesWithOriginalProofButWithoutPricesOrUnknownHints()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(TestRepository.Root,"addon/AzerothAICompanion_Collector/MapCollector.lua")));
        lua.DoString("""
            time=function()return 2000 end;build='71309';version='1.60.1';flavor='Forever'
            A.collectors.client=function()return{flavor=flavor,version=version,build=build}end
            A.state={travelCache={clientKey='Forever/1.60.1/71139',flights={
                ['flight:6']={id='flight:6',name='Learned',mapId=1,undiscovered=false,observedAt=1000,evidence='TaxiWindow'},
                ['flight:8']={id='flight:8',name='Unknown',mapId=1,observedAt=1000,evidence='MapHint'},
                ['flight:9']={id='flight:9',name='Unlearned',mapId=1,undiscovered=true,observedAt=1000,evidence='MapHint'},
                ['flight:10']={id='flight:10',name='Legacy flag',mapId=1,undiscovered=false,observedAt=1000}},
                fares={{from='flight:6',to='flight:8',costCopper=55,observedAt=1000}}}}
            local retained=A.collectors.travel()
            assert(retained.clientKey=='Forever/1.60.1/71309' and #retained.flights==1 and #retained.fares==0)
            assert(retained.flights[1].id=='flight:6' and retained.flights[1].observedAt==1000)
            assert(retained.flights[1].sourceClientKey=='Forever/1.60.1/71139')
            -- JSON round-trip represents SavedVariables restoration after a UI reload without opening a flight window.
            A.state=A.Json.decode(A.Json.encode(A.state));version='1.60.2';build='71400'
            local patch=A.collectors.travel()
            assert(#patch.flights==1 and patch.flights[1].sourceClientKey=='Forever/1.60.1/71139' and patch.flights[1].observedAt==1000)
            local saved=A.Copy(A.state)
            for _,client in ipairs({{'Forever','1.61.0','71400'},{'Forever','2.60.1','71400'},
                {'Classic','1.60.2','71400'},{'Forever','unknown','71400'},{'Forever','1.60','71400'},
                {'Forever','1.60.2','unknown'}}) do
                A.state=A.Copy(saved);flavor=client[1];version=client[2];build=client[3]
                assert(#A.collectors.travel().flights==0)
            end
            A.state={};flavor='Forever';version='1.60.2';build='71400'
            assert(#A.collectors.travel().flights==0,'Another character must not inherit learned flights')
            """);
    }

    [Fact]
    public void SupportedApiLayersAreIsolatedAndChildCoordinatesAreNotRelabeled()
    {
        var lua = AddonTests.Runtime();
        var root = TestRepository.Root;
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(root, "addon/AzerothAICompanion_Collector/MapCollector.lua")));
        lua.DoString("""
            time=function() return 1000 end
            local position={GetXY=function() return .2,.3 end}
            C_AreaPoiInfo={GetAreaPOIForMap=function(map) return {1} end,
                GetAreaPOIInfo=function(map,id) return {position=position,name='Observed landmark'} end}
            C_QuestLog={GetQuestsOnMap=function(map) return {{mapID=1432,questID=1,x=.3,y=.4},{mapID=1455,questID=2,x=.7,y=.8}} end,
                GetTitleForQuestID=function(id) return 'Observed quest' end}
            C_TaxiMap={GetTaxiNodesForMap=function(map) return {{nodeID=3,position=position,name='Flight point',isUndiscovered=true}} end}
            local good=A.ObserveMap(1432)
            assert(good.status=='available' and #good.data.points==3)
            assert(good.data.points[2].category=='Quest' and good.data.points[2].mapId==1432)
            assert(good.data.points[3].notes:find('Undiscovered'))
            assert(good.data.points[3].flightUndiscovered==true)
            C_TaxiMap.GetTaxiNodesForMap=function() return {
                {nodeID=3,position=position,name='Known',isUndiscovered=false},
                {nodeID=4,position=position,name='Unknown'}} end
            local flights=A.ObserveMap(1432).data.points
            assert(#flights==4,'Unexpected flight layer: '..A.Json.encode(flights))
            assert(flights[3].flightUndiscovered==nil and flights[4].flightUndiscovered==nil)
            C_QuestLog.GetQuestsOnMap=function() error('restricted data') end
            local partial=A.ObserveMap(1432)
            assert(partial.status=='partial' and #partial.data.points==3 and partial.data.layers.quests=='unavailable')
            assert(A.ObserveMap(nil).status=='unavailable')
            """);
    }
}
