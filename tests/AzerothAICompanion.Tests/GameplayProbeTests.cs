using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class GameplayProbeTests
{
    private static Script Runtime(bool retail)
    {
        var lua = AddonTests.Runtime();
        lua.Globals["retail"] = retail;
        lua.DoString("""
            WOW_PROJECT_MAINLINE=1; WOW_PROJECT_ID=retail and 1 or 2
            build=retail and '71586' or '71619'
            GetBuildInfo=function()
                if retail then return '12.1.7',build,'date',120107 end
                return '1.60.1',build,'date',16001
            end
            secret={}
            function issecretvalue(value) return rawequal(value,secret) end
            clock=1000
            function time() return clock end
            SlashCmdList={}; registered={}
            function CreateFrame()
                frame={RegisterEvent=function(self,key) registered[key]=true end,
                    SetScript=function(self,key,fn) self[key]=fn end}
                return frame
            end
            function fire(key,...) frame:OnEvent(key,...) end
            A.state={collectContext=true,collectorEvents={}}
            function sample()
                local result,status,_,observed=A.collectors.activities()
                if not result or not result.gameplay then return nil end
                local data=result.gameplay
                assert(status=='partial' and observed==clock and data.observedAt==clock)
                assert(not A.Json.encode(data):find('PRIVATE',1,true))
                return data
            end
            """);
        foreach (var name in new[] { "Collectors", "ProgressionCollectors", "ContextCollectors", "RetailCollectors", "CollectorCore" })
            lua.Call(lua.Globals.Get("module"), File.ReadAllText(Path.Combine(TestRepository.Root, "addon/AzerothAICompanion_Collector", name + ".lua")));
        lua.DoString("fire('PLAYER_ENTERING_WORLD',false,false)");
        return lua;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingRestrictedAndPartialValuesPreserveOtherFactsWithoutRefreshingTheRevision(bool retail)
    {
        Runtime(retail).DoString("""
            assert(sample()==nil)
            IsInGuild=function() return secret end
            GetCurrentRegion=function() return secret end
            UnitIsPVP=function() error('missing') end
            C_PvP={GetZonePVPInfo=function() return secret end, IsWarModeActive=function() return secret end}
            C_PetBattles={IsInBattle=function() return secret end}
            C_CurrencyInfo={GetCurrencyListSize=function() return secret end}
            C_ToyBox={GetNumFilteredToys=function() return secret end}
            assert(sample()==nil)
            IsInGuild=function() return false,'PRIVATE' end
            GetCurrentRegion=function() return 3 end
            UnitIsPVP=function(unit) assert(unit=='player'); return true end
            C_PvP.GetZonePVPInfo=function() return 'contested',false,'PRIVATE' end
            C_PvP.IsWarModeActive=function() return false end
            C_PvP.IsWarModeDesired=function() return true end
            local data=sample()
            assert(data.inGuild==false and data.pvpFlagged and data.regionId==3 and data.zonePvpType=='contested')
            assert(data.clientKey==(retail and 'Retail/12.1.7/71586' or 'Forever/1.60.1/71619'))
            if retail then assert(data.warModeActive==false) else assert(data.warModeActive==nil) end
            A.collectors={activities=A.collectors.activities,client=A.collectors.client}
            A.Collect(); local revision=A.state.version
            clock=1002; A.Collect({activities=true})
            assert(A.state.version==revision and A.sections.activities.observedAt==1002)
            IsInGuild=function() return true end
            A.Collect({activities=true})
            assert(A.state.version==revision+1 and A.sections.activities.data.gameplay.inGuild)
            """);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DuelNotificationsAreAnonymousAndIndependentAcrossBuildsAndWorldChanges(bool retail)
    {
        Runtime(retail).DoString("""
            assert(registered.DUEL_REQUESTED and registered.DUEL_FINISHED and registered.PLAYER_GUILD_UPDATE)
            fire('DUEL_REQUESTED','PRIVATE')
            local first=sample()
            assert(first.duelRequestedAt==1000 and not first.duelFinishedAt)
            clock=1002; fire('DUEL_FINISHED','PRIVATE')
            assert(sample().duelFinishedAt==1002 and sample().duelRequestedAt==1000)
            build='71234'
            assert(sample()==nil)
            clock=1004; fire('DUEL_FINISHED')
            assert(sample().duelFinishedAt==1004 and not sample().duelRequestedAt)
            fire('PLAYER_LEAVING_WORLD'); fire('PLAYER_ENTERING_WORLD')
            assert(sample()==nil)
            A.state.collectContext=false
            fire('DUEL_REQUESTED','PRIVATE')
            assert(sample()==nil and #A.state.collectorEvents==0)
            """);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToyAndEquippedAppearanceUsePositiveMatchedSourcesOnly(bool retail)
    {
        Runtime(retail).DoString("""
            C_ToyBox={GetNumFilteredToys=function() return 300 end,
                GetToyFromIndex=function(i) toyReads=(toyReads or 0)+1; if i==3 then return secret end; return i end}
            PlayerHasToy=function(id) if id==2 then return secret end; return id==1 end
            GetInventoryItemLink=function(_,slot) if slot==19 then return secret end; return 'PRIVATE'..slot end
            C_TransmogCollection={
                GetItemInfo=function(link) local key=tonumber(link:sub(8)); return key+100,key end,
                GetSourceInfo=function(key)
                    return {sourceID=key==2 and 20 or key,visualID=key==3 and 30 or 100+key,
                        isCollected=key==4 and secret or key<=4,canDisplayOnPlayer=true,name='PRIVATE'}
                end}
            local data=sample()
            assert(#data.toys==1 and data.toys[1].itemId==1 and data.toys[1].owned and toyReads==24)
            assert(#data.appearances==1 and data.appearances[1].sourceId==1 and data.appearances[1].visualId==101)
            C_TransmogCollection.GetSourceInfo=function() return secret end
            PlayerHasToy=nil
            assert(sample()==nil)
            """);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CurrencyListsAndSpecGroupsStayEditionScoped(bool retail)
    {
        Runtime(retail).DoString("""
            C_CurrencyInfo={GetCurrencyListSize=function() return 4 end,
                GetCurrencyListInfo=function(i)
                    return {currencyID=i+100,isHeader=i==2,discovered=i~=3,quantity=i==4 and secret or 0}
                end}
            C_ClassTalents={GetActiveConfigID=function() return 10 end}
            C_Traits={GetConfigInfo=function() return {treeIDs={1}} end, GetTreeNodes=function() return {} end}
            C_SpecializationInfo={GetActiveSpecGroup=function() return 2 end}
            local group=A.collectors.talents().activeSpecGroup
            if retail then
                assert(group==nil and sample()==nil)
                assert(A.collectors.currencies().balances[1].quantity==0)
            else
                local balances=sample().currencies
                assert(group==2 and #balances==1 and balances[1].currencyId==101 and balances[1].quantity==0)
            end
            C_SpecializationInfo.GetActiveSpecGroup=function() return secret end
            assert(A.collectors.talents().activeSpecGroup==nil)
            """);
    }

    [Fact]
    public void RecheckClientForEachProbeAndNeverBorrowAnEarlierDuel()
    {
        Runtime(true).DoString("""
            C_PetBattles={IsInBattle=function() return true end}
            C_CurrencyInfo={GetCurrencyListSize=function() return 1 end,
                GetCurrencyListInfo=function() return {currencyID=5,isHeader=false,discovered=true,quantity=3} end}
            fire('DUEL_REQUESTED','PRIVATE')
            local first=sample()
            assert(first.petBattle and first.duelRequestedAt==1000 and not first.currencies)
            fire('PLAYER_LEAVING_WORLD')
            retail=false; build='71619'; clock=1010
            fire('PLAYER_ENTERING_WORLD')
            local second=sample()
            assert(second.clientKey=='Forever/1.60.1/71619' and not second.petBattle and not second.duelRequestedAt)
            assert(second.currencies[1].currencyId==5 and second.currencies[1].quantity==3)
            fire('PLAYER_LEAVING_WORLD')
            retail=true; build='71586'; clock=1020
            fire('PLAYER_ENTERING_WORLD')
            local third=sample()
            assert(third.clientKey==first.clientKey and third.petBattle and not third.currencies and not third.duelRequestedAt)
            build='unknown'
            assert(sample()==nil and #A.state.collectorEvents==0)
            """);
    }

    [Fact]
    public void RatedObservationsUseCurrentBracketAndSeasonWithIndependentEndEvidence()
    {
        Runtime(true).DoString("""
            CONQUEST_BRACKET_INDEXES={1,2,4,7,9}
            GetCurrentArenaSeason=function() return 47 end
            GetPersonalRatedInfo=function(bracket) if bracket==2 then return secret end; return 1000+bracket,2000 end
            GetInstanceInfo=function() return 'PRIVATE','pvp',1,'mode',10,nil,nil,70 end
            C_PvP={IsMatchActive=function() return false end,
                IsRatedArena=function() return false end,IsRatedBattleground=function() return true end,
                IsRatedSoloRBG=function() return true end,IsBattleground=function() return true end,
                GetActiveMatchBracket=function() return 9 end}
            local data=sample()
            assert(data.match==nil and #data.ratings==4 and data.ratings[1].rating==1001)
            assert(data.ratings[4].seasonId==47 and data.ratings[4].bracket==9 and data.ratings[4].mode=='BattlegroundBlitz')
            C_PvP.IsMatchActive=function() return true end
            local match=sample().match
            assert(match.battleground and match.ratedBattleground and match.soloRbg and match.instanceId==70 and match.bracket==9)
            assert(match.active and match.seasonId==47)
            C_PvP.IsRatedArena=function() return true end
            assert(sample().match==nil)
            C_PvP.IsRatedBattleground=nil; C_PvP.IsRatedSoloRBG=nil; C_PvP.IsBattleground=nil
            C_PvP.GetActiveMatchBracket=function() return 7 end
            C_PvP.IsRatedSoloShuffle=function() return true end
            local arena=sample().match
            assert(arena.ratedArena and arena.soloShuffle and arena.bracket==7)
            C_PvP.IsMatchActive=function() return false end
            C_PvP.IsMatchComplete=function() return true end
            fire('PVP_MATCH_COMPLETE',0,80)
            local event=A.state.collectorEvents[1]
            assert(event.kind=='match_finished' and event.current.match.soloShuffle and event.current.match.bracket==7)
            C_PvP.IsMatchComplete=nil
            fire('PVP_MATCH_COMPLETE',1,81)
            assert(not A.state.collectorEvents[2].current.match)
            GetCurrentArenaSeason=function() return secret end
            assert(sample()==nil)
            """);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LoadedOrdersTrackedAchievementCreditAndBattlePresenceStayRetailOnly(bool retail)
    {
        Runtime(retail).DoString("""
            C_PetBattles={IsInBattle=function() return true end}
            Enum={ContentTrackingType={Achievement=2}}
            C_ContentTracking={GetTrackedIDs=function(k) assert(k==2); return {401,402,403,404} end}
            GetAchievementInfo=function(id)
                return id,'PRIVATE',nil,id~=403,nil,nil,nil,nil,nil,nil,nil,id==402,id==403,'PRIVATE'
            end
            GetAchievementNumCriteria=function() return 2 end
            GetAchievementCriteriaInfo=function(key,index)
                return 'PRIVATE',nil,true,nil,nil,'PRIVATE',nil,nil,nil,index==2 and secret or 678
            end
            C_CraftingOrders={GetCrafterOrders=function()
                orderReads=(orderReads or 0)+1
                return {{orderType=0,spellID=55,expirationTime=1050,customerName='PRIVATE',crafterGuid='PRIVATE',
                    reagents={{source=0,reagentInfo={reagent={itemID=123},quantity=2}}}},
                    {orderType=0,spellID=88,expirationTime=clock},{orderType=1,spellID=92,expirationTime=secret}}
            end}
            assert(not orderReads)
            local data=sample()
            if not retail then
                assert(not data and not registered.CRAFTINGORDERS_SHOW_CRAFTER and not orderReads)
                return
            end
            assert(data.petBattle and not data.orders and not orderReads)
            assert(#data.achievements==2 and data.achievements[1].id==401 and data.achievements[1].completed)
            assert(data.achievements[1].earnedByMe==false and #data.achievements[1].criteria==1)
            assert(data.achievements[1].criteria[1].id==678 and data.achievements[1].criteria[1].completed)
            fire('CRAFTINGORDERS_SHOW_CRAFTER')
            local orders=sample().orders
            assert(#orders==1 and orders[1].orderType==0 and orders[1].spellId==55 and orders[1].expiresAt==1050)
            assert(orders[1].reagents[1].itemId==123 and orders[1].reagents[1].quantity==2)
            clock=1050
            assert(not sample().orders)
            fire('CRAFTINGORDERS_HIDE_CRAFTER')
            assert(not sample().orders and orderReads==2 and #A.state.collectorEvents==0)
            """);
    }
}
