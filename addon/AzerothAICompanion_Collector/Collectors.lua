local _, A = ...
local function requireApi(value, name)
    if type(value) ~= "function" then error("Unavailable API: " .. name) end
    return value
end

A.collectors.client = function()
    local version, build, buildDate, interface = GetBuildInfo()
    local flavor = "Forever"
    if interface == 120107 and WOW_PROJECT_MAINLINE and WOW_PROJECT_ID == WOW_PROJECT_MAINLINE and version == "12.1.7" then
        flavor = "Retail"
    elseif interface ~= 16001 then
        error("Unsupported interface " .. tostring(interface))
    end
    return { flavor = flavor, version = version, build = build, buildDate = buildDate, interface = interface,
        collectorVersion = A.collectorVersion }
end
-- Optional, unrestricted cap reads. Never infer the cap from an empty XP bar.
local function characterCap()
    local ok, cap = pcall(function()
        local effective = GameRulesUtil.GetEffectiveMaxLevelForPlayer()
        local expansion = GetMaxLevelForPlayerExpansion()
        local personal = GetMaxPlayerLevel()
        if type(effective) == "number" and effective > 0 and effective <= 1000
            and effective == math.floor(effective) and effective == expansion and personal >= effective
            and not (IsTrialAccount and IsTrialAccount()) then return effective end
    end)
    if ok then return cap end
end

A.collectors.character = function()
    -- Forever's second name component is a surname, not a realm.
    local firstName, secondName = UnitName("player")
    ---@type string?
    local familyName = secondName
    if WOW_PROJECT_MAINLINE and WOW_PROJECT_ID == WOW_PROJECT_MAINLINE and GetBuildInfo and select(4, GetBuildInfo()) == 120107 then familyName = nil end
    local fullName = firstName
    if type(familyName) == "string" and familyName ~= "" then
        fullName = firstName .. " " .. familyName
    end
    if type(GetUnitName) == "function" then
        local ok, observed = pcall(GetUnitName, "player", true)
        if ok and type(observed) == "string" and observed ~= "" and (observed ~= firstName or not familyName or familyName == "") then
            fullName = observed
        end
    end
    local class, classToken, classId = UnitClass("player")
    local race, raceToken, raceId = UnitRace("player")
    return { name = firstName, firstName = firstName, familyName = familyName, fullName = fullName,
        specialization = A.RetailSpecialization and A.RetailSpecialization(),
        guid = UnitGUID("player"), realm = GetRealmName(),
        class = class, classToken = classToken, classId = classId, race = race, raceToken = raceToken, raceId = raceId,
        faction = UnitFactionGroup("player"), level = UnitLevel("player"),
        maximumLevel = characterCap(), experience = UnitXP("player"), requiredExperience = UnitXPMax("player"),
        restedExperience = GetXPExhaustion(), moneyCopper = GetMoney(), locale = GetLocale() }
end
A.collectors.statistics = function()
    local data = { attributes = A.Object(), fieldStatus = A.Object() }
    local observed, missing = 0, 0
    local function read(target, field, fn)
        local ok, value = pcall(function()
            local result = fn()
            A.Json.encode(result) -- Reject restricted values before testing or retaining them.
            return result
        end)
        local available = ok and value ~= nil
        data.fieldStatus[field] = available and "available" or "unavailable"
        if available then target[field] = value; observed = observed + 1 else missing = missing + 1 end
    end
    for index, name in ipairs({ "strength", "agility", "stamina", "intellect" }) do
        read(data.attributes, name, function()
            local _, effective = requireApi(UnitStat, "UnitStat")("player", index)
            return effective
        end)
    end
    for name, fn in pairs({health=UnitHealth, maximumHealth=UnitHealthMax, resourceType=UnitPowerType,
        resource=UnitPower, maximumResource=UnitPowerMax}) do
        read(data, name, function() return fn("player") end)
    end
    -- Missing functions must also have explicit field availability.
    for _, name in ipairs({"health","maximumHealth","resourceType","resource","maximumResource"}) do
        if not data.fieldStatus[name] then data.fieldStatus[name]="unavailable"; missing=missing+1 end
    end
    if observed == 0 then return nil, "unavailable", "No unrestricted statistics were observed." end
    return data, missing > 0 and "partial" or "available",
        missing > 0 and "Only unrestricted observed statistics are included." or nil
end
A.collectors.location = function()
    local data={fieldStatus=A.Object()}
    local observed,missing=0,0
    local function read(name,collect)
        local ok,value=pcall(function()
            local result=collect()
            A.Json.encode(result) -- Validate before inspecting or retaining a public observation.
            return result
        end)
        local available=ok and value~=nil
        data.fieldStatus[name]=available and "available" or "unavailable"
        if available then data[name]=value;observed=observed+1 else missing=missing+1 end
    end
    read("mapId",function()return C_Map and C_Map.GetBestMapForUnit and C_Map.GetBestMapForUnit("player")end)
    read("minimapMapId",function()
        local id=C_Minimap and C_Minimap.GetUiMapID and C_Minimap.GetUiMapID()
        A.Json.encode(id)
        if type(id)=="number" and id>0 and id<1000000000 and id%1==0 then return id end
    end)
    read("position",function()
        local position=data.mapId and C_Map and C_Map.GetPlayerMapPosition and C_Map.GetPlayerMapPosition(data.mapId,"player")
        if not position then return nil end
        local x,y=position:GetXY()
        local result={x=x,y=y}
        A.Json.encode(result)
        if type(x)~="number" or type(y)~="number" or x<0 or x>1 or y<0 or y>1 then return nil end
        return result
    end)
    if data.position then
        data.x=data.position.x;data.y=data.position.y;data.position=nil
        -- Optional local routing evidence. Keep only the vertical sample and
        -- its world, never the independent world X/Y or a restricted value.
        local ok,height,world=pcall(function()
            if not UnitPosition then return end
            local _,_,z,id=UnitPosition("player")
            if issecretvalue and (issecretvalue(z) or issecretvalue(id)) then return end
            A.Json.encode({z=z,id=id})
            if type(z)=="number" and math.abs(z)<=100000 and type(id)=="number"
                and id>=0 and id<1000000000 and id%1==0 then return z,id end
        end)
        if ok and height then data.worldHeight=height;data.heightWorld=world end
    end
    read("zone",function()return GetZoneText and GetZoneText()end)
    read("subzone",function()return GetSubZoneText and GetSubZoneText()end)
    read("mapName",function()
        local info=data.mapId and C_Map and C_Map.GetMapInfo and C_Map.GetMapInfo(data.mapId)
        return info and info.name
    end)
    read("hearthstone",function()return GetBindLocation and GetBindLocation()end)
    if observed==0 then return nil,"unavailable","No unrestricted location fields were observed." end
    return data,missing>0 and "partial" or "available",
        missing>0 and "Only unrestricted observed location fields are included." or nil
end
function A.QuestMetadata(id, info)
    local ok, result=pcall(function()
        local api=C_QuestLog or {}
        local value={level=info and info.level,difficultyLevel=info and info.difficultyLevel,
            suggestedGroup=info and info.suggestedGroup}
        if not value.level and api.GetQuestDifficultyLevel then
            local available,level=pcall(api.GetQuestDifficultyLevel,id)
            if available then value.level=level end
        end
        local tagAvailable,tag=false,nil
        if api.GetQuestTagInfo then tagAvailable,tag=pcall(api.GetQuestTagInfo,id) end
        if not tagAvailable then tag=nil end
        if tagAvailable and tag then value.tag=tag end
        A.Json.encode(value) -- Validate before inspecting optional restricted metadata.
        local grouped=tag and tag.isElite==true or value.suggestedGroup and value.suggestedGroup>1
        if tag and Enum and Enum.QuestTag then
            for _,name in ipairs({"Group","Dungeon","Raid","Heroic","Raid10","Raid25"}) do
                if Enum.QuestTag[name] and tag.tagID==Enum.QuestTag[name] then grouped=true end
            end
        end
        if grouped then value.requiresGroup=true
        elseif tagAvailable then value.requiresGroup=false end
        return value
    end)
    return ok and result or {}
end
local function questFailed(api, id)
    if type(api.IsFailed) ~= "function" then return nil end
    local ok, value = pcall(api.IsFailed, id)
    if ok and not (issecretvalue and issecretvalue(value)) and type(value) == "boolean" then return value end
end
-- Keep the visible log category as a grouping hint only. A heading need not
-- name the destination, the quest phase or even an instance.
local function questLogHeader(info)
    local ok, title = pcall(function()
        local value = info.title
        if issecretvalue and issecretvalue(value) then return nil end
        if type(value) == "string" and #value <= 160 and value:find("%S") then return value end
    end)
    return ok and title or nil
end
A.collectors.quests = function()
    local api = C_QuestLog or {}
    local count, reportedCount = requireApi(api.GetNumQuestLogEntries, "C_QuestLog.GetNumQuestLogEntries")()
    local quests, header = {}, nil
    for index = 1, count do
        local info = requireApi(api.GetInfo, "C_QuestLog.GetInfo")(index)
        if not info then
            header = nil
        elseif info.isHeader then
            header = questLogHeader(info)
        else
            local metadata=A.QuestMetadata(info.questID,info)
            quests[#quests + 1] = { id = info.questID, title = info.title, level = info.level, logHeader = header,
                retail = A.RetailQuest and A.RetailQuest(info),
                difficultyLevel=metadata.difficultyLevel,suggestedGroup=metadata.suggestedGroup,
                tag=metadata.tag,requiresGroup=metadata.requiresGroup,
                failed = questFailed(api, info.questID),
                complete = api.IsComplete and api.IsComplete(info.questID),
                readyToTurnIn = api.ReadyForTurnIn and api.ReadyForTurnIn(info.questID),
                objectives = api.GetQuestObjectives and api.GetQuestObjectives(info.questID) or {} }
        end
    end
    -- Quest-log grouping/order changes on reload without changing quest facts.
    table.sort(quests,function(a,b)return a.id<b.id end)
    local function publicCount(value, minimum)
        local ok, result=pcall(function()
            if issecretvalue and issecretvalue(value) then return nil end
            if type(value)=="number" and value>=minimum and value<=4096 and value%1==0 then return value end
        end)
        return ok and result or nil
    end
    local space={}
    space.reportedQuestCount=publicCount(reportedCount,0)
    if space.reportedQuestCount then space.countSource="C_QuestLog.GetNumQuestLogEntries:numQuests" end
    if type(api.GetMaxNumQuestsCanAccept)=="function" then
        local ok, maximum=pcall(api.GetMaxNumQuestsCanAccept)
        if ok then space.maximumStandardQuests=publicCount(maximum,1) end
    end
    if space.maximumStandardQuests then space.capacitySource="C_QuestLog.GetMaxNumQuestsCanAccept" end
    -- Preserve raw counts: headers, hidden quests and partial exports are not inferred free slots.
    return { active = quests, logSpace=next(space) and space or nil }
end
A.collectors.completedQuests = function()
    local ids = requireApi(C_QuestLog and C_QuestLog.GetAllCompletedQuestIDs, "C_QuestLog.GetAllCompletedQuestIDs")()
    table.sort(ids)
    return { historicalCompletedIds = ids, interpretation = "API-reported historical flags; not observed manual turn-ins" }
end
local function optional(entry, field, fn, ...)
    if type(fn) ~= "function" then entry[field .. "Status"] = "unavailable"; return end
    local ok, value = pcall(fn, ...)
    if ok and not (issecretvalue and issecretvalue(value)) and value ~= nil and pcall(A.Json.encode, value) then entry[field] = value; entry[field .. "Status"] = "available"
    else entry[field .. "Status"] = "unavailable" end
end

local function tooltipLines(getTooltip, ...)
    local tooltip = getTooltip(...)
    if not tooltip or not tooltip.lines then return nil end
    local lines = {}
    for index, line in ipairs(tooltip.lines) do
        if index > 80 then error("Tooltip exceeds observation limit") end
        lines[#lines + 1] = { left = line.leftText, right = line.rightText,
            leftColor = line.leftColor and { r = line.leftColor.r, g = line.leftColor.g, b = line.leftColor.b } }
    end
    return lines
end

local function itemDetails(entry, getTooltip, ...)
    local api = C_Item or {}
    local instanceLink = entry.link
    local getInfo = api.GetItemInfo or GetItemInfo
    if getInfo then
        -- Keep the instance link (enchants/random suffixes), not only the base item ID.
        local name, link, quality, level, required, itemType, subType, maxStack, equipLoc, _, sellPrice, classId, subClassId, bindType = getInfo(entry.link or entry.itemId)
        entry.name = name; entry.link = entry.link or link; entry.quality = quality
        entry.maximumStackCount = maxStack; entry.vendorPriceCopper = sellPrice
        entry.itemLevel = level; entry.requiredLevel = required; entry.itemType = itemType; entry.subType = subType
        entry.equipLocation = equipLoc; entry.classId = classId; entry.subClassId = subClassId; entry.bindType = bindType
        entry.informationPending = name == nil or equipLoc == nil
    else entry.informationPending = true end
    if entry.informationPending and api.RequestLoadItemDataByID then api.RequestLoadItemDataByID(entry.itemId) end
    -- Non-equippable bag contents do not need detailed gear observations.
    if entry.equipLocation == "" then return entry end
    if A.RetailItemLevel and instanceLink then
        local actual = A.RetailItemLevel(instanceLink)
        if actual then entry.baseItemLevel = entry.itemLevel; entry.itemLevel = actual; entry.instanceItemLevel = actual end
    end
    optional(entry, "stats", entry.link and (api.GetItemStats or GetItemStats), entry.link)
    if getTooltip then optional(entry, "tooltip", tooltipLines, getTooltip, ...)
    else entry.tooltipStatus = "unavailable" end
    return entry
end

A.collectors.inventory = function()
    local api = C_Container or {}
    local getSlots = requireApi(api.GetContainerNumSlots, "C_Container.GetContainerNumSlots")
    local getItem = requireApi(api.GetContainerItemInfo, "C_Container.GetContainerItemInfo")
    local items, contents, bags, pending, incomplete = {}, {}, {}, 0, false
    local totalSlots, occupiedSlots = 0, 0
    local regularTotalSlots, regularFreeSlots = 0, 0
    local lastRegular = NUM_BAG_SLOTS or 4
    local reagent = Enum and Enum.BagIndex and Enum.BagIndex.ReagentBag
    local lastBag = NUM_TOTAL_EQUIPPED_BAG_SLOTS or
        (NUM_REAGENTBAG_SLOTS and lastRegular + NUM_REAGENTBAG_SLOTS) or lastRegular
    local coverage = lastBag > lastRegular or reagent ~= nil
    local carried = {}
    for bag = 0, lastBag do carried[#carried + 1] = bag end
    if reagent and reagent > lastBag then carried[#carried + 1] = reagent end
    for _, bag in ipairs(carried) do
        local capacity, occupied = getSlots(bag), 0
        for slot = 1, capacity do
            local info = getItem(bag, slot)
            if info then
                occupied = occupied + 1
                local entry = itemDetails({ bag = bag, slot = slot, itemId = info.itemID,
                    link = info.hyperlink, stackCount = info.stackCount, isBound = info.isBound },
                    C_TooltipInfo and C_TooltipInfo.GetBagItem, bag, slot)
                if entry.informationPending then pending = pending + 1 end
                contents[#contents + 1] = { bag=bag, slot=slot, itemId=entry.itemId, name=entry.name, link=entry.link,
                    stackCount=entry.stackCount, itemType=entry.itemType, subType=entry.subType,
                    quality=entry.quality, isBound=entry.isBound, bindType=entry.bindType,
                    maximumStackCount=entry.maximumStackCount, vendorPriceCopper=entry.vendorPriceCopper,
                    classId=entry.classId, subClassId=entry.subClassId, informationPending=entry.informationPending }
                if entry.equipLocation ~= "" then
                    items[#items + 1] = entry
                    if entry.informationPending or entry.statsStatus ~= "available" or entry.tooltipStatus ~= "available" then incomplete = true end
                end
            end
        end
        bags[#bags + 1] = { bag=bag, totalSlots=capacity, occupiedSlots=occupied, freeSlots=capacity-occupied,
            regularBagSlot=bag > 0 and bag <= lastRegular and bag ~= reagent }
        if bag <= lastRegular and bag ~= reagent then
            regularTotalSlots = regularTotalSlots + capacity
            regularFreeSlots = regularFreeSlots + capacity - occupied
        end
        totalSlots = totalSlots + capacity; occupiedSlots = occupiedSlots + occupied
    end
    return { scope = "Carried contents; detailed observations for equippable items. Bank is separate.",
        carriedBagCoverage = coverage and "complete" or "unconfirmed",
        regularTotalSlots=regularTotalSlots, regularFreeSlots=regularFreeSlots,
        items = items, contents=contents, bags=bags, totalSlots=totalSlots, occupiedSlots=occupiedSlots,
        freeSlots=totalSlots-occupiedSlots, pendingItemCount = pending }, incomplete and "partial" or "available",
        incomplete and "Some item details are pending or unavailable; do not assume an upgrade from item level alone." or nil
end

local equipmentSlotNames = { [0]="Ammunition", "Head", "Neck", "Shoulders", "Shirt", "Chest", "Waist", "Legs", "Feet",
    "Wrists", "Hands", "Ring 1", "Ring 2", "Trinket 1", "Trinket 2", "Back", "Main hand", "Off hand", "Ranged / relic", "Tabard" }
local function firstEquipmentSlot()
    -- Forever's paper doll hides ammunition unless the public API confirms it is needed.
    local paper = C_PaperDollInfo or {}
    local ammo = paper.AmmoNeeded and paper.AmmoNeeded() == true and UnitUsesAmmo and UnitUsesAmmo("player") == true
    return ammo and 0 or 1
end
-- Only the player's own current map. Never enumerate remote maps or infer discoveries
-- from map browsing. Overlay files are artwork evidence, not named area completion.
A.collectors.discovery = function()
    local map = C_Map.GetBestMapForUnit("player")
    A.Json.encode(map)
    if type(map)~="number" or map<=0 or map>=1000000000 then error("No current map") end
    local info = C_Map.GetMapInfo and C_Map.GetMapInfo(map)
    local taxi = UnitOnTaxi("player")
    A.Json.encode(taxi)
    if type(taxi)~="boolean" then error("Taxi status unknown") end
    local result = {mapId=map, name=info and info.name, zone=GetZoneText(), subzone=GetSubZoneText(),
        onTaxi=taxi}
    local ok, files = pcall(function()
        local rows = C_MapExplorationInfo.GetExploredMapTextures(map)
        local found, seen = {}, {}
        for i=1,math.min(#rows,128) do
            local ids=rows[i].fileDataIDs
            for j=1,math.min(#ids,16) do
                local id=ids[j]; A.Json.encode(id)
                if type(id)=="number" and id>0 and not seen[id] and #found<256 then
                    seen[id]=true; found[#found+1]=id
                end
            end
        end
        table.sort(found)
        return found
    end)
    if ok then result.overlayFiles=files end
    return result,"partial","Current map and observed artwork only. No global exploration coverage."
end

A.collectors.mounts = function()
    local ids=C_MountJournal.GetMountIDs()
    local mounts={}
    for i=1,math.min(#ids,512) do
        local id=ids[i]; A.Json.encode(id)
        local name,spell,_,active,usable,_,_,_,_,hidden,collected,returned=C_MountJournal.GetMountInfoByID(id)
        A.Json.encode({hidden=hidden,collected=collected,returned=returned})
        if collected==true and hidden==false and returned==id then
            local row={id=id,name=name,spellId=spell}
            if (not issecretvalue or not issecretvalue(active)) and type(active)=="boolean" then row.active=active end
            if (not issecretvalue or not issecretvalue(usable)) and type(usable)=="boolean" then row.usable=usable end
            mounts[#mounts+1]=row
        end
    end
    local journal={collected=mounts}
    local ok,client=pcall(A.collectors.client)
    if ok and client then journal.clientKey=client.flavor.."/"..client.version.."/"..tostring(client.build) end
    return journal,"partial","Visible journal entries at observation time. Does not establish riding or flight permission."
end

A.collectors.stablePets = function()
    local api=C_StableInfo
    if not api.IsAtStableMaster() then error("Stable is closed") end
    local rows=api.GetStabledPetList()
    local pets={}
    for i=1,math.min(#rows,64) do
        local pet=rows[i]
        ---@cast pet CollectorStablePet
        pets[#pets+1]={id=pet.petNumber,name=pet.name,level=pet.level,family=pet.familyName,
            loyaltyLevel=pet.loyaltyLevel,experience=pet.experience,experienceNeeded=pet.experienceNeeded}
    end
    return {pets=pets},"partial","Visible stabled pets only."
end

A.collectors.equipment = function()
    local slots, incomplete = {}, false
    for slot = firstEquipmentSlot(), 19 do
        ---@type number?
        local id = GetInventoryItemID("player", slot)
        if id == 0 then id = nil end -- Lua considers zero truthy; item ID zero is not an item.
        local entry = { slot = slot, slotName = equipmentSlotNames[slot], empty = not id }
        if id then
            entry.itemId = id
            local worn = GetInventoryItemLink("player", slot)
            entry.link = worn
            itemDetails(entry, C_TooltipInfo and C_TooltipInfo.GetInventoryItem, "player", slot)
            -- Read the actual worn instance. An absent field remains unknown.
            A.Json.encode(worn)
            if type(worn)=="string" then
                local base,enchant=worn:match("item:(%d+):(%d+):")
                if tonumber(base)==id then entry.enchantId=tonumber(enchant) end
            end
            if entry.informationPending or entry.statsStatus ~= "available" or entry.tooltipStatus ~= "available" then incomplete = true end
            if GetInventoryItemDurability then entry.durability, entry.maximumDurability = GetInventoryItemDurability(slot) end
        end
        slots[#slots + 1] = entry
    end
    return { slots = slots, durabilityChecked = type(GetInventoryItemDurability)=="function" }, incomplete and "partial" or "available",
        incomplete and "Some equipped item details are pending or unavailable." or nil
end

local function boundedInteger(value,minimum,maximum)
    return type(value)=="number" and value>=minimum and value<=maximum and value%1==0
end
local function setSlotTable(fn,id)
    if type(fn)~="function" then return nil end
    local ok,value=pcall(fn,id)
    if ok and issecretvalue and issecretvalue(value) then return nil end
    return ok and type(value)=="table" and value or nil
end
local function setItemInstance(entry,location)
    -- The public FrameXML decoder is optional. Never interpret a packed number as a file,
    -- world coordinate or proof that a closed bank was freshly observed.
    if type(EquipmentManager_GetLocationData)~="function" then return end
    local data=EquipmentManager_GetLocationData(location)
    A.Json.encode(data)
    if type(data)~="table" or not boundedInteger(data.slot,0,255) then return end
    local bank=data.isBank==true
    entry.storage=bank and "bank" or data.isBags==true and "bags" or data.isPlayer==true and "equipped" or "unknown"
    entry.availability=entry.storage=="unknown" and "unknown" or "location-reported"
    if bank and not A.bankOpen then entry.availability="bank-not-inspected";return end
    local observedId,link
    if data.isBags==true and boundedInteger(data.bag,0,255) and C_Container and C_Container.GetContainerItemInfo then
        local item=C_Container.GetContainerItemInfo(data.bag,data.slot)
        if item then observedId=item.itemID;link=item.hyperlink end
        entry.bag=data.bag;entry.bagSlot=data.slot
    elseif (data.isPlayer==true or bank) and type(GetInventoryItemID)=="function" and type(GetInventoryItemLink)=="function" then
        observedId=GetInventoryItemID("player",data.slot);link=GetInventoryItemLink("player",data.slot)
        entry.equipmentSlot=not bank and data.slot or nil
    end
    A.Json.encode({itemId=observedId,link=link})
    if observedId==entry.itemId and type(link)=="string" and #link<=2048 then entry.link=link;entry.availability="observed" end
end
A.collectors.equipmentSets = function()
    local api=C_EquipmentSet or {}
    local ids=requireApi(api.GetEquipmentSetIDs,"C_EquipmentSet.GetEquipmentSetIDs")()
    if issecretvalue and issecretvalue(ids) then error("Restricted Equipment Manager set list") end
    if type(ids)~="table" then error("Equipment Manager set list unavailable") end
    local ordered,seen={},{}
    -- Copy only a bounded public ID list before sorting or examining individual sets.
    local total=#ids
    if total==0 and next(ids)~=nil then error("Invalid Equipment Manager set list") end
    for index=1,math.min(total,32) do
        local id=ids[index];A.Json.encode(id)
        if not boundedInteger(id,0,2147483647) or seen[id] then error("Invalid Equipment Manager set ID") end
        ordered[#ordered+1]=id;seen[id]=true
    end
    table.sort(ordered)
    local sets,equipped,unavailable={}, {},0
    local partial=total>32
    local first=firstEquipmentSlot()
    for _,id in ipairs(ordered) do
        local ok,result=pcall(function()
            local name,icon,setId,isEquipped,count,worn,inventory,lost,ignoredCount=
                requireApi(api.GetEquipmentSetInfo,"C_EquipmentSet.GetEquipmentSetInfo")(id)
            local row={id=setId,name=name,iconFileId=icon,isEquipped=isEquipped,numItems=count,
                numEquipped=worn,numInInventory=inventory,numLost=lost,numIgnored=ignoredCount,slots={}}
            A.Json.encode(row)
            if setId~=id or type(name)~="string" or #name==0 or #name>250 then error("Equipment Manager set info unavailable") end
            local incomplete=type(isEquipped)~="boolean"
            if incomplete then row.isEquipped=nil end
            if not boundedInteger(icon,1,2147483647) then row.iconFileId=nil end
            for _,field in ipairs({"numItems","numEquipped","numInInventory","numLost","numIgnored"}) do
                if not boundedInteger(row[field],0,20) then row[field]=nil;incomplete=true end
            end
            local items=setSlotTable(api.GetItemIDs,id)
            local ignored=setSlotTable(api.GetIgnoredSlots,id)
            local locations=setSlotTable(api.GetItemLocations,id)
            if not items or not ignored or not locations then incomplete=true end
            local constants=EQUIPMENT_SET_EMPTY_SLOT==0 and EQUIPMENT_SET_IGNORED_SLOT==1 and EQUIPMENT_SET_ITEM_MISSING==-1
            for slot=first,19 do
                local read,entry=pcall(function()
                    local itemId=items and items[slot]
                    local skip=ignored and ignored[slot]
                    local location=locations and locations[slot]
                    -- Native slot tables are sparse; validate each selected value before inspecting it.
                    A.Json.encode({itemId=itemId,ignored=skip,location=location})
                    local value={slot=slot,slotName=equipmentSlotNames[slot],state="unknown"}
                    if type(skip)=="boolean" then value.ignored=skip end
                    if boundedInteger(location,-1,9007199254740991) then value.packedLocation=location else location=nil end
                    if skip==true or constants and location==1 then value.state="ignored";value.ignored=true
                    elseif boundedInteger(itemId,2,2147483647) then
                        value.state="item";value.itemId=itemId
                        value.availability=constants and location==-1 and "unavailable" or "unknown"
                        if location and location>1 then pcall(setItemInstance,value,location) end
                        local getInfo=C_Item and C_Item.GetItemInfo or GetItemInfo
                        if type(getInfo)=="function" then
                            local infoOk,title,baseLink=pcall(getInfo,value.link or itemId)
                            if infoOk then
                                A.Json.encode({name=title,baseItemLink=baseLink})
                                if type(title)=="string" and #title>0 and #title<=250 then value.name=title end
                                if not value.link and type(baseLink)=="string" and #baseLink<=2048 then value.baseItemLink=baseLink end
                            end
                        end
                        value.metadataScope=value.link and "Located item instance; details in equipment/inventory/observed bank" or "Cached base item metadata; instance details unknown"
                    elseif constants and location==0 then value.state="empty"
                    elseif constants and location==-1 then value.state="unavailable" end
                    return value
                end)
                if not read then entry={slot=slot,slotName=equipmentSlotNames[slot],state="unknown"} end
                if entry.state=="unknown" or entry.state=="unavailable" or entry.state=="item" and not entry.name then incomplete=true end
                row.slots[#row.slots+1]=entry
            end
            row.status=incomplete and "partial" or "available"
            return row
        end)
        if not ok then result={id=id,status="unavailable"};unavailable=unavailable+1 end
        if result.status~="available" then partial=true end
        if result.isEquipped==true then equipped[#equipped+1]=id end
        sets[#sets+1]=result
    end
    return {sets=sets,equippedSetIds=equipped,totalSets=total,truncated=total>32,unavailableSetCount=unavailable,
        coverage="Native Equipment Manager assignments and reported equipped flags. Multiple overlapping sets may match. Saved membership is not proof an item is currently carried; unavailable items may be in a closed bank. Base metadata does not establish instance stats."},
        partial and "partial" or "available",partial and "Some Equipment Manager set details are unavailable or truncated." or nil
end

function A.Collect(requested)
    requested = A.sections and requested or nil
    local sections = A.Object()
    if requested then for name,section in pairs(A.sections) do sections[name]=section end end
    for name, collector in pairs(A.collectors) do
        if not requested or requested[name] then
            local ok, result, availability, diagnostic, observedAt = pcall(function()
                local data, status, explanation, originalTime = collector()
                -- Secret/restricted values are never exported. The entire collector is isolated.
                A.Json.encode(data)
                return data, status, explanation, originalTime
            end)
            if ok then
                sections[name] = { status = availability or "available", observedAt = observedAt or time(), data = result, diagnostic = diagnostic }
                A.diagnostics[name] = nil
            else
                A.diagnostics[name] = "Collector unavailable or restricted on this client."
                sections[name] = { status = "unavailable", observedAt = time(), diagnostic = A.diagnostics[name] }
            end
        end
    end
    for _, name in ipairs({ "professions", "inventory", "bank", "talents", "reputation", "travel", "progression" }) do
        if not sections[name] then
            sections[name] = { status = "unavailable", observedAt = time(), diagnostic = "Collector is not implemented in this increment." }
        end
    end
    local signatures = A.Object()
    local changed = false
    for name, section in pairs(sections) do
        local facts=section.data
        if name=="activities" and facts and facts.gameplay and (not requested or requested[name]) then
            -- Re-observing identical facts must not increment the semantic revision.
            facts=A.Copy(facts)
            facts.gameplay.observedAt=nil
        end
        signatures[name] = requested and not requested[name] and A.state.localSignatures and A.state.localSignatures[name]
            or A.Json.encode({ status = section.status, data = facts, diagnostic = section.diagnostic })
        if not A.state.localSignatures or A.state.localSignatures[name] ~= signatures[name] then changed = true end
    end
    if changed then A.state.version = (A.state.version or 0) + 1 end
    A.state.localSignatures = signatures
    A.sections = sections
    return sections
end
