using System.Text.Json;
using AzerothAICompanion.Core;
using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class RetailCollectorTests
{
    private static Script Runtime(string setup = "")
    {
        var lua = AddonTests.Runtime();
        lua.DoString("""
            WOW_PROJECT_MAINLINE=1; WOW_PROJECT_ID=1
            GetBuildInfo=function() return '12.1.7','71586','date',120107 end
            UnitGUID=function() return 'Player-101-AAABBBCC' end
            UnitName=function() return 'Fixture','Realm' end
            UnitClass=function() return 'Mage','MAGE' end
            UnitRace=function() return 'Human','Human' end
            UnitFactionGroup=function() return 'Alliance' end
            GetRealmName=function() return 'Realm' end
            UnitLevel=function() return 80 end
            UnitXP=function() return 0 end; UnitXPMax=UnitXP; GetMoney=UnitXP; GetXPExhaustion=UnitXP
            GetLocale=function() return 'enUS' end
            GetZoneText=function() return 'Zone' end
            C_Map={GetBestMapForUnit=function() return 42 end}
            clock=1000; time=function() return clock end
            restricted={}; issecretvalue=function(x) return rawequal(x,restricted) end
            SlashCmdList={}; registered={}
            function CreateFrame()
                rootFrame={RegisterEvent=function(self,key) registered[key]=true end,
                    SetScript=function(self,key,fn) self[key]=fn end}
                return rootFrame
            end
            function fire(key,...) rootFrame:OnEvent(key,...) end
            """ + "\n" + setup);
        foreach (var name in new[] {"Collectors","ProgressionCollectors","ContextCollectors","MapCollector","RetailCollectors","CollectorCore"})
            lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(TestRepository.Root, "addon/AzerothAICompanion_Collector", name+".lua")));
        return lua;
    }

    [Theory]
    [InlineData("GetBuildInfo=function() return '1.60.1','71139','date',16001 end")]
    [InlineData("WOW_PROJECT_ID=2")]
    [InlineData("GetBuildInfo=function() return '12.1.6','1','date',120107 end")]
    public void OtherClientsNeverRegisterMainlineCollectors(string setup) =>
        Runtime(setup).DoString("assert(A.collectors.legacy and not A.WorldQuestMarkers and not A.JournalEntrances and not A.RetailAreaLayers and not A.retailEvents and not registered.WEEKLY_REWARDS_UPDATE and not A.collectors.currencies)");

    [Fact]
    public void MainlineExportPreservesQuestScopeAndRefreshesWithoutJournalEvents()
    {
        var lua = Runtime();
        lua.DoString("""
            C_QuestLog={GetNumQuestLogEntries=function() return 1,1 end,
                GetInfo=function() return {questID=7,title='Quest',campaignID=11,isStory=true,level=80} end,
                IsComplete=function() return false end,IsQuestFlaggedCompletedOnAccount=function() return true end,
                IsWorldQuest=function(id) return id==8 end}
            C_TaskQuest={GetQuestsOnMap=function() return {{mapID=42,questID=8,x=.4},{mapID=40,questID=8},{mapID=42,questID=7}} end,
                GetQuestTimeLeftSeconds=function() return 60 end}
            C_CampaignInfo={GetAvailableCampaigns=function() return {11} end,GetCurrentChapterID=function() return 12 end,
                GetCampaignChapterInfo=function() return {name='Chapter'} end}
            C_WeeklyRewards={GetActivities=function() return {{type=1,index=1,progress=clock-1000,threshold=2}} end}
            C_SpecializationInfo={GetSpecialization=function() return 1 end,
                GetSpecializationInfo=function() return 12,'Spec',nil,nil,'DAMAGER',4 end}
            fire('PLAYER_LOGIN'); fire('PLAYER_ENTERING_WORLD',true,false); rootFrame:OnUpdate(1)
            first=AzerothAICompanionExport
            clock=1005; fire('WEEKLY_REWARDS_UPDATE'); fire('CHALLENGE_MODE_COMPLETED'); rootFrame:OnUpdate(1)
            """);
        var first = ObservationProtocol.Read(lua.Globals.Get("first").String);
        var current = ObservationProtocol.Read(lua.Globals.Get("AzerothAICompanionExport").String);
        Assert.Equal("session_loaded",Assert.Single(first.Events).Kind);
        Assert.Equal(first.Events.Count, current.Events.Count);
        var sections = current.Sections;
        var expected = ("client character statistics quests completedQuests inventory discovery mounts stablePets equipment " +
            "equipmentSets professions reputation talents bank companions titles spells recipes party progression activities " +
            "trainer merchant auctions travel campaigns worldQuests renown currencies weeklyRewards mythicPlus delves " +
            "professionSpecializations itemUpgrade").Split(' ');
        Assert.Equal(expected.Order(), sections.Keys.Order());
        Assert.NotNull(current.Telemetry);
        Assert.Equal("unavailable", sections["activities"].Status);
        Assert.DoesNotContain("legacy", sections.Keys);
        Assert.Equal(5, sections["weeklyRewards"].Data!["slots"]![0]!["progress"]!.GetValue<int>());
        Assert.Equal(1000, sections["campaigns"].ObservedAt);
        Assert.Equal("Chapter", sections["campaigns"].Data!["campaigns"]![0]!["chapterName"]!.GetValue<string>());
        Assert.Equal("DAMAGER",sections["character"].Data!["specialization"]!["role"]!.GetValue<string>());
        var offer = Assert.Single(sections["worldQuests"].Data!["offers"]!.AsArray());
        Assert.Null(offer!["x"]);
        Assert.Equal(1060, offer["expiresAt"]!.GetValue<int>());
        Assert.False(sections["quests"].Data!["active"]![0]!["complete"]!.GetValue<bool>());
        var state = ContextMerger.Apply(null,new(1,"snapshot",current.CharacterId,current.SessionId,
            current.ExportId,0,1,current.ObservedAt,sections,[]));
        Assert.Equal(1060,GameDataSnapshot.CharacterRecords(state,1060)
            .Single(r=>r.Id=="worldQuests/offers/0").Provenance.ExpiresAt);
        var compact = CompactAdviceContext.Sections(state,sectionLimit:1);
        Assert.Equal("weeklyRewards/slots",compact["weeklyRewards"].Data!["slots"]!["observationId"]!.GetValue<string>());
        var plan = JsonSerializer.SerializeToNode(QuestDifficulty.PlanningContext(state),Protocol.Json)!;
        Assert.True(plan["quests"]![0]!["retail"]!["accountCompletionFlag"]!.GetValue<bool>());
        Assert.Equal(1005, GameDataSnapshot.CharacterRecords(state,1005).Single(r=>r.Id=="weeklyRewards/slots/0").Provenance.ObservedAt);
        lua.DoString("clock=1006; fire('QUEST_TURNED_IN',7); rootFrame:OnUpdate(1)");
        var after = ObservationProtocol.Read(lua.Globals.Get("AzerothAICompanionExport").String);
        Assert.Equal(1006,after.Sections["campaigns"].ObservedAt);
        Assert.Equal(1005,after.Sections["weeklyRewards"].ObservedAt);
    }

    [Fact]
    public void UnlearnedReferencesKeepObservedFactionWithoutUnlockingTravel()
    {
        var lua=Runtime();
        lua.DoString("""
            A.state={}
            C_TaxiMap={GetTaxiNodesForMap=function()return {
                {nodeID=2,name='Observed station',isUndiscovered=true,faction=2},
                {nodeID=4,name='Restricted',isUndiscovered=true,faction=restricted}
            } end}
            local data=A.collectors.travel()
            assert(#data.flights==2 and data.flights[1].faction=='Alliance' and data.flights[2].faction==nil)
            exported=A.Json.encode(data)
            """);
        var state=RetailTests.State();
        var atlas=RetailAtlas.For(state);
        state.Sections["travel"]=new("partial",1000,System.Text.Json.Nodes.JsonNode.Parse(lua.Globals.Get("exported").String)!.AsObject());
        var saved=TravelEvidence.Merge(state);
        state.Sections.Remove("travel");
        state=state with {TravelKnowledge=saved};
        Assert.Empty(atlas.ObservedFlightPoints(state,[]));
        state.Sections["character"].Data!["faction"]="Horde";
        Assert.Empty(atlas.ObservedFlightPoints(state,[]));
        state.Sections["character"].Data!["faction"]="Alliance";
        var pin=Assert.Single(atlas.ObservedFlightPoints(state,[]));
        Assert.Equal("flight:2",pin.Id);
        Assert.Equal(84,pin.MapId);
        Assert.True(pin.FlightUndiscovered);
        Assert.True(MapRelevance.Includes(pin,state));
        Assert.Empty(atlas.LearnedPoints(state,[]));
        Assert.Empty(atlas.ObservedFlightPoints(state,[pin]));
        var direct=state with {TravelKnowledge=null,MapObservation=new("partial",1002,
            System.Text.Json.Nodes.JsonNode.Parse("""
                {"mapId":84,"layers":{"flights":"available"},"points":[
                  {"id":"flight:2","category":"Flight","mapId":84,"name":"Station","flightUndiscovered":true,"faction":"Alliance"}
                ]}
                """)!.AsObject())};
        Assert.Equal("Alliance",Assert.Single(TravelEvidence.Merge(direct).Flights).Faction);
        Assert.Equal(pin.Id,Assert.Single(atlas.ObservedFlightPoints(direct,[])).Id);
        Assert.DoesNotContain(pin.Id,NavigationPlanner.Access(state));
        Assert.Empty(atlas.ObservedFlightPoints(RetailTests.State(false) with {TravelKnowledge=saved},[]));
        var learned=state with {TravelKnowledge=new(RetailAtlas.Client,[
            new(pin.Id,pin.Name,pin.MapId,false,1001,"TaxiWindow"),..saved.Flights],[])};
        Assert.False(Assert.Single(atlas.ObservedFlightPoints(learned,[])).FlightUndiscovered);
        Assert.Contains(pin.Id,NavigationPlanner.Access(learned));
        state.Sections["client"].Data!["build"]="71587";
        Assert.Empty(atlas.ObservedFlightPoints(state,[]));
        Assert.Empty(TravelEvidence.Merge(state).Flights);
    }

    [Fact]
    public void RetailAreaListsShareIdentityAndRejectExpiredLockedOrInaccessibleRows()
    {
        var lua=Runtime();
        lua.DoString("""
            C_AreaPoiInfo={
                GetAreaPOIForMap=function() return {1,2,3,4,5,6,7,8,9,10,11} end,
                GetDelvesForMap=function() return {2,3} end,
                GetDragonridingRacesForMap=function() return {4} end,
                GetEventsForMap=function() return {5,6,7,8} end,
                GetQuestHubsForMap=function() return {9} end,
                IsAreaPOITimed=function(id) return id>=5 and id<=7 end,
                GetAreaPOISecondsLeft=function(id) if id==7 then return restricted end return 20 end,
                GetAreaPOIInfo=function(map,id)
                    assert(map==42)
                    if id==10 then error("not loaded") end
                    return {areaPoiID=id, name="Marker "..id, isCurrentEvent=id~=6, isLocked=id==3,
                        position={GetXY=function() if id==11 then return restricted,.5 end return .4,.5 end}}
                end}
            local map=A.ObserveMap(42)
            assert(#map.data.points==5 and map.data.layers.questHubs=="available")
            exportedMap=A.Json.encode(map)
            C_AreaPoiInfo.GetDragonridingRacesForMap=function() error("unknown") end
            local partial=A.ObserveMap(42)
            assert(partial.data.layers.races=="unavailable" and partial.data.layers.delves=="available")
            assert(#A.ObserveMap(43).data.points==0)
            """);
        var map=JsonSerializer.Deserialize<ObservedSection>(lua.Globals.Get("exportedMap").String,Protocol.Json)!;
        var state=RetailTests.State() with {MapObservation=map,Telemetry=null};
        state.Sections.Remove("zone");
        var live=PlayerMapSnapshot.From(state,1019);
        Assert.Equal(5,live.Points.DistinctBy(p=>p.Id).Count());
        Assert.Equal(new[]{"Delve","Dragonriding race","Event","Landmark","Quest hub"},
            live.Points.Select(p=>p.AreaKind).Order(StringComparer.Ordinal));
        var timed=Assert.Single(live.Points,p=>p.AreaKind=="Event");
        Assert.Equal(1020,timed.MarkerExpiry);
        Assert.Equal(1020,GameDataSnapshot.CharacterRecords(state,1019).Single(r=>r.Id=="observed:area:5").Provenance.ExpiresAt);
        Assert.All(live.Points,p=>Assert.True(p.QuestId==null && !p.NextStep && !p.RouteDestination));
        Assert.Empty(RetailAtlas.PreferObservedPoints([timed with {Id="retail:area:5",AreaKind=null}],live.Points));
        Assert.Equal(4,PlayerMapSnapshot.From(state,1020).Points.Count);
        Assert.Empty(PlayerMapSnapshot.From(RetailTests.State(false) with {MapObservation=map,Telemetry=null},1019).Points);
        state.Sections["client"].Data!["build"]="71587";
        Assert.Empty(PlayerMapSnapshot.From(state,1019).Points);
    }

    [Fact]
    public void JournalEntranceUsesIdentityEvenWithALocalizedTitle()
    {
        var lua=Runtime();
        lua.DoString("""
            C_EncounterJournal={GetDungeonEntrancesForMap=function(zone)
                assert(zone==42)
                return {
                    {areaPoiID=6500,journalInstanceID=63,name="Localized",position={GetXY=function() return .4,.6 end}},
                    {areaPoiID=6501,journalInstanceID=63,name="Restricted",position={GetXY=function() return restricted,.6 end}},
                    {areaPoiID=6502,journalInstanceID=63,name="Off map",position={GetXY=function() return .4,1.2 end}}}
            end}
            assert(not A.JournalEntrances(41))
            local map=A.ObserveMap(42)
            assert(map.data.layers.entrances=="available" and #map.data.points==1)
            exportedMap=A.Json.encode(map)
            """);
        var map=JsonSerializer.Deserialize<ObservedSection>(lua.Globals.Get("exportedMap").String,Protocol.Json)!;
        var state=RetailTests.State() with {MapObservation=map,Telemetry=null};
        state.Sections.Remove("zone");
        var pin=Assert.Single(PlayerMapSnapshot.From(state).Points);
        Assert.Equal("Dungeon",pin.Category);
        Assert.Equal(63,pin.JournalInstanceId);
        Assert.Equal("Localized",pin.Name);
        var floor=Assert.Single(AzerothAICompanion.Bridge.InstanceGuideLinks.ForPoi(pin,state));
        Assert.Equal(36,floor.Instance!.GameMapId);
        Assert.Empty(AzerothAICompanion.Bridge.InstanceGuideLinks.ForPoi(pin,RetailTests.State(false)));
        var second=pin with {Id="retail:area:7777"};
        var community=pin with {Id="retail:INSTANCE_EXAMPLE",Source="Mapzeroth Modern"};
        Assert.Equal(second,Assert.Single(RetailAtlas.PreferObservedPoints([pin with {X=.2},community,second],[pin])));
        state.Sections["client"].Data!["build"]="71587";
        Assert.Empty(PlayerMapSnapshot.From(state).Points);
        Assert.Empty(AzerothAICompanion.Bridge.InstanceGuideLinks.ForPoi(pin,state));
    }

    [Fact]
    public void WorldQuestMarkersAreTimedMapEvidenceOnly()
    {
        var lua=Runtime();
        lua.DoString("""
            C_QuestLog={IsWorldQuest=function(q) return q~=5 end}
            C_TaskQuest={
                GetQuestsOnMap=function() return {
                    {mapID=42,questID=1,x=.3,y=.4},{mapID=42,questID=1,x=.3,y=.4},
                    {mapID=43,questID=2,x=.3,y=.4},{mapID=42,questID=3,x=restricted,y=.4},
                    {mapID=42,questID=4,x=.3,y=.4},{mapID=42,questID=5,x=.3,y=.4},
                    {mapID=42,questID=6,x=1.1,y=.4}} end,
                GetQuestInfoByQuestID=function() return 'Task' end,
                GetQuestTimeLeftSeconds=function(q) if q~=4 then return 60 end end}
            assert(not A.WorldQuestMarkers(43))
            local map=A.ObserveMap(42)
            assert(map.data.layers.worldQuests=='available' and #map.data.points==1)
            assert(not A.collectors.worldQuests().offers[1].x)
            exportedMap=A.Json.encode(map)
            """);
        var map=JsonSerializer.Deserialize<ObservedSection>(lua.Globals.Get("exportedMap").String,Protocol.Json)!;
        var state=RetailTests.State() with {MapObservation=map,Telemetry=null};
        state.Sections.Remove("zone");
        var pin=Assert.Single(PlayerMapSnapshot.From(state,1059).Points);
        Assert.Equal("worldquest:1",pin.Id);
        var place=new AzerothAICompanion.Bridge.Place(pin.Name,42,pin.Category){Sources=[pin]};
        var live=PlayerMapSnapshot.From(state,1059);
        Assert.False(place.LostOffer(live,1059));
        Assert.True(place.LostOffer(live,1060));
        Assert.True(place.LostOffer(live with {Points=[]},1059));
        Assert.Null(pin.QuestId);
        Assert.False(pin.QuestStart || pin.NextStep || pin.RouteDestination);
        Assert.Equal(1060,GameDataSnapshot.CharacterRecords(state,1059).Single(r=>r.Id=="observed:worldquest:1").Provenance.ExpiresAt);
        Assert.Empty(PlayerMapSnapshot.From(state,1060).Points);
        Assert.False(MapRelevance.Includes(pin,state));
        Assert.Empty(PlayerMapSnapshot.From(RetailTests.State(false) with {MapObservation=map,Telemetry=null},1059).Points);
        state.Sections["client"].Data!["build"]="71587";
        Assert.Empty(PlayerMapSnapshot.From(state,1059).Points);
        state.Sections["client"].Data!["build"]="71586";
        map.Data!["points"]!.AsArray().Add(JsonSerializer.SerializeToNode(
            new MapPoi("quest:1",42,"Active","Quest",.5,.6,"Game",QuestId:1),Protocol.Json));
        Assert.Equal("quest:1",Assert.Single(PlayerMapSnapshot.From(state,1059).Points).Id);
    }

    [Fact]
    public void RestrictedFieldsAndUnavailableApisDoNotInventProgress() => Runtime().DoString("""
        C_CurrencyInfo={GetCurrencyListSize=function() return 500 end,
            GetCurrencyListInfo=function(i)
                if i==2 then error('unavailable') end
                return {isHeader=i==1,discovered=i~=3,currencyID=i,name=restricted,quantity=0,isAccountWide=false}
            end}
        local balances=A.collectors.currencies().balances
        assert(#balances==157 and balances[1].quantity==0 and balances[1].name==nil and balances[1].isAccountWide==false)
        C_MajorFactions={GetMajorFactionIDs=function() return {1,2} end,
            GetMajorFactionData=function(i) return {factionID=1,renownLevel=4,renownReputationEarned=restricted} end}
        local factions=A.collectors.renown().factions
        assert(#factions==1 and factions[1].renownLevel==4 and not factions[1].renownReputationEarned)
        C_MythicPlus={GetRunHistory=function() return {{thisWeek=true,completed=false},{thisWeek=false,completed=true},
            {thisWeek=true,completed=true,level=5}} end,GetOwnedKeystoneLevel=function() return 6 end}
        local runs=A.collectors.mythicPlus()
        assert(#runs.completedThisWeek==1 and runs.completedThisWeek[1].level==5 and not runs.keystone)
        C_DelvesUI={GetActiveDelveTier=function() return {tier=4,suggestedILvl=200} end}
        assert(A.collectors.delves().activeTier.tier==4)
        assert(select(2,A.collectors.weeklyRewards())=='unavailable')
        C_SeasonInfo={GetCurrentDisplaySeasonID=function() return 7 end}
        C_PerksActivities={GetPerksActivitiesInfo=function() return {activePerksMonth=4,secondsRemaining=360,
            activities={{ID=1,tracked=true,completed=false},{ID=2,inProgress=true},{ID=3,completed=true}},
            thresholds={{thresholdOrderIndex=1,requiredContributionAmount=100}}} end}
        local activities=A.collectors.activities().retail
        assert(activities.displaySeasonID==7 and activities.travelersLog.expiresAt==1360)
        assert(#activities.travelersLog.objectives==2 and activities.travelersLog.objectives[1].completed==false)
        """);

    [Fact]
    public void PersonalRanksAndVisibleUpgradeCostsStayScoped() => Runtime().DoString("""
        C_TradeSkillUI={GetAllProfessionTradeSkillLines=function() return {6,7} end,
            GetProfessionInfoBySkillLineID=function(key) return {professionID=key,skillLevel=key-6,parentProfessionID=2} end}
        C_ProfSpecs={GetConfigIDForSkillLine=function() return 4 end,
            GetCurrencyInfoForSkillLine=function() return {numAvailable=0} end,
            GetSpecTabIDsForSkillLine=function() return {12} end,GetStateForTab=function(tab,config) return tab+config end}
        local skill=A.collectors.professionSpecializations().professions
        assert(#skill==1 and skill[1].tabs[1].state==16 and skill[1].knowledge.numAvailable==0)
        C_TradeSkillUI.GetBaseProfessionInfo=function() return {professionID=2} end
        C_TradeSkillUI.GetChildProfessionInfos=function() return {
            {professionID=9,parentProfessionID=2,skillLevel=4,expansionName='Expansion'},
            {professionID=10,parentProfessionID=3,skillLevel=40}} end
        assert(not A.collectors.professionSpecializations().visibleExpansions)
        A.tradeSkillOpen=true
        local expansions=A.collectors.professionSpecializations().visibleExpansions
        assert(#expansions==1 and expansions[1].expansionName=='Expansion')
        C_TradeSkillUI.IsTradeSkillLinked=function() return true end
        assert(A.collectors.professionSpecializations()==nil)
        GetInventoryItemID=function(_,slot) if slot==1 then return 42 end end
        GetInventoryItemLink=function() return 'item:42:1:' end
        C_Item={GetItemInfo=function() return 'Item','item:42',3,90 end,
            GetDetailedItemLevelInfo=function(link) if link=='item:42:1:' then return 100 end end}
        local worn=A.collectors.equipment().slots[1]
        assert(worn.itemLevel==100 and worn.baseItemLevel==90)
        Enum={PlayerInteractionType={ItemUpgrade=2}}
        C_PlayerInteractionManager={IsInteractingWithNpcOfType=function() return visible end}
        C_ItemUpgrade={GetItemUpgradeItemInfo=function() queried=true; return {currUpgrade=1,maxUpgrade=4,
            upgradeLevelInfos={{upgradeLevel=2,currencyCostsToUpgrade={{currencyID=1,cost=10}}}}} end}
        assert(A.collectors.itemUpgrade()==nil and not queried)
        visible=true; assert(A.collectors.itemUpgrade().item.levels[1].currencyCosts[1].cost==10)
        """);
}
