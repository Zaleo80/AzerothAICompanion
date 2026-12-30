local _, A = ...

local function flightFaction(row)
    local value
    if A.RetailField then value=A.RetailField(row,"faction") else value=row.faction end
    if value==1 then return "Horde" end
    if value==2 then return "Alliance" end
    if value==0 or not A.RetailField then return "Neutral" end
end

-- Map observations are a separate local layer. They are never strategic sections or AI triggers.
function A.ObserveMap(mapId)
    if not mapId then return { status = "unavailable", observedAt = time(), diagnostic = "No player UI map available." } end
    local points, layers = {}, A.Object()
    local function layer(name, collect)
        local ok, rows = pcall(function()
            local result = collect()
            if type(result) ~= "table" then error("Map layer not ready") end
            A.Json.encode(result) -- Fail closed for restricted data, without bypassing restrictions.
            return result
        end)
        layers[name] = ok and "available" or "unavailable"
        if ok then for _, point in ipairs(rows) do points[#points + 1] = point end end
    end
    if A.RetailAreaLayers then
        A.RetailAreaLayers(mapId,layer)
    else
        layer("landmarks", function()
            local result = {}
            for _, id in ipairs(C_AreaPoiInfo.GetAreaPOIForMap(mapId)) do
                local info = C_AreaPoiInfo.GetAreaPOIInfo(mapId, id)
                if info and info.position then
                    local x, y = info.position:GetXY()
                    result[#result + 1] = { id = "area:" .. id, mapId = mapId, name = info.name,
                        category = "Landmark", x = x, y = y, notes = info.description, source = "Game area POI API" }
                end
            end
            return result
        end)
    end
    layer("quests", function()
        local result = {}
        for _, info in ipairs(C_QuestLog.GetQuestsOnMap(mapId)) do
            -- Child map coordinates must not be drawn in a parent's coordinate system.
            if info.mapID == mapId then
                local metadata=A.QuestMetadata and A.QuestMetadata(info.questID) or {}
                local ready=C_QuestLog.ReadyForTurnIn and C_QuestLog.ReadyForTurnIn(info.questID)
                result[#result + 1] = { id = "quest:" .. info.questID, mapId = mapId,
                    name = C_QuestLog.GetTitleForQuestID(info.questID) or ("Quest " .. info.questID),
                    category = "Quest", x = info.x, y = info.y,
                    questId=info.questID,questLevel=metadata.level,groupQuest=metadata.requiresGroup,
                    questStart=info.isQuestStart==true,
                    questPhase=info.isQuestStart and "Pickup" or ready and "TurnIn" or "Objective",
                    notes = info.isQuestStart and "Quest start marker" or "Quest map marker; not an exact spawn location",
                    source = "Game quest map API" }
            end
        end
        return result
    end)
    layer("flights", function()
        local result = {}
        for _, info in ipairs(C_TaxiMap.GetTaxiNodesForMap(mapId)) do
            if info.position then
                local x, y = info.position:GetXY()
                local point = { id = "flight:" .. info.nodeID, mapId = mapId, name = info.name,
                    category = "Flight", x = x, y = y, source = "Game taxi map API",
                    faction = flightFaction(info),
                    notes = info.isUndiscovered and "Undiscovered flight point; access is not confirmed"
                        or "Flight point on map; a usable route is not confirmed" }
                if info.isUndiscovered == true then point.flightUndiscovered = true end
                result[#result + 1] = point
            end
        end
        return result
    end)
    if A.JournalEntrances then
        layer("entrances", function() return A.JournalEntrances(mapId) end)
    end
    if A.WorldQuestMarkers then
        layer("worldQuests", function() return A.WorldQuestMarkers(mapId) end)
    end
    local complete = layers.landmarks == "available" and layers.quests == "available" and layers.flights == "available"
    complete = complete and (not A.WorldQuestMarkers or layers.worldQuests == "available")
    complete = complete and (not A.JournalEntrances or layers.entrances == "available")
    if A.RetailAreaLayers then
        complete = complete and layers.events=="available" and layers.delves=="available"
            and layers.races=="available" and layers.questHubs=="available"
    end
    local worldSize
    if C_Map and type(C_Map.GetMapWorldSize)=="function" then
        pcall(function()
            local width,height=C_Map.GetMapWorldSize(mapId)
            A.Json.encode({width=width,height=height})
            if type(width)=="number" and type(height)=="number" and width>0 and height>0
                and width<1000000 and height<1000000 then worldSize={width=width,height=height} end
        end)
    end
    return { status = complete and "available" or "partial", observedAt = time(),
        data = { mapId = mapId, points = points, layers = layers, worldSize = worldSize },
        diagnostic = not complete and "Some client map layers are unavailable; missing pins do not mean no objectives exist." or nil }
end

function A.CaptureHearthstoneBind()
    local client=A.collectors.client()
    local bind={name=GetBindLocation(),mapId=C_Map and C_Map.GetBestMapForUnit and C_Map.GetBestMapForUnit("player"),
        zone=GetZoneText and GetZoneText(),observedAt=time(),clientKey=client.flavor.."/"..client.version.."/"..tostring(client.build)}
    A.Json.encode(bind)
    if type(bind.name)=="string" and #bind.name>0 then A.state.hearthstoneBinding=bind end
end

function A.ObserveHearthstone(clientKey)
    local observed=GetServerTime and GetServerTime() or time()
    local value={observedAt=observed,currentTime=observed,cooldownKnown=false}
    if type(GetBindLocation)=="function" then value.bindName=GetBindLocation() end
    local bind=A.state.hearthstoneBinding
    if bind and bind.clientKey==clientKey and bind.name==value.bindName then
        value.bindMapId=bind.mapId;value.bindZone=bind.zone;value.bindObservedAt=bind.observedAt
    end
    if C_Container then
        local item,bag,slot
        if type(C_Container.PlayerHasHearthstone)=="function" then
            local ok,result=pcall(C_Container.PlayerHasHearthstone)
            if ok then A.Json.encode({item=result});if type(result)=="number" and result>0 then item=result end end
        end
        -- The convenience query may return nil even while the supported bag APIs observe the item.
        -- Identify the standard item using the client's public constant, never a localized item-name guess.
        if type(HEARTHSTONE_ITEM_ID)=="number" and C_Container.GetContainerNumSlots and C_Container.GetContainerItemInfo then
            local ok,found,foundBag,foundSlot=pcall(function()
                for carriedBag=0,(NUM_BAG_SLOTS or 4) do
                    for carriedSlot=1,math.min(C_Container.GetContainerNumSlots(carriedBag),200) do
                        local row=C_Container.GetContainerItemInfo(carriedBag,carriedSlot)
                        if row then
                            A.Json.encode({item=row.itemID})
                            if row.itemID==(item or HEARTHSTONE_ITEM_ID) then return row.itemID,carriedBag,carriedSlot end
                        end
                    end
                end
            end)
            if ok and found then item=found;bag=foundBag;slot=foundSlot end
        end
        value.owned=item and true or nil
        value.diagnostic=not item and "No Hearthstone identity was returned by the supported item queries; ownership and cooldown are unknown." or nil
        if item then
            value.itemId=item
            value.identitySource=bag and "Game bag item API and HEARTHSTONE_ITEM_ID" or "C_Container.PlayerHasHearthstone"
            if C_Item and C_Item.GetItemSpell then
                local ok,_,spell=pcall(C_Item.GetItemSpell,item);if ok then value.spellId=spell end
            end
            if type(GetTime)=="function" then
                local ok,start,duration,enabled
                if bag and type(C_Container.GetContainerItemCooldown)=="function" then
                    ok,start,duration,enabled=pcall(C_Container.GetContainerItemCooldown,bag,slot)
                end
                if not ok and type(C_Container.GetItemCooldown)=="function" then
                    ok,start,duration,enabled=pcall(C_Container.GetItemCooldown,item)
                end
                local uptime=GetTime()
                A.Json.encode({start=start,duration=duration,enabled=enabled,uptime=uptime})
                if ok and type(start)=="number" and type(duration)=="number" and duration>=0 and duration<=604800 and enabled==1 then
                    value.remainingSeconds=duration==0 and 0 or math.ceil(math.max(0,start+duration-uptime))
                    value.readyAt=value.remainingSeconds==0 and 0 or observed+value.remainingSeconds
                    local prior=A.state.hearthstoneCooldownEnd
                    if value.readyAt>0 and type(prior)=="number" and math.abs(value.readyAt-prior)<=2 then
                        value.readyAt=prior;value.remainingSeconds=math.max(0,prior-observed)
                    end
                    value.cooldownKnown=true
                end
            end
            if not value.cooldownKnown then value.diagnostic="Hearthstone is observed in inventory; its cooldown API returned no usable public observation." end
        end
    end
    A.Json.encode(value)
    if value.cooldownKnown then A.state.hearthstoneCooldownEnd=value.readyAt end
    return value
end

-- Character travel evidence contains identities/access/fares, never coordinates or recommendations.
local function compatibleFlightClients(source,current)
    local function family(key)
        if type(key)~="string" then return end
        local product,major,minor,patch,build=key:match("^(%a+)/(%d+)%.(%d+)%.(%d+)/(%d+)$")
        if (product=="Forever" or product=="Retail") and tonumber(build)>0 then return product.."/"..major,tonumber(minor) end
    end
    local major,minor=family(source)
    local currentMajor,currentMinor=family(current)
    return major~=nil and major==currentMajor and minor==currentMinor
end

-- The Retail catalogue alone has more than 512 public flight points.
-- Keep unlock evidence ahead of map hints if the bounded cache fills.
local flightLimit = 1024
-- The active mount and its current run speed are character observations.
-- Ownership, riding rank and the speed of another character are not substitutes.
local function riding(observed,area)
    local function public(value)
        if not issecretvalue or not issecretvalue(value) then return value end
    end
    if public(IsMounted())~=true or public(IsOutdoors())~=true
        or public(UnitOnTaxi("player"))~=false or public(UnitInVehicle("player"))~=false
        or public(UnitIsDeadOrGhost("player"))~=false or public(UnitAffectingCombat("player"))~=false then return end
    local map=public(C_Map.GetBestMapForUnit("player"))
    if type(map)~="number" or map<=0 then return end
    local row={mapId=map,observedAt=observed,mounted=true,outdoors=true}
    local _,run,air,swim=GetUnitSpeed("player")
    local flying=public(IsFlying("player"))
    local swimming=public(IsSwimming("player"))
    local submerged=public(IsSubmerged("player"))
    if flying==false and swimming==true and public(swim) and swim>0 and swim<=100 then
        row.swimming=true
        row.swimSpeed=swim
    end
    if swimming==false and submerged==false then
        row.onDryLand=flying==false
        if row.onDryLand and public(run) and run>7 and run<=21 then row.runSpeed=run end
    end
    if A.PersonalFlight and area and area.mapId==map and swimming==false and submerged==false then
        local ok,flight=pcall(A.PersonalFlight,flying,public(air),area)
        if ok then row.flight=flight end
    end
    -- Equipment identity is a lookup lead. Suppression, terrain and effect
    -- applicability are independent. Never infer water walking from ownership.
    local ok,equipment=pcall(function()
        if public(C_PlayerInfo.CanPlayerUseMountEquipment())==true
            and public(C_MountJournal.AreMountEquipmentEffectsSuppressed())==false then
            local item=public(C_MountJournal.GetAppliedMountEquipmentID())
            if type(item)=="number" and item>0 then return item end
        end
    end)
    if ok then row.equipmentItemId=equipment end
    if row.runSpeed or row.flight or row.swimSpeed or row.equipmentItemId then return row end
end

A.collectors.travel=function()
    local client=A.collectors.client()
    local key=client.flavor.."/"..client.version.."/"..tostring(client.build)
    local cache=A.Copy(A.state.travelCache or {clientKey=key,flights=A.Object(),fares=A.Object()})
    local previousClient=cache.clientKey
    for id,row in pairs(cache.flights) do
        row.sourceClientKey=row.sourceClientKey or previousClient
        local learned=row.undiscovered==false and row.evidence=="TaxiWindow"
        if row.undiscovered==false and not learned
            or row.sourceClientKey~=key and not (learned and compatibleFlightClients(row.sourceClientKey,key)) then
            cache.flights[id]=nil
        end
    end
    if previousClient~=key then cache.fares=A.Object() end
    cache.clientKey=key
    local observed=time()
    local function remember(id,name,map,undiscovered,evidence,faction)
        if type(id)~="number" or id<=0 or type(name)~="string" or #name==0 or #name>300
            or type(map)~="number" or map<=0 or type(undiscovered)~="boolean" then return end
        local identity="flight:"..tostring(id)
        local old=cache.flights[identity]
        if old and old.evidence=="TaxiWindow" and evidence~="TaxiWindow" then return end
        local row={id=identity,name=name,mapId=map,undiscovered=undiscovered,observedAt=observed,evidence=evidence,sourceClientKey=key,faction=faction}
        A.Json.encode(row)
        cache.flights[identity]=row
    end
    local map=C_Map and C_Map.GetBestMapForUnit and C_Map.GetBestMapForUnit("player")
    local visited={}
    for depth=1,8 do
        if not map or visited[map] then break end
        visited[map]=true
        if C_TaxiMap and C_TaxiMap.GetTaxiNodesForMap then
            local ok,rows=pcall(C_TaxiMap.GetTaxiNodesForMap,map)
            if ok and type(rows)=="table" then
                for i,row in ipairs(rows) do
                    if i>flightLimit then break end
                    -- A missing flag is unknown, never evidence that a flight point is learned.
                    if row.isUndiscovered==true then remember(row.nodeID,row.name,map,true,"MapHint",client.flavor=="Retail" and flightFaction(row) or nil) end
                end
            end
        end
        local info=C_Map and C_Map.GetMapInfo and C_Map.GetMapInfo(map)
        map=info and info.parentMapID
        if map==0 then break end
    end
    if A.taxiOpen and C_TaxiMap and C_TaxiMap.GetAllTaxiNodes and GetTaxiMapID then
        local taxiMap=GetTaxiMapID()
        local rows=C_TaxiMap.GetAllTaxiNodes(taxiMap)
        local states=Enum and Enum.FlightPathState
        local function characterState(row)
            if row.slotIndex and type(TaxiNodeGetType)=="function" then
                local ok,kind=pcall(TaxiNodeGetType,row.slotIndex)
                if ok and type(kind)=="string" then
                    if kind=="CURRENT" or kind=="REACHABLE" then return kind end
                    return nil -- The actual flight-window row is not bookable; no unlock is inferred.
                end
            end
            if states and states.Current~=nil and states.Reachable~=nil and row.state~=nil then
                if row.state==states.Current then return "CURRENT" end
                if row.state==states.Reachable then return "REACHABLE" end
            end
        end
        local origin
        for i,row in ipairs(rows or {}) do
            if i>flightLimit then break end
            local state=characterState(row)
            if not row.isMapLayerTransition and state then
                remember(row.nodeID,row.name,taxiMap,false,"TaxiWindow")
                if state=="CURRENT" then origin="flight:"..tostring(row.nodeID) end
            end
        end
        if origin and type(TaxiNodeCost)=="function" then
            for i,row in ipairs(rows or {}) do
                if i>flightLimit then break end
                if characterState(row)=="REACHABLE" and not row.isMapLayerTransition and not row.useSpecialIcon and row.slotIndex then
                    local ok,cost=pcall(TaxiNodeCost,row.slotIndex)
                    if ok and type(cost)=="number" and cost>=0 then
                        local destination="flight:"..tostring(row.nodeID)
                        local quote={from=origin,to=destination,costCopper=cost,observedAt=observed,sourceClientKey=key}
                        A.Json.encode(quote)
                        cache.fares[origin..">"..destination]=quote
                    end
                end
            end
        end
    end
    local function bounded(rows,limit,access)
        local result={}
        for _,row in pairs(rows) do result[#result+1]=row end
        local function recent(a,b)
            if a.observedAt~=b.observedAt then return a.observedAt>b.observedAt end
            return (a.id or a.from..">"..a.to)<(b.id or b.from..">"..b.to)
        end
        local function learned(row)
            return row.undiscovered==false and row.evidence=="TaxiWindow"
        end
        if access and #result>limit then
            table.sort(result,function(a,b)
                if learned(a)~=learned(b) then return learned(a) end
                return recent(a,b)
            end)
            while #result>limit do table.remove(result) end
        end
        table.sort(result,recent)
        while #result>limit do table.remove(result) end
        return result
    end
    local flights,fares=bounded(cache.flights,flightLimit,true),bounded(cache.fares,512,false)
    local ready={}
    local spells=A.sections and A.sections.spells
    if spells and spells.data and C_Spell and C_Spell.GetSpellCooldown then
        for _,row in ipairs(spells.data.known or {}) do
            if #ready>=128 then break end
            if row.spellId and not row.passive then
                pcall(function()
                    local cooldown=C_Spell.GetSpellCooldown(row.spellId)
                    A.Json.encode(cooldown)
                    if cooldown and cooldown.duration==0 and cooldown.isEnabled~=false then ready[#ready+1]="ready:spell:"..row.spellId end
                end)
            end
        end
    end
    local inventory=A.sections and A.sections.inventory
    if inventory and inventory.data and C_Container and C_Container.GetItemCooldown and C_Item and C_Item.GetItemSpell then
        for _,row in ipairs(inventory.data.items or {}) do
            if #ready>=128 then break end
            if row.itemId then
                pcall(function()
                    local name,spell=C_Item.GetItemSpell(row.itemId)
                    A.Json.encode({name=name,spell=spell})
                    if spell then
                        local start,duration,enabled=C_Container.GetItemCooldown(row.itemId)
                        A.Json.encode({start=start,duration=duration,enabled=enabled})
                        if duration==0 and enabled==1 then ready[#ready+1]="ready:item:"..row.itemId end
                    end
                end)
            end
        end
    end
    cache.flights=A.Object();cache.fares=A.Object()
    for _,row in ipairs(flights) do cache.flights[row.id]=row end
    for _,row in ipairs(fares) do cache.fares[row.from..">"..row.to]=row end
    local transport={}
    if type(UnitOnTaxi)=="function" then transport.onTaxi=UnitOnTaxi("player")==true end
    if type(UnitInVehicle)=="function" then transport.inVehicle=UnitInVehicle("player")==true end
    if type(GetUnitSpeed)=="function" then pcall(function()
        local speed=GetUnitSpeed("player")
        if not issecretvalue or not issecretvalue(speed) then transport.moving=speed>0 end
    end) end
    local data={clientKey=key,flights=flights,fares=fares,readyAccess=ready,transport=transport,priceRevision=A.state.travelPriceRevision or 0,
        coverage="Learned flights require Current/Reachable character states from a manually opened flight window. Passive map markers are not learned access. Confirmed observations persist across maps; missing nodes remain unknown. Fares are directional game quotes."}
    if A.FlightArea then
        local ok,area=pcall(A.FlightArea)
        if ok then data.flightArea=area end
    end
    local ridingOk,mount=pcall(riding,observed,data.flightArea)
    if ridingOk then data.riding=mount end
    local hearthOk,hearth=pcall(A.ObserveHearthstone,key)
    data.hearthstone=hearthOk and hearth or {observedAt=observed,currentTime=observed,cooldownKnown=false,diagnostic="Hearthstone information unavailable or restricted."}
    A.Json.encode(data)
    A.state.travelCache=cache
    return data,"partial"
end
