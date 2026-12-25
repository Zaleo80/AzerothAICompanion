using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class ExtendedContextTests
{
    private static Script Runtime()
    {
        var lua=AddonTests.Runtime();
        lua.DoString("clock=1000; time=function() return clock end; A.state={}");
        var root=Path.Combine(TestRepository.Root, "addon/AzerothAICompanion_Collector");
        foreach(var file in new[]{"Collectors.lua","ContextCollectors.lua"})
            lua.Call(lua.Globals.Get("module"),File.ReadAllText(Path.Combine(root,file)));
        return lua;
    }

    [Fact]
    public void BankIsObservedOnlyWhileOpenAndRetainsOriginalTimestampAfterCloseAndRestart()
    {
        Runtime().DoString("""
            A.collectors={bank=A.collectors.bank}
            local data,status=A.collectors.bank(); assert(data==nil and status=='unavailable')
            bankReads=0; NUM_BANKBAGSLOTS=1; NUM_BAG_SLOTS=4
            C_Container={GetContainerNumSlots=function(bag) bankReads=bankReads+1; return 1 end,
                GetContainerItemInfo=function(bag,slot) return {itemID=2840,stackCount=8} end}
            A.bankOpen=true; A.Collect()
            assert(A.sections.bank.status=='partial' and #A.sections.bank.data.contents==2, A.Json.encode(A.sections.bank))
            local reads=bankReads; A.bankOpen=false; clock=2000; A.Collect()
            assert(bankReads==reads and A.sections.bank.status=='stale' and A.sections.bank.observedAt==1000, A.Json.encode(A.sections.bank))
            assert(A.sections.bank.data.contents[1].stackCount==8)
            local saved=A.Json.encode(A.state); A.state=A.Json.decode(saved); clock=3000; A.Collect()
            assert(A.sections.bank.observedAt==1000 and bankReads==reads, A.Json.encode(A.sections.bank))
            A.bankOpen=true; Enum={BankType={Character=0}}
            C_Bank={CanViewBank=function(kind) return kind==0 end,
                FetchPurchasedBankTabData=function(kind) assert(kind==0); return {{ID=6},{ID=7}} end}
            A.Collect(); assert(A.sections.bank.data.contents[1].bag==6 and A.sections.bank.data.contents[2].bag==7)
            """);
    }

    [Fact]
    public void RecipeFiltersMergePositiveLearnedObservationsAndLinkedListsCannotReplacePlayerData()
    {
        Runtime().DoString("""
            A.tradeSkillOpen=true; ids={1,2,3}
            C_TradeSkillUI={GetFilteredRecipeIDs=function() return ids end,
                GetBaseProfessionInfo=function() return {professionID=164,professionName='Blacksmithing',skillLevel=48,maxSkillLevel=75} end,
                GetRecipeInfo=function(id) return {learned=id~=3,name='Recipe '..id,relativeDifficulty=0} end,
                GetRecipeSchematic=function(id) return {outputItemID=100+id,quantityMax=1,
                    reagentSlotSchematics={{quantityRequired=4,reagents={{itemID=2840}}}}} end}
            A.Collect()
            assert(A.sections.recipes.data.professions['164'].knownById['1'].reagents[1].quantityRequired==4)
            ids={2}; clock=1100; A.Collect()
            assert(A.sections.recipes.data.professions['164'].knownById['1']~=nil)
            assert(A.sections.recipes.data.professions['164'].knownById['3']==nil)
            A.tradeSkillOpen=false; clock=1200; A.Collect()
            assert(A.sections.recipes.status=='stale' and A.sections.recipes.observedAt==1100)
            A.tradeSkillOpen=true; C_TradeSkillUI.IsTradeSkillLinked=function() return true end; A.Collect()
            assert(A.sections.recipes.status=='unavailable')
            """);
    }

    [Fact]
    public void BookSwitchSkipsForeignRowsAndPreservesObservedSkillUpFlags()
    {
        Runtime().DoString("""
            A.tradeSkillOpen=true
            C_TradeSkillUI={
                GetFilteredRecipeIDs=function() return {1,2,3,4,5} end,
                GetBaseProfessionInfo=function() return {professionID=10,professionName='Book'} end,
                GetRecipeInfo=function(id) return {learned=true,name='Observed',canSkillUp=id==2} end,
                GetProfessionInfoByRecipeID=function(id)
                    if id==1 then return {professionID=11} end
                    if id==2 then return {professionID=10} end
                    if id==3 then return {professionID=13,parentProfessionID=10} end
                    if id==4 then error("Not loaded") end
                    return {professionID=99}
                end}
            issecretvalue=function(x) return x==99 end
            A.Collect()
            local known=A.sections.recipes.data.professions['10'].knownById
            assert(known['1']==nil and known['2'].professionID==10 and known['2'].canSkillUp==true)
            assert(known['3'].parentProfessionID==10 and known['3'].canSkillUp==false)
            assert(known['4'].professionID==nil and known['5'].professionID==nil)
            """);
    }

    [Fact]
    public void SpellBookExcludesFutureAndOffSpecAndGroupContextDoesNotInventAccess()
    {
        Runtime().DoString("""
            Enum={SpellBookSpellBank={Player=0},SpellBookItemType={Spell=1,FutureSpell=2}}
            C_SpellBook={GetNumSpellBookSkillLines=function() return 1 end,
                GetSpellBookSkillLineInfo=function() return {itemIndexOffset=0,numSpellBookItems=3} end,
                GetSpellBookItemInfo=function(i,bank) return {spellID=i,name='Spell',subName='Rank 2',
                    itemType=i==2 and 2 or 1,isOffSpec=i==3} end}
            IsInGroup=function() return true end; GetNumGroupMembers=function() return 2 end
            UnitExists=function() return true end; UnitClass=function() return 'Paladin','PALADIN' end
            UnitLevel=function() return 15 end; UnitGroupRolesAssigned=function(unit) return unit=='player' and 'HEALER' or 'TANK' end
            GetInstanceInfo=function() return 'Ironforge','none',0,'',0,nil,nil,0 end
            A.Collect()
            assert(#A.sections.spells.data.known==1 and A.sections.spells.data.known[1].rank=='Rank 2')
            assert(A.sections.party.data.grouped and #A.sections.party.data.members==2)
            assert(A.sections.party.data.members[2].role=='HEALER')
            assert(A.sections.progression.status=='partial' and A.sections.progression.data.access==nil)
            C_SpellBook.GetSpellBookItemInfo=function() error('restricted') end; A.Collect()
            assert(A.sections.spells.status=='unavailable' and A.sections.party.status=='partial')
            """);
    }
}
