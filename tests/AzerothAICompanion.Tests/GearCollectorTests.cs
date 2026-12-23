using MoonSharp.Interpreter;

namespace AzerothAICompanion.Tests;

public sealed class GearCollectorTests
{
    private static string Root => TestRepository.Root;
    private static Script Runtime()
    {
        var lua = AddonTests.Runtime();
        lua.DoString("""
            time=function() return 1000 end
            NUM_BAG_SLOTS=4
            A.state={}
            bagItems={ [0]={
                [1]={itemID=101,hyperlink='item:101:enchanted',stackCount=1,isBound=false},
                [2]={itemID=102,hyperlink='item:102',stackCount=5,isBound=true},
                [3]={itemID=103,hyperlink='item:103',stackCount=1,isBound=false}
            }}
            pending=true
            C_Container={
                GetContainerNumSlots=function(bag) assert(bag>=0 and bag<=4); return bag==0 and 4 or 0 end,
                GetContainerItemInfo=function(bag,slot) return bagItems[bag] and bagItems[bag][slot] end
            }
            C_Item={
                GetItemInfo=function(link)
                    if link=='item:103' and pending then return nil end
                    if link=='item:102' then return 'Food',link,1,1,0,'Consumable','Food',20,'',0,25 end
                    return 'Observed sword',link,2,18,16,'Weapon','Sword',1,'INVTYPE_2HWEAPON',0,0,2,8,2
                end,
                RequestLoadItemDataByID=function(id) requested=id end,
                GetItemStats=function(link)
                    assert(link~='item:102')
                    return {ITEM_MOD_STRENGTH_SHORT=link=='item:101:enchanted' and 7 or 2}
                end
            }
            C_TooltipInfo={
                GetBagItem=function(bag,slot)
                    return {lines={{leftText='20 - 30 Damage',rightText='Speed 3.00'},
                        {leftText='Requires Level 16',leftColor={r=1,g=0,b=0}},
                        {leftText='Equip: Observed special effect'}}}
                end,
                GetInventoryItem=function(unit,slot)
                    assert(unit=='player' and slot==16)
                    return {lines={{leftText='10 - 15 Damage',rightText='Speed 2.50'}}}
                end
            }
            GetInventoryItemID=function(unit,slot) if slot==16 then return 104 end end
            GetInventoryItemLink=function(unit,slot) return 'item:104:equipped-enchant' end
            GetInventoryItemDurability=function(slot) return 15,20 end
            """);
        Load(lua, "Collectors.lua");
        return lua;
    }

    private static void Load(Script lua, string file) => lua.Call(lua.Globals.Get("module"),
        File.ReadAllText(Path.Combine(Root, "addon/AzerothAICompanion_Collector", file)));

    [Fact]
    public void ReagentBagIsScannedOnceAndNeverExtendsIntoBankSlots()
    {
        Runtime().DoString("""
            Enum={BagIndex={ReagentBag=5}}
            bagItems[5]={[1]={itemID=102,hyperlink='item:102',stackCount=7}}
            C_Container.GetContainerNumSlots=function(bag) assert(bag<=5); return bag==5 and 1 or 0 end
            for _,last in ipairs({4,5}) do
                NUM_TOTAL_EQUIPPED_BAG_SLOTS=last
                local inventory=A.collectors.inventory()
                assert(#inventory.bags==6 and inventory.carriedBagCoverage=='complete')
                assert(inventory.bags[1].regularBagSlot==false and inventory.bags[6].regularBagSlot==false)
                assert(inventory.bags[2].regularBagSlot and inventory.bags[5].regularBagSlot)
                assert(#inventory.contents==1 and inventory.contents[1].bag==5 and inventory.contents[1].stackCount==7)
            end
            C_Container.GetContainerNumSlots=function(bag) return bag==0 and 3 or bag==5 and 8 or 0 end
            local full=A.collectors.inventory()
            assert(full.freeSlots==7 and full.regularTotalSlots==3 and full.regularFreeSlots==0)
            """);
    }

    [Fact]
    public void CarriedGearAndEquippedItemsRetainInstanceStatsRequirementsAndTooltips()
    {
        var lua = Runtime();
        lua.DoString("""
            local inventory,status=A.collectors.inventory()
            assert(status=='partial' and inventory.pendingItemCount==1)
            assert(#inventory.items==2 and requested==103)
            assert(#inventory.contents==3 and inventory.contents[2].name=='Food' and inventory.contents[2].stackCount==5)
            assert(inventory.contents[2].quality==1 and inventory.contents[2].isBound==true)
            assert(inventory.contents[2].maximumStackCount==20 and inventory.contents[2].vendorPriceCopper==25)
            assert(inventory.contents[1].link=='item:101:enchanted' and inventory.contents[1].isBound==false)
            assert(inventory.contents[1].bindType==2)
            assert(inventory.contents[3].vendorPriceCopper==nil and inventory.contents[3].quality==nil)
            local item=inventory.items[1]
            assert(item.itemId==101 and item.bag==0 and item.slot==1 and item.isBound==false)
            assert(item.link=='item:101:enchanted' and item.stats.ITEM_MOD_STRENGTH_SHORT==7)
            assert(item.requiredLevel==16 and item.equipLocation=='INVTYPE_2HWEAPON' and item.bindType==2)
            assert(item.tooltip[1].left=='20 - 30 Damage' and item.tooltip[1].right=='Speed 3.00')
            assert(item.tooltip[2].leftColor.r==1 and item.tooltip[2].leftColor.g==0)
            assert(item.tooltip[3].left=='Equip: Observed special effect')
            assert(inventory.items[2].informationPending)
            local equipment,availability=A.collectors.equipment()
            assert(availability=='available' and #equipment.slots==19)
            local weapon=equipment.slots[16]
            assert(weapon.slot==16 and weapon.link=='item:104:equipped-enchant')
            assert(weapon.durability==15 and weapon.maximumDurability==20)
            assert(weapon.tooltip[1].left=='10 - 15 Damage')
            pending=false
            local refreshed,complete=A.collectors.inventory()
            assert(complete=='available' and refreshed.pendingItemCount==0)
            """);
    }

    [Fact]
    public void CapacityCountsSlotsAcrossBagsIndependentlyOfStacksAndPendingItemDetails()
    {
        var lua = Runtime();
        lua.DoString("""
            C_Container.GetContainerNumSlots=function(bag)
                if bag==0 then return 4 elseif bag==1 then return 2 elseif bag==3 then return 6 end
                return 0
            end
            bagItems[1]={[2]={itemID=102,hyperlink='item:102',stackCount=20,isBound=false}}
            bagItems[3]={[6]={itemID=103,hyperlink='item:103',stackCount=1}}
            local inventory,status=A.collectors.inventory()
            assert(status=='partial' and inventory.pendingItemCount==2)
            assert(inventory.totalSlots==12 and inventory.occupiedSlots==5 and inventory.freeSlots==7)
            assert(inventory.regularTotalSlots==12 and inventory.regularFreeSlots==7)
            assert(#inventory.contents==5 and #inventory.bags==5)
            assert(inventory.bags[1].bag==0 and inventory.bags[1].totalSlots==4)
            assert(inventory.bags[1].occupiedSlots==3 and inventory.bags[1].freeSlots==1)
            assert(inventory.bags[2].bag==1 and inventory.bags[2].occupiedSlots==1 and inventory.bags[2].freeSlots==1)
            assert(inventory.bags[3].totalSlots==0 and inventory.bags[3].freeSlots==0)
            assert(inventory.bags[4].bag==3 and inventory.bags[4].freeSlots==5)
            assert(inventory.contents[4].stackCount==20 and inventory.contents[4].vendorPriceCopper==25)
            assert(inventory.contents[5].informationPending and inventory.contents[5].isBound==nil)

            -- Full bags and confirmed empty bags have explicit, different counts.
            C_Container.GetContainerNumSlots=function(bag) return bag==0 and 4 or 0 end
            bagItems[0][4]={itemID=102,hyperlink='item:102',stackCount=1}
            local full=A.collectors.inventory()
            assert(full.totalSlots==4 and full.occupiedSlots==4 and full.freeSlots==0)
            bagItems={}
            local empty,availability=A.collectors.inventory()
            assert(availability=='available' and empty.totalSlots==4 and empty.occupiedSlots==0 and empty.freeSlots==4)
            """);
    }

    [Fact]
    public void MissingAndRestrictedDataAreDistinctFromConfirmedEmptyBags()
    {
        var lua = Runtime();
        lua.DoString("""
            bagItems={}
            local empty,status=A.collectors.inventory()
            assert(status=='available' and #empty.items==0)
            C_Container=nil
            A.Collect()
            assert(A.sections.inventory.status=='unavailable' and A.sections.inventory.data==nil)
            C_Container={GetContainerNumSlots=function() return 1 end,
                GetContainerItemInfo=function() error('restricted data') end}
            A.Collect()
            assert(A.sections.inventory.status=='unavailable')
            assert(A.sections.equipment.data.slots[16].itemId==104)
            C_Container={GetContainerNumSlots=function(bag) return bag==0 and 1 or 0 end,
                GetContainerItemInfo=function() return {itemID=101,hyperlink='item:101:enchanted'} end}
            C_Item.GetItemStats=nil
            C_TooltipInfo.GetBagItem=function() error('tooltip unavailable') end
            A.Collect()
            assert(A.sections.inventory.status=='partial')
            local item=A.sections.inventory.data.items[1]
            assert(item.stats==nil and item.statsStatus=='unavailable')
            assert(item.tooltip==nil and item.tooltipStatus=='unavailable' and item.itemId==101)
            """);
    }

    [Fact]
    public void AmmoSlotRequiresObservedAmmoUseAndZeroItemIdNeverCreatesUnresolvedGear()
    {
        var lua=Runtime();
        lua.DoString("""
            local original=GetInventoryItemID
            GetInventoryItemID=function(unit,slot) if slot==0 or slot==1 then return 0 end; return original(unit,slot) end
            C_PaperDollInfo={AmmoNeeded=function() return false end}
            UnitUsesAmmo=function() return false end
            local gear,status=A.collectors.equipment()
            assert(status=='available' and #gear.slots==19 and gear.slots[1].slot==1)
            assert(gear.slots[1].empty and gear.slots[1].itemId==nil and gear.slots[1].informationPending==nil)
            assert(gear.slots[16].slotName=='Main hand')
            C_PaperDollInfo.AmmoNeeded=function() return true end
            UnitUsesAmmo=function() return true end
            local ranged,availability=A.collectors.equipment()
            assert(availability=='available' and #ranged.slots==20 and ranged.slots[1].slot==0)
            assert(ranged.slots[1].empty and ranged.slots[1].slotName=='Ammunition')
            """);
    }

    [Fact]
    public void GearChangesEnterExistingJournalButConsumablesAndBagRearrangementsDoNot()
    {
        var lua = Runtime();
        lua.DoString("""
            UnitGUID=function() return 'test-player' end
            SlashCmdList={}
            function CreateFrame()
                rootFrame={RegisterEvent=function() end,SetScript=function(self,key,fn) self[key]=fn end}
                return rootFrame
            end
            A.collectors={inventory=A.collectors.inventory,location=function() return {zone='Test'} end}
            """);
        Load(lua, "CollectorCore.lua");
        lua.DoString("""
            rootFrame.OnEvent(rootFrame,'PLAYER_LOGIN')
            rootFrame.OnEvent(rootFrame,'PLAYER_ENTERING_WORLD',false,true)
            SlashCmdList.AZEROTHAICOMPANION('export')
            assert(#A.state.collectorEvents==2 and A.state.collectorEvents[2].kind=='bag_gear_changed')
            bagItems[0][2].stackCount=6
            rootFrame.OnEvent(rootFrame,'BAG_UPDATE_DELAYED')
            rootFrame.OnUpdate(rootFrame,60)
            assert(#A.state.collectorEvents==2)
            bagItems[0][4]=bagItems[0][1]; bagItems[0][1]=nil
            rootFrame.OnEvent(rootFrame,'BAG_UPDATE_DELAYED')
            rootFrame.OnUpdate(rootFrame,60)
            assert(#A.state.collectorEvents==2)
            pending=false
            rootFrame.OnEvent(rootFrame,'ITEM_DATA_LOAD_RESULT',103,true)
            rootFrame.OnUpdate(rootFrame,60)
            assert(#A.state.collectorEvents==3)
            bagItems[0][4]=nil
            rootFrame.OnEvent(rootFrame,'BAG_UPDATE_DELAYED')
            rootFrame.OnUpdate(rootFrame,60)
            assert(#A.state.collectorEvents==4)
            local export=A.Json.decode(AzerothAICompanionExport)
            assert(export.events[4].kind=='bag_gear_changed' and #export.sections.inventory.data.items==1)
            """);
    }
}
