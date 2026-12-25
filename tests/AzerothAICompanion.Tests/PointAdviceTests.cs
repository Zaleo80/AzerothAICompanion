using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class PointAdviceTests
{
    private static string Root => TestRepository.Root;
    private static void Load(Script lua, string file) => lua.Call(lua.Globals.Get("module"),
        File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector", file)));

    [Fact]
    public void ForeverTraitsAndLegacyChallengesAreReadOnlyBoundedAndIndependentlyAvailable()
    {
        var lua = AddonTests.Runtime();
        lua.DoString("""
            time=function() return 1000 end
            A.state={}
            Constants={LegacyConsts={LEGACY_POINTS_TRAIT_CURRENCY_ID=4225,
                LEGACY_TREE_PROFESSIONS_ID=1187,LEGACY_TREE_ADVENTURE_ID=1188,LEGACY_TREE_PROGRESSION_ID=1189}}
            C_ClassTalents={GetActiveConfigID=function() return nil end}
            C_SpecializationInfo={GetActiveSpecGroup=function() return 2 end,
                GetCombatConfigIDForSpecGroup=function(group) assert(group==2); return 10 end}
            C_Spell={GetSpellName=function(id) assert(id==15); return "Example talent" end,
                GetSpellDescription=function(id) error("Unavailable") end}
            C_Traits={
                GetConfigIDByTreeID=function(tree) return 20 end,
                GetConfigInfo=function(id) return {treeIDs={11},name='Observed config'} end,
                ConfigHasStagedChanges=function(id) return true end,
                GetTreeNodes=function(tree) return {12,16} end,
                GetNodeInfo=function(config,node)
                    return {ranksPurchased=node==12 and 1 or 0,currentRank=node==12 and 1 or 0,
                        maxRanks=5,isVisible=true,isAvailable=true,entryIDs={13},activeEntry={entryID=13,rank=1}}
                end,
                GetEntryInfo=function(config,entry) return {definitionID=14} end,
                GetDefinitionInfo=function(id) return {spellID=15,overrideName='Observed choice'} end,
                CanPurchaseRank=function(config,node,entry) return node==16 end,
                GetNodeCost=function(config,node) return {{ID=4225,amount=1}} end,
                GetTreeCurrencyInfo=function(config,tree,exclude)
                    assert(exclude==true); return {{traitCurrencyID=4225,quantity=1,spent=2,maxQuantity=16}}
                end,
                GetTraitCurrencyForAchievement=function(currency,id) assert(currency==4225); return id==300 and 0 or 1 end,
                PurchaseRank=function() error('Must not spend points') end,
                CommitConfig=function() error('Must not commit changes') end
            }
            GetCategoryList=function() return {100} end
            GetCategoryNumAchievements=function() return 2 end
            GetAchievementInfo=function(id,index)
                if index then return index==1 and 200 or 300 end
                return id,'Observed challenge',10,id==200,nil,nil,nil,'Observed requirement',nil,nil,nil,false,false
            end
            GetNextAchievement=function(id) if id==200 then return 201 end end
            GetAchievementNumCriteria=function(id) return 1 end
            GetAchievementCriteriaInfo=function(id,index) return 'Reach observed level',5,false,24,25,nil,nil,8 end
            """);
        Load(lua, "Collectors.lua");
        Load(lua, "ProgressionCollectors.lua");
        lua.DoString("""
            local observed=A.Collect()
            assert(observed.talents.data.configId==10 and observed.talents.data.hasStagedChanges)
            assert(#observed.talents.data.allocatedNodes==1 and #observed.talents.data.purchasableEntries==1)
            assert(observed.talents.data.purchasableEntries[1].nodeId==16)
            assert(observed.talents.data.purchasableEntries[1].spellName=="Example talent")
            assert(observed.talents.data.purchasableEntries[1].spellDescription==nil)
            C_Spell.GetSpellDescription=function(id) assert(id==15); return "Observed rank effect" end
            assert(A.Collect().talents.data.purchasableEntries[1].spellDescription=="Observed rank effect")
            issecretvalue=function(value) return value=="Observed rank effect" end
            assert(A.Collect().talents.data.purchasableEntries[1].spellDescription==nil)
            issecretvalue=nil
            local legacy=observed.legacy.data
            assert(#legacy.trees==3 and legacy.trees[2].treeId==1188)
            assert(legacy.trees[1].data.treeCurrencies[1].currencies[1].quantity==1)
            assert(#legacy.challenges==2 and legacy.challenges[2].id==201)
            assert(legacy.challenges[1].completed and not legacy.challenges[1].earnedByMe)
            assert(legacy.challenges[2].criteria[1].requiredQuantity==25)
            GetAchievementCriteriaInfo=function() error('Restricted value') end
            observed=A.Collect()
            assert(observed.legacy.data.challengesStatus=='unavailable' and observed.legacy.data.challenges==nil)
            assert(observed.legacy.data.trees[1].status=='partial' and observed.talents.data.configId==10)
            GetAchievementNumCriteria=function() return 100000 end
            observed=A.Collect()
            assert(observed.legacy.data.challengesStatus=='unavailable')
            C_SpecializationInfo=nil
            observed=A.Collect()
            assert(observed.talents.status=='unavailable' and observed.legacy.data.trees[1].status=='partial')
            Constants=nil
            observed=A.Collect()
            assert(observed.legacy.status=='unavailable')
            """);
    }

    [Fact]
    public void PointJournalDistinguishesEarningSpendingRefundsAndDiscoveryWithoutRepeatingSharedCurrencies()
    {
        var lua = AddonTests.Runtime();
        lua.DoString("""
            clock=1000; quantity=0; spent=0; available=true; collections=0
            time=function() return clock end
            UnitGUID=function() return 'Player-points' end
            SlashCmdList={}
            function CreateFrame() rootFrame={RegisterEvent=function() end,SetScript=function(self,key,fn) self[key]=fn end}; return rootFrame end
            A.collectors.location=function() return {mapId=1455,x=.2,y=.3} end
            A.Collect=function()
                collections=collections+1
                local function traits(id)
                    return {configId=id,treeCurrencies={{treeId=11,currencies={{traitCurrencyID=42,quantity=quantity,spent=spent}}}}}
                end
                local legacy=traits(20)
                A.sections={talents={status=available and 'partial' or 'unavailable',data=available and traits(10) or nil},
                    legacy={status='partial',data={trees={{status='partial',data=legacy},{status='partial',data=legacy}}}}}
            end
            """);
        Load(lua, "CollectorCore.lua");
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export')
            assert(#A.state.collectorEvents==1)
            quantity=1
            rootFrame.OnEvent(rootFrame,'TRAIT_TREE_CURRENCY_INFO_UPDATED',11)
            clock=1001; rootFrame.OnUpdate(rootFrame,1)
            assert(collections==2 and #A.state.collectorEvents==3)
            assert(A.state.collectorEvents[2].kind=='talent_points_earned')
            assert(A.state.collectorEvents[3].kind=='legacy_points_earned')
            for i=1,5 do rootFrame.OnEvent(rootFrame,'TRAIT_CONFIG_UPDATED',20) end
            clock=1002; rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==3)
            quantity=0; spent=1
            rootFrame.OnEvent(rootFrame,'PLAYER_TALENT_UPDATE')
            clock=1003; rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==5 and A.state.collectorEvents[4].kind=='talent_points_changed')
            quantity=1; spent=0
            rootFrame.OnEvent(rootFrame,'TRAIT_CONFIG_UPDATED',20)
            clock=1004; rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==7 and A.state.collectorEvents[7].kind=='legacy_points_changed')
            available=false
            rootFrame.OnEvent(rootFrame,'PLAYER_TALENT_UPDATE')
            clock=1005; rootFrame.OnUpdate(rootFrame,1)
            available=true
            rootFrame.OnEvent(rootFrame,'PLAYER_TALENT_UPDATE')
            clock=1006; rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==7)
            -- Persisted baselines survive addon reload and do not label old points newly earned.
            """);
        Load(lua, "CollectorCore.lua");
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            clock=1007; rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==8 and A.state.collectorEvents[8].kind=='session_started')
            A.state.observedPointCurrencies=nil
            rootFrame.OnEvent(rootFrame,'TRAIT_CONFIG_UPDATED',20)
            clock=1008; rootFrame.OnUpdate(rootFrame,1)
            assert(#A.state.collectorEvents==10 and A.state.collectorEvents[9].kind=='talent_points_available')
            assert(A.state.collectorEvents[10].kind=='legacy_points_available')
            Constants={LegacyConsts={LEGACY_POINTS_TRAIT_CURRENCY_ID=42}}
            C_Traits={GetTraitCurrencyForAchievement=function(currency,id) return id==100 and 1 or 0 end}
            rootFrame.OnEvent(rootFrame,'ACHIEVEMENT_EARNED',100)
            rootFrame.OnEvent(rootFrame,'ACHIEVEMENT_EARNED',200)
            assert(#A.state.collectorEvents==11 and A.state.collectorEvents[11].kind=='legacy_challenge_completed')
            """);
    }
}
