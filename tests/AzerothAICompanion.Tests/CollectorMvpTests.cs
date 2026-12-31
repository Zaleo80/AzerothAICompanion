using AzerothAICompanion.Core;
using MoonSharp.Interpreter;
namespace AzerothAICompanion.Tests;
public sealed class CollectorMvpTests
{
    private static string Root => TestRepository.Root;
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StripeDefaultsOnlyApplyToNewCharacters(bool retail)
    {
        var lua=AddonTests.Runtime();
        lua.Globals["retail"]=retail;
        lua.DoString("""
            SlashCmdList={}
            function CreateFrame()
                rootFrame={RegisterEvent=function()end,SetScript=function(self,key,fn)self[key]=fn end}
                return rootFrame
            end
            function UnitGUID() return "fixture" end
            function time() return 1000 end
            WOW_PROJECT_MAINLINE=1
            WOW_PROJECT_ID=retail and 1 or 2
            function GetBuildInfo() return nil,nil,nil,120107 end
            """);
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,"PLAYER_LOGIN")
            assert(A.state.stripeEdge=="left" and A.state.stripeSize==2 and A.state.stripeOffset==0)
            A.state.stripeEdge=nil
            A.state.stripePosition=1
            A.state.stripeSize=3
            rootFrame.OnEvent(rootFrame,"PLAYER_LOGIN")
            assert(A.state.stripeEdge==nil and A.state.stripePosition==1 and A.state.stripeSize==3)
            """);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AiCommandOpensOptionsExplainsCommandsAndReloadsTheInterface(bool retail)
    {
        var lua=AddonTests.Runtime();
        lua.Globals["retail"]=retail;
        lua.DoString("""
            SlashCmdList={}
            function CreateFrame() return {RegisterEvent=function()end,SetScript=function()end,Hide=function()end} end
            if retail then
                Settings={RegisterCanvasLayoutCategory=function() return {GetID=function() return 41 end} end,
                    RegisterAddOnCategory=function() end,OpenToCategory=function(id) opened=id end}
            else
                InterfaceOptions_AddCategory=function(panel) registered=panel end
                InterfaceOptionsFrame_OpenToCategory=function(panel)
                    assert(panel==registered)
                    opened=41
                end
            end
            """);
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            assert(SLASH_AZEROTHAICOMPANION1=="/ai")
            local ai=SlashCmdList.AZEROTHAICOMPANION
            local messages={}
            A.Print=function(message) messages[#messages+1]=message end
            ai(" ")
            assert(opened==41 and #messages==0)
            opened=nil
            ai("help")
            local help=table.concat(messages," ")
            assert(not opened and help:find("/ai update reloads",1,true) and help:find("/ai refresh collects",1,true))
            A.state={collectContext=false}
            A.ExportObservation=function() error("Unexpected export") end
            local reloads=0
            local function reload() reloads=reloads+1 end
            if retail then C_UI={Reload=reload} else ReloadUI=reload end
            ai(" Update ")
            ai("update extra")
            assert(messages[#messages]=="Usage: /ai update")
            assert(reloads==1 and not A.state.collectContext)
            A.StripeCommand=function(action) last=action end
            for _,command in ipairs({"stripe","compact","legacy","top","bottom","left","right","unlock","lock","reset"}) do
                ai(" "..command.." ")
                assert(last==command)
            end
            ai("fps:4")
            ai("visual on")
            assert(A.state.visualUpdatesPerSecond==4 and A.state.visualLocationEnabled)
            A.state.collectorEvents={}
            A.diagnostics={}
            A.VisualUpdatesPerSecond=function() return 4 end
            ai("status")
            assert(messages[#messages]:find("Local export disabled",1,true))
            local exports=0
            A.ExportObservation=function() exports=exports+1 end
            ai("refresh")
            ai("stop")
            assert(not A.state.collectContext)
            ai("export")
            SlashCmdList.AZEROTHAICOMPANIONLEGACY("update")
            assert(exports==3 and A.state.collectContext and reloads==1)
            """);
    }

    [Fact]
    public void BindChangeAndObservedHearthstoneUseAreMajorButCountdownTicksAndRepeatedSameBindAreNot()
    {
        var lua=AddonTests.Runtime();
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/MapCollector.lua")));
        lua.DoString("""
            clock=1000;uptime=2000;map=1;bindName='Old Inn'
            time=function()return clock end;GetServerTime=function()return clock end;GetTime=function()return uptime end
            UnitGUID=function()return 'hearth-fixture'end;GetBindLocation=function()return bindName end;GetZoneText=function()return 'Zone'end
            C_Map={GetBestMapForUnit=function()return map end,GetMapInfo=function()return{parentMapID=0}end}
            C_TaxiMap={GetTaxiNodesForMap=function()return{}end}
            C_Container={PlayerHasHearthstone=function()return 900001 end,GetItemCooldown=function()return 2000,60,1 end}
            C_Item={GetItemSpell=function()return 'Hearthstone',123 end}
            A.collectors.client=function()return{flavor='Forever',version='1.60.1',build='71139'}end
            A.collectors.location=function()return{mapId=map,x=.2,y=.3}end
            A.Collect=function()A.sections={travel={status='partial',observedAt=clock,data=A.collectors.travel()}}end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,key,fn)self[key]=fn end};return rootFrame end
            """);
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export');assert(#A.state.collectorEvents==1)
            clock=1001;uptime=2001;bindName='New Inn';map=2
            rootFrame.OnEvent(rootFrame,'HEARTHSTONE_BOUND');rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==2 and A.state.collectorEvents[2].kind=='hearthstone_bind_changed')
            local observed=A.Json.decode(AzerothAICompanionExport).sections.travel.data.hearthstone
            assert(observed.bindName=='New Inn' and observed.bindMapId==2 and observed.currentTime==1001 and observed.readyAt==1060)
            clock=1002;uptime=2002;SlashCmdList.AZEROTHAICOMPANION('refresh')
            assert(#A.state.collectorEvents==2 and A.Json.decode(AzerothAICompanionExport).sections.travel.data.hearthstone.remainingSeconds==58)
            rootFrame.OnEvent(rootFrame,'HEARTHSTONE_BOUND');rootFrame.OnUpdate(rootFrame,1);assert(#A.state.collectorEvents==2)
            rootFrame.OnEvent(rootFrame,'UNIT_SPELLCAST_SUCCEEDED','player','not-saved',999);assert(#A.state.collectorEvents==2)
            rootFrame.OnEvent(rootFrame,'UNIT_SPELLCAST_SUCCEEDED','player','not-saved',123)
            assert(#A.state.collectorEvents==3 and A.state.collectorEvents[3].kind=='hearthstone_used')
            """);
    }

    [Fact]
    public void FlightWindowEvidenceIsCapturedBeforeAPlayerCanCloseItBetweenExportTicks()
    {
        var lua=AddonTests.Runtime();
        lua.DoString("""
            clock=1000;calls=0;known={flights={},fares={}}
            time=function()return clock end;UnitGUID=function()return 'flight-window-fixture'end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,key,fn)self[key]=fn end};return rootFrame end
            A.collectors.location=function()return{mapId=1,x=.2,y=.3}end
            A.Collect=function()A.sections={travel={status='partial',observedAt=clock,data=known}}end
            A.collectors.travel=function()
                calls=calls+1;assert(A.taxiOpen)
                known={flights={{id='flight:8',name='Observed origin',mapId=947,undiscovered=false,observedAt=clock,evidence='TaxiWindow'}},fares={}}
                return known,'partial'
            end
            """);
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export')
            rootFrame.OnEvent(rootFrame,'TAXIMAP_OPENED')
            assert(calls==1 and A.sections.travel.data.flights[1].evidence=='TaxiWindow')
            rootFrame.OnEvent(rootFrame,'TAXIMAP_CLOSED');rootFrame.OnUpdate(rootFrame,1)
            assert(A.Json.decode(AzerothAICompanionExport).sections.travel.data.flights[1].id=='flight:8')
            SlashCmdList.AZEROTHAICOMPANION('stop');rootFrame.OnEvent(rootFrame,'TAXIMAP_OPENED');assert(calls==1)
            """);
    }

    [Fact]
    public void NewFareIsOneMajorObservationWhileQuoteTimestampRefreshAndTransportDoNotCauseRepeatedAdvice()
    {
        var lua=AddonTests.Runtime();
        lua.DoString("""
            clock=1000;onTaxi=false;travelData={flights={},fares={}}
            time=function()return clock end;UnitGUID=function()return 'travel-fixture'end
            UnitOnTaxi=function()return onTaxi end;GetUnitSpeed=function()return 0 end
            SlashCmdList={};function CreateFrame()rootFrame={RegisterEvent=function()end,SetScript=function(self,key,fn)self[key]=fn end};return rootFrame end
            A.collectors.location=function()return{mapId=1455,x=.2,y=.3}end
            A.Collect=function()A.sections={travel={status='partial',observedAt=clock,data=travelData}}end
            """);
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN');rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export');assert(#A.state.collectorEvents==1)
            clock=1001;travelData.fares={{from='flight:1',to='flight:2',costCopper=55,observedAt=clock}}
            rootFrame.OnEvent(rootFrame,'TAXIMAP_OPENED');rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==2 and A.state.collectorEvents[2].kind=='travel_fares_changed')
            assert(A.Json.decode(AzerothAICompanionExport).blocked)
            clock=1002;onTaxi=true;rootFrame.OnEvent(rootFrame,'TAXIMAP_CLOSED');rootFrame.OnEvent(rootFrame,'PLAYER_CONTROL_LOST');rootFrame.OnUpdate(rootFrame,1)
            assert(A.Json.decode(AzerothAICompanionExport).blocked)
            clock=1003;travelData.fares[1].observedAt=clock;rootFrame.OnEvent(rootFrame,'PLAYER_MONEY');rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==2)
            clock=1004;onTaxi=false;rootFrame.OnEvent(rootFrame,'PLAYER_CONTROL_GAINED');rootFrame.OnUpdate(rootFrame,1)
            assert(not A.Json.decode(AzerothAICompanionExport).blocked and #A.state.collectorEvents==2)
            """);
    }

    [Fact]
    public void ObjectivesCompleteExportsWithinASecondAndDoesNotImplyTurnInOrRepeatOnLogNoise()
    {
        var lua = AddonTests.Runtime();
        lua.DoString("""
            clock=1000; complete=false; allCollections=0; questCollections=0
            time=function() return clock end
            UnitGUID=function() return 'Player-test' end
            SlashCmdList={}
            function CreateFrame() rootFrame={RegisterEvent=function() end,SetScript=function(self,key,fn) self[key]=fn end}; return rootFrame end
            A.collectors.location=function() return {mapId=1455,x=.2,y=.3} end
            A.collectors.quests=function()
                questCollections=questCollections+1
                return {active={{id=123,complete=complete,readyToTurnIn=complete}}}
            end
            A.Collect=function()
                allCollections=allCollections+1
                A.sections={quests={status='available',observedAt=clock,data=A.collectors.quests()}}
            end
            """);
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export')
            assert(#A.state.collectorEvents==1 and allCollections==1)
            complete=true
            for i=1,5 do rootFrame.OnEvent(rootFrame,'QUEST_LOG_UPDATE') end
            clock=1001; rootFrame.OnUpdate(rootFrame,1)
            local data=A.Json.decode(AzerothAICompanionExport)
            assert(allCollections==1 and questCollections==2)
            assert(data.sections.quests.observedAt==1001 and data.sections.quests.data.active[1].complete)
            assert(#data.events==2 and data.events[2].kind=='quest_objectives_completed')
            rootFrame.OnEvent(rootFrame,'QUEST_LOG_UPDATE'); rootFrame.OnEvent(rootFrame,'QUEST_COMPLETE')
            clock=1002; rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==2)
            rootFrame.OnEvent(rootFrame,'QUEST_TURNED_IN',123)
            clock=1003; rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==3 and A.state.collectorEvents[3].kind=='quest_turned_in')
            """);
    }
    [Fact]
    public void PositionSamplesEverySecondAndContextRefreshesEveryMinuteWithoutTimerEvents()
    {
        var lua = AddonTests.Runtime();
        lua.DoString("""
            clock=1000; collections=0
            time=function() return clock end
            UnitGUID=function() return 'character-1' end
            SlashCmdList={}
            function CreateFrame()
                rootFrame={RegisterEvent=function() end,SetScript=function(self,key,fn) self[key]=fn end}
                return rootFrame
            end
            A.collectors.location=function() return {mapId=1432,zone='Test',x=clock/10000,y=.5} end
            function A.Collect()
                collections=collections+1
                A.sections={client={status='available',observedAt=clock,
                    data={flavor='Forever',version='1.60.1',build='71139'}}}
            end
            """);
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export')
            assert(collections==1)
            for i=1,59 do clock=1000+i; rootFrame.OnUpdate(rootFrame,1) end
            local before=A.Json.decode(AzerothAICompanionExport)
            assert(collections==1 and before.telemetry.observedAt==1059)
            assert(before.sections.client.observedAt==1000 and #before.events==1 and before.events[1].kind=='session_started')
            clock=1060; rootFrame.OnUpdate(rootFrame,1)
            local minute=A.Json.decode(AzerothAICompanionExport)
            assert(collections==2 and minute.sections.client.observedAt==1060 and #minute.events==1)
            clock=1061; rootFrame.OnUpdate(rootFrame,1)
            local next=A.Json.decode(AzerothAICompanionExport)
            assert(collections==2 and next.telemetry.observedAt==1061 and #next.events==1)
            """);
    }

    [Fact]
    public void LoadingAndLogoutCannotReplaceInWorldMoneyAndGearWithClearedValues()
    {
        var lua = AddonTests.Runtime();
        lua.DoString("""
            time=function() return clock end
            clock=1000; money=12345; equipped=101; collections=0
            GetLocale=function() return 'enUS' end
            UnitGUID=function() return 'character-1' end
            SlashCmdList={}
            function CreateFrame()
                rootFrame={RegisterEvent=function() end,SetScript=function(self,key,fn) self[key]=fn end}
                return rootFrame
            end
            A.collectors.location=function() return {zone='Test'} end
            function A.Collect()
                collections=collections+1
                A.sections={character={status='available',observedAt=clock,data={moneyCopper=money}},
                    equipment={status='available',observedAt=clock,data={slots={{slot=16,itemId=equipped}}}}}
            end
            """);
        lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            SlashCmdList.AZEROTHAICOMPANION('export')
            rootFrame.OnUpdate(rootFrame,2)
            assert(AzerothAICompanionExport==nil and collections==0)
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            rootFrame.OnUpdate(rootFrame,2)
            local good=AzerothAICompanionExport
            local count=collections
            local data=A.Json.decode(good)
            assert(data.sections.character.data.moneyCopper==12345)
            assert(data.sections.equipment.data.slots[1].itemId==101)
            rootFrame.OnEvent(rootFrame,'PLAYER_LEAVING_WORLD')
            clock=1100; money=0; equipped=nil
            rootFrame.OnEvent(rootFrame,'PLAYER_MONEY')
            rootFrame.OnEvent(rootFrame,'BAG_UPDATE_DELAYED')
            rootFrame.OnUpdate(rootFrame,2)
            SlashCmdList.AZEROTHAICOMPANION('export')
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGOUT')
            local final=A.Json.decode(AzerothAICompanionExport)
            assert(collections==count and final.sections.character.observedAt==data.sections.character.observedAt)
            assert(final.sections.character.data.moneyCopper==12345 and final.sections.equipment.data.slots[1].itemId==101)
            assert(final.events[#final.events].kind=='session_ended')
            -- A real zero balance and an empty slot in-world remain valid observations.
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,false)
            rootFrame.OnUpdate(rootFrame,2)
            local refreshed=A.Json.decode(AzerothAICompanionExport)
            assert(refreshed.observedAt==1100 and refreshed.sections.character.data.moneyCopper==0)
            assert(refreshed.sections.equipment.data.slots[1].itemId==nil)
            -- Logout is safe even if PLAYER_LEAVING_WORLD was not delivered.
            local latest=AzerothAICompanionExport
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGOUT')
            local ended=A.Json.decode(AzerothAICompanionExport)
            assert(ended.sections.character.observedAt==A.Json.decode(latest).sections.character.observedAt)
            assert(ended.events[#ended.events].kind=='session_ended')
            """);
    }

    [Fact]
    public void ActiveAddonIsOnlyACollectorAndPositionSamplesDoNotCreateStrategicEvents()
    {
        var lua=AddonTests.Runtime();
        lua.DoString("""
            time=function() return 1000 end
            GetLocale=function() return 'enUS' end
            UnitGUID=function() return 'character-1' end
            InCombatLockdown=function() return false end
            GetUnitSpeed=function() return 1 end
            GetPlayerFacing=function() return 1.2 end
            SlashCmdList={}
            function CreateFrame()
                rootFrame={RegisterEvent=function() end,SetScript=function(self,key,fn) self[key]=fn end}
                return rootFrame
            end
            position=.2
            A.collectors.location=function() return {zone='Test zone',mapId=1,x=position,y=.5} end
            function A.Collect()
                A.sections={client={status='available',observedAt=1000,
                    data={flavor='Forever',version='1.60.1',build='71139'}}}
            end
            AzerothAICompanionBridgeInbox='This legacy inbox must not be read.'
            """);
        lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/CollectorCore.lua")));
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            assert(AzerothAICompanionExport==nil)
            SlashCmdList.AZEROTHAICOMPANION('export')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',true,false)
            rootFrame.OnUpdate(rootFrame,2)
            first=AzerothAICompanionExport
            assert(#A.state.collectorEvents==1)
            position=.7
            rootFrame.OnUpdate(rootFrame,2)
            assert(#A.state.collectorEvents==1)
            second=AzerothAICompanionExport
            rootFrame.OnEvent(rootFrame,'QUEST_ACCEPTED',123)
            rootFrame.OnUpdate(rootFrame,2)
            assert(#A.state.collectorEvents==2)
            questExport=AzerothAICompanionExport
            SlashCmdList.AZEROTHAICOMPANION('stop')
            assert(AzerothAICompanionExport==nil)
            """);
        var first=ObservationProtocol.Read(lua.Globals.Get("first").String);
        var second=ObservationProtocol.Read(lua.Globals.Get("second").String);
        Assert.Single(first.Events); Assert.Single(second.Events);
        Assert.Equal(.7,second.Telemetry!.Data!["x"]!.GetValue<double>());
        Assert.Equal(2,ObservationProtocol.Read(lua.Globals.Get("questExport").String).Events.Count);
        var toc=File.ReadAllText(Path.Combine(Root,"addon/AzerothAICompanion_Collector/AzerothAICompanion_Collector.toc"));
        Assert.DoesNotContain("BridgeInbox",toc); Assert.DoesNotContain("Batching.lua",toc); Assert.DoesNotContain("UI.lua",toc);
    }
}
