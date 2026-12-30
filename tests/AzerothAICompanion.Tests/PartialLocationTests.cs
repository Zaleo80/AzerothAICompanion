using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class PartialLocationTests
{
    private static string Root=>TestRepository.Root;

    [Fact]
    public void OptionalHeightNeedsAnUnrestrictedSampleOnTheSameWorldAndPosition()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/Collectors.lua")));
        lua.DoString("""
            secret=function()end;issecretvalue=function(value)return value==secret end
            C_Map={GetBestMapForUnit=function()return 37 end,
                GetPlayerMapPosition=function()return{GetXY=function()return .4,.6 end}end}
            local z,id=-15.5,0
            UnitPosition=function()return 123,456,z,id end
            local data=A.collectors.location()
            assert(data.x==.4 and data.y==.6 and data.worldHeight==-15.5 and data.heightWorld==0)
            for _,pair in ipairs({{secret,0},{15,secret},{100001,0},{15,-1},{15,.5}}) do
                z,id=pair[1],pair[2]
                local result=A.collectors.location()
                assert(result.x==.4 and result.worldHeight==nil and result.heightWorld==nil)
            end
            """);
        var state=RetailTests.State() with{Telemetry=new("available",2000000000,new(){
            ["mapId"]=37,["x"]=.4,["y"]=.6,["worldHeight"]=-15.5,["heightWorld"]=0})};
        var snapshot=PlayerMapSnapshot.From(state);
        Assert.Equal(-15.5,snapshot.HeightOn(new(0,1,2)));
        Assert.Null(snapshot.HeightOn(new(1,1,2)));
        state.Telemetry.Data!.Remove("heightWorld");
        Assert.Null(PlayerMapSnapshot.From(state).WorldHeight);
        state.Telemetry.Data["heightWorld"]=0;
        state.Telemetry.Data.Remove("x");
        Assert.Null(PlayerMapSnapshot.From(state).WorldHeight);
    }

    [Fact]
    public void MinimapIdentityIsOptionalValidatedAndNeverChangesTheCoordinateMap()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/Collectors.lua")));
        lua.DoString("""
            secret=function()end;issecretvalue=function(value)return value==secret end
            C_Map={GetBestMapForUnit=function()return 947 end,
                GetPlayerMapPosition=function(id)assert(id==947);return nil end}
            C_Minimap={GetUiMapID=function()return 310 end}
            local data,status=A.collectors.location()
            assert(data.mapId==947 and data.minimapMapId==310 and data.x==nil and data.y==nil)
            assert(data.fieldStatus.minimapMapId=='available' and status=='partial')
            for _,invalid in ipairs({0,-1,1.5,1000000000,'310',secret}) do
                C_Minimap.GetUiMapID=function()return invalid end
                local value=A.collectors.location()
                assert(value.minimapMapId==nil and value.fieldStatus.minimapMapId=='unavailable' and value.mapId==947)
            end
            C_Minimap=nil
            local value=A.collectors.location()
            assert(value.mapId==947 and value.minimapMapId==nil)
            """);
    }

    [Fact]
    public void OptionalRestrictedFieldsDoNotDiscardUnrestrictedWalkingCoordinatesAndRequiredRestrictionsStayUnavailable()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/Collectors.lua")));
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/VisualLocation.lua")));
        lua.DoString("""
            clock=1000;x=.347;blockedPosition=false
            secret=function()end;issecretvalue=function(value)return value==secret end
            time=function()return clock end;UnitGUID=function()return 'Player-fixture'end
            C_Map={GetBestMapForUnit=function()return 1436 end,
                GetPlayerMapPosition=function()return{GetXY=function()return blockedPosition and secret or x,.843 end}end,
                GetMapInfo=function()error('Optional map name unavailable')end}
            GetZoneText=function()error('Optional zone unavailable')end
            GetSubZoneText=function()return 'Observed subzone'end
            GetBindLocation=function()error('Optional binding unavailable')end
            GetPlayerFacing=function()return secret end;GetUnitSpeed=function()return secret end
            InCombatLockdown=function()return true end;UnitOnTaxi=function()return false end;UnitInVehicle=function()return false end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,key,fn)self[key]=fn end};return rootFrame end
            A.Collect=function()A.sections={}end
            A.RenderVisualLocation=function(location)
                lastLocation=location;bytes=A.VisualLocation.Encode(location.data,A.state.characterId,location.observedAt,1)
            end
            """);
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export')
            assert(lastLocation.status=='partial' and lastLocation.data.x==.347 and lastLocation.data.y==.843)
            assert(lastLocation.data.facing==nil and lastLocation.data.moving==nil and lastLocation.data.hearthstone==nil)
            assert(lastLocation.data.fieldStatus.facing=='unavailable' and lastLocation.data.fieldStatus.position=='available')
            assert(lastLocation.data.combat==true and lastLocation.data.onTaxi==false and bytes~=nil)
            clock=1001;x=.348;rootFrame.OnUpdate(rootFrame,1)
            assert(lastLocation.data.x==.348 and lastLocation.observedAt==1001 and bytes~=nil)
            GetUnitSpeed=function()return 0 end;clock=1002;rootFrame.OnUpdate(rootFrame,1)
            assert(lastLocation.data.moving==false and lastLocation.data.fieldStatus.moving=='available')
            blockedPosition=true;clock=1003;rootFrame.OnUpdate(rootFrame,1)
            assert(lastLocation.data.x==nil and lastLocation.data.y==nil and bytes==nil)
            assert(lastLocation.data.fieldStatus.position=='unavailable')
            blockedPosition=false;clock=1004;rootFrame.OnUpdate(rootFrame,1)
            assert(lastLocation.data.x==.348 and bytes~=nil)
            """);
        var table=lua.Globals.Get("bytes").Table;
        var bytes=Enumerable.Range(1,table.Length).Select(i=>(byte)table.Get(i).Number).ToArray();
        var packet=VisualLocationPacket.Decode(bytes);
        Assert.NotNull(packet);Assert.Equal(.348,packet.X);Assert.Equal(.843,packet.Y);Assert.Null(packet.Facing);
    }

    [Fact]
    public void PartialLocationPaintsAValidatedPacketButUnavailableLocationDoesNot()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/VisualLocation.lua")));
        lua.DoString("""
            UIParent={GetEffectiveScale=function()return 1 end};textures={}
            function CreateFrame()
                display={SetSize=function()end,SetScale=function()end,SetPoint=function()end,SetFrameStrata=function()end,EnableMouse=function()end,
                    Show=function()shown=true end,Hide=function()shown=false end,
                    CreateTexture=function()
                        local texture={SetAllPoints=function()end,SetSize=function()end,SetPoint=function()end,
                            SetColorTexture=function(self,r,g,b)self.color={r,g,b}end}
                        textures[#textures+1]=texture;return texture
                    end}
                return display
            end
            A.state={characterId='Player-fixture',visualLocationEnabled=true,collectContext=true}
            local location={status='partial',observedAt=1000,data={mapId=1436,x=.347,y=.843}}
            A.RenderVisualLocation(location);assert(shown and textures[2].color[1]==1)
            location.status='unavailable';A.RenderVisualLocation(location);assert(not shown)
            """);
    }
}
