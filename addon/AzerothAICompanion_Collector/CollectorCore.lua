local _, A = ...
local frame = CreateFrame("Frame")
local npc = {}
local dirty = true
local elapsed = 0
local exportElapsed = 0
local contextElapsed = 0
local contextRefreshDue = true
local questRefreshDue = true
local samples = 0
local inWorld = false
local loadingSnapshot = false
local lastExport
local logoutSaved = false
local mapCache
local mapCacheId
local fragments = setmetatable({}, {__mode="k"})
local journal, journalSource, journalSequence, journalCount
local fullCollectionDue=true
local collectionEvents={}
local milestonesDue=false
-- API dependencies, not gameplay strategies. Unmapped events retain the full-collection fallback.
local eventCollectors={
    DUEL_REQUESTED={"activities"},DUEL_FINISHED={"activities"},PLAYER_GUILD_UPDATE={"activities"},
    ENCOUNTER_END={"activities","progression"},UPDATE_INSTANCE_INFO={"activities"},
    PVP_MATCH_COMPLETE={"activities"},PLAYER_PVP_RANK_CHANGED={"activities"},HONOR_XP_UPDATE={"activities"},HONOR_LEVEL_UPDATE={"activities"},
    PLAYER_DEAD={"statistics","equipment"},PLAYER_ALIVE={"statistics"},PLAYER_UNGHOST={"statistics"},
    PLAYER_MOUNT_DISPLAY_CHANGED={"travel"},ZONE_CHANGED_INDOORS={"travel"},
    ZONE_CHANGED={"discovery","travel","activities"},ZONE_CHANGED_NEW_AREA={"discovery","travel","progression","activities"},
    MAP_EXPLORATION_UPDATED={"discovery"}, NEW_MOUNT_ADDED={"mounts"},
    NEW_PET_ADDED={"companions"},PET_JOURNAL_PET_DELETED={"companions"},
    PET_STABLE_SHOW={"stablePets"},PET_STABLE_UPDATE={"stablePets"},PET_STABLE_CLOSED={"stablePets"},
    PLAYER_MONEY={"character","merchant","trainer","auctions","travel"},
    PLAYER_XP_UPDATE={"character"}, PLAYER_MAX_LEVEL_UPDATE={"character"},
    BAG_UPDATE_DELAYED={"inventory","equipment","equipmentSets","recipes","merchant","trainer"},
    ITEM_DATA_LOAD_RESULT={"inventory","equipment","equipmentSets","recipes","merchant","trainer","auctions"},
    UPDATE_INVENTORY_DURABILITY={"equipment","statistics"},
    PLAYER_EQUIPMENT_CHANGED={"equipment","equipmentSets","inventory","statistics","character"},
    EQUIPMENT_SETS_CHANGED={"equipmentSets"},EQUIPMENT_SWAP_FINISHED={"equipmentSets","equipment","inventory","statistics"},
    QUEST_LOG_UPDATE={"quests"},QUEST_ACCEPTED={"quests"},QUEST_REMOVED={"quests"},
    QUEST_TURNED_IN={"quests","completedQuests","character","inventory","equipment","reputation","professions"},
    SKILL_LINES_CHANGED={"professions","recipes","spells","trainer"},
    FACTION_STANDING_CHANGED={"reputation","travel","merchant","trainer"},
    BANKFRAME_OPENED={"bank","equipmentSets"},BANKFRAME_CLOSED={"bank","equipmentSets"},PLAYERBANKSLOTS_CHANGED={"bank","equipmentSets"},
    TRADE_SKILL_SHOW={"recipes","professions"},TRADE_SKILL_CLOSE={"recipes","professions"},
    TRADE_SKILL_LIST_UPDATE={"recipes","professions"},
    TRAINER_SHOW={"trainer"},TRAINER_CLOSED={"trainer"},TRAINER_UPDATE={"trainer"},
    TRAINER_SERVICE_INFO_NAME_UPDATE={"trainer"},TRAINER_DESCRIPTION_UPDATE={"trainer"},
    MERCHANT_SHOW={"merchant"},MERCHANT_CLOSED={"merchant"},MERCHANT_UPDATE={"merchant"},
    AUCTION_HOUSE_SHOW={"auctions"},AUCTION_HOUSE_CLOSED={"auctions"},
    COMMODITY_SEARCH_RESULTS_UPDATED={"auctions"},ITEM_SEARCH_RESULTS_UPDATED={"auctions"},ITEM_SEARCH_RESULTS_ADDED={"auctions"},
    TAXIMAP_OPENED={"travel"},TAXIMAP_CLOSED={"travel"},TAXI_NODE_STATUS_CHANGED={"travel"},
    PLAYER_CONTROL_LOST={"travel","progression","discovery"},PLAYER_CONTROL_GAINED={"travel","progression","discovery"},
    GROUP_ROSTER_UPDATE={"party","progression"}
}
for event, names in pairs(A.retailEvents or {}) do eventCollectors[event]=names end
if A.retailEvents then
    for event, extra in pairs({
        ZONE_CHANGED_NEW_AREA={"worldQuests","delves","campaigns"},
        QUEST_TURNED_IN={"campaigns","worldQuests","renown","currencies"},
        SKILL_LINES_CHANGED={"professionSpecializations"}, TRADE_SKILL_SHOW={"professionSpecializations"},
        TRADE_SKILL_CLOSE={"professionSpecializations"}, TRADE_SKILL_LIST_UPDATE={"professionSpecializations"},
        FACTION_STANDING_CHANGED={"renown"}
    }) do
        for _, name in ipairs(extra) do table.insert(eventCollectors[event],name) end
    end
end
local fullCollectionEvents={PLAYER_LEVEL_UP=true,SPELLS_CHANGED=true,NEW_RECIPE_LEARNED=true,
    PLAYER_TALENT_UPDATE=true,TRAIT_CONFIG_UPDATED=true,TRAIT_TREE_CURRENCY_INFO_UPDATED=true,
    PLAYER_SPECIALIZATION_CHANGED=true,ACHIEVEMENT_EARNED=true,LEARNED_SPELL_IN_TAB=true,
    LFG_COMPLETION_REWARD=true,HEARTHSTONE_BOUND=true}

local function requestedCollectors()
    if fullCollectionDue then return nil end
    local requested={}
    for event in pairs(collectionEvents) do
        local names=eventCollectors[event]
        if not names then return nil end
        for _,name in ipairs(names) do requested[name]=true end
    end
    return next(requested) and requested or nil
end

local function snapshotEvents(state)
    local events=state.collectorEvents
    if journalSource~=events or journalSequence~=state.collectorSequence or journalCount~=#events then
        journal={}
        for index,event in ipairs(events) do journal[index]=event end
        journalSource=events; journalSequence=state.collectorSequence; journalCount=#events
    end
    return journal
end

local function encodeSnapshot(value)
    -- Collector results and the frozen journal are replaced, never edited by the tick path.
    -- Validate new data once; moving position must not walk the entire retained observation tree.
    for _,section in pairs(value.sections) do
        if not fragments[section] then
            if type(section.data)=="table" and not fragments[section.data] then
                fragments[section.data]=A.Json.encode(section.data)
            end
            fragments[section]=A.Json.encodeWithFragments(section,fragments)
        end
    end
    if value.map and not fragments[value.map] then fragments[value.map]=A.Json.encode(value.map) end
    if not fragments[value.events] then fragments[value.events]=A.Json.encode(value.events) end
    return A.Json.encodeWithFragments(value,fragments)
end

local function now() return time() end
local function record(kind, key, previous, current)
    if not A.state then return end
    local s = A.state
    s.collectorSequence = (s.collectorSequence or 0) + 1
    local events = s.collectorEvents
    events[#events + 1] = { sequence = s.collectorSequence, kind = kind, key = key,
        previous = previous, current = current, observedAt = now() }
    -- An outbound-only collector cannot receive an acknowledgement. Keep a bounded journal.
    if #events > 10000 then
        table.remove(events, 1)
        s.expiredEvents = (s.expiredEvents or 0) + 1
    end
    dirty = true
end

local function telemetry()
    local ok, data, status = pcall(function()
        local location,locationStatus = A.collectors.location()
        A.Json.encode(location)
        if type(location)~="table" then error("Location unavailable") end
        location.characterId = A.state.characterId
        location.fieldStatus=location.fieldStatus or A.Object()
        local partial=locationStatus=="partial"
        local function read(name,collect)
            local available,value=pcall(function()
                local result=collect()
                A.Json.encode(result)
                return result
            end)
            if available and value~=nil then location[name]=value;location.fieldStatus[name]="available"
            else location[name]=nil;location.fieldStatus[name]="unavailable";partial=true end
        end
        read("facing",function()
            local facing=GetPlayerFacing and GetPlayerFacing()
            A.Json.encode(facing)
            if type(facing)=="number" and facing>=0 and facing<math.pi*2 then return facing end
        end)
        read("moving",function()
            local speed=GetUnitSpeed and GetUnitSpeed("player")
            A.Json.encode(speed)
            if type(speed)=="number" then return speed>0 end
        end)
        read("combat",function()return InCombatLockdown and InCombatLockdown()end)
        read("dead",function()return UnitIsDeadOrGhost and UnitIsDeadOrGhost("player")end)
        read("inInstance",function()if IsInInstance then local inside=IsInInstance();return inside end end)
        read("interacting",function()return A.bankOpen==true or A.tradeSkillOpen==true or A.trainerOpen==true or A.merchantOpen==true end)
        read("onTaxi",function()return UnitOnTaxi and UnitOnTaxi("player")end)
        read("inVehicle",function()return UnitInVehicle and UnitInVehicle("player")end)
        A.Json.encode(location) -- Reject restricted values without inspecting them.
        return location,partial and "partial" or "available"
    end)
    return { status = ok and status or "unavailable", observedAt = now(),
        data = ok and data or nil, diagnostic = not ok and "Location unavailable or restricted." or nil }
end

local function observeBagGear()
    local inventory = A.sections and A.sections.inventory
    if not inventory or not inventory.data then return end
    local identities = {}
    for _, item in ipairs(inventory.data.items or {}) do
        if item.equipLocation and item.equipLocation ~= "" then
            -- Bag rearrangements and consumable counts are not strategic gear changes.
            identities[#identities + 1] = A.Json.encode({ itemId = item.itemId, link = item.link,
                equipLocation = item.equipLocation, stats = item.stats, tooltip = item.tooltip,
                requiredLevel = item.requiredLevel, isBound = item.isBound })
        end
    end
    table.sort(identities)
    local signature = A.Json.encode(identities)
    local previous = A.state.carriedGearSignature
    A.state.carriedGearSignature = signature
    if previous ~= signature and (previous ~= nil or #identities > 0) then
        record("bag_gear_changed", "carried-gear", nil, #identities)
    end
end

local function observeQuestCompletion()
    local section = A.sections and A.sections.quests
    if not section or section.status ~= "available" or not section.data then return end
    local previous = A.state.questObjectiveCompletion or {}
    local current = A.Object()
    for _, quest in ipairs(section.data.active or {}) do
        local key = tostring(quest.id)
        if quest.failed then current[key] = false
        elseif type(quest.complete) == "boolean" then
            current[key] = quest.complete
            if previous[key] == false and quest.complete then
                record("quest_objectives_completed", key, false, true)
            elseif previous[key] == true and not quest.complete then
                record("quest_objectives_reopened", key, true, false)
            end
        else current[key] = previous[key] end
    end
    A.state.questObjectiveCompletion = current
end

local function observePoints()
    local previous = A.state.observedPointCurrencies or A.Object()
    local current = A.Copy(previous)
    local function observe(kind, data)
        if not data then return end
        for _, tree in ipairs(data.treeCurrencies or {}) do
            for _, currency in ipairs(tree.currencies or {}) do
                local quantity, spent = currency.quantity, currency.spent
                if type(currency.traitCurrencyID) == "number" and type(quantity) == "number" and type(spent) == "number"
                    and quantity >= 0 and spent >= 0 then
                    -- Shared Legacy currencies appear in several trees; compare once, never sum them.
                    local key = kind .. ":" .. tostring(data.configId) .. ":" .. tostring(currency.traitCurrencyID)
                    local before = current[key]
                    local total = quantity + spent
                    if before and total > before.total then
                        record(kind .. "_points_earned", key, before, { quantity=quantity, total=total })
                    elseif before and quantity ~= before.quantity then
                        record(kind .. "_points_changed", key, before, { quantity=quantity, total=total })
                    elseif not before and quantity > 0 then
                        record(kind .. "_points_available", key, nil, { quantity=quantity, total=total })
                    end
                    current[key] = { quantity=quantity, total=total }
                end
            end
        end
    end
    local talents = A.sections and A.sections.talents
    if talents and (talents.status == "available" or talents.status == "partial") then observe("talent", talents.data) end
    local legacy = A.sections and A.sections.legacy
    for _, tree in ipairs(legacy and legacy.data and legacy.data.trees or {}) do
        if tree.status == "available" or tree.status == "partial" then observe("legacy", tree.data) end
    end
    A.state.observedPointCurrencies = current
end

local function refreshQuests()
    if not A.collectors.quests then return end
    local ok, section = pcall(function()
        local data, status, explanation = A.collectors.quests()
        A.Json.encode(data)
        return { status = status or "available", observedAt = now(), data = data, diagnostic = explanation }
    end)
    if ok then
        local previous=A.sections.quests
        if not previous or A.Json.encode({status=previous.status,data=previous.data})~=A.Json.encode({status=section.status,data=section.data}) then
            A.visualQuestRevision=(A.visualQuestRevision or 0)+1
        end
        A.sections.quests = section; A.diagnostics.quests = nil
    else
        A.sections.quests = { status = "unavailable", observedAt = now() }
        A.diagnostics.quests = "Quest collector unavailable or restricted on this client."
    end
end

local function observeTravel()
    local travel=A.sections and A.sections.travel
    if not travel or not travel.data then return end
    local access={}
    for _,row in ipairs(travel.data.flights or {}) do
        if type(row.undiscovered)=="boolean" then access[#access+1]={id=row.id,undiscovered=row.undiscovered} end
    end
    table.sort(access,function(a,b)return a.id<b.id end)
    local signature=A.Json.encode(access)
    if A.state.observedTravelAccess and A.state.observedTravelAccess~=signature then record("travel_access_changed","flights") end
    A.state.observedTravelAccess=signature
    local fares={}
    for _,row in ipairs(travel.data.fares or {}) do fares[#fares+1]={from=row.from,to=row.to,costCopper=row.costCopper} end
    table.sort(fares,function(a,b)return a.from..">"..a.to<b.from..">"..b.to end)
    local prices=A.Json.encode(fares)
    if A.state.observedTravelFares and A.state.observedTravelFares~=prices then record("travel_fares_changed","flights") end
    A.state.observedTravelFares=prices
    local stone=travel.data.hearthstone
    if stone and type(stone.bindName)=="string" and #stone.bindName>0 then
        local bind=A.Json.encode({name=stone.bindName,mapId=stone.bindMapId})
        if A.state.observedHearthstoneBind and A.state.observedHearthstoneBind~=bind then
            record("hearthstone_bind_changed","home",A.state.observedHearthstoneBind,bind)
        end
        A.state.observedHearthstoneBind=bind
    end
end

local function observeMilestones(previousSections)
    for section,field in pairs({professions="observedSkillLines",reputation="observedFactions"}) do
        local previous=previousSections and previousSections[section] and previousSections[section].data
            and previousSections[section].data[field] or {}
        local current=A.sections[section] and A.sections[section].data and A.sections[section].data[field] or {}
        local lookup={}
        for _,row in ipairs(previous) do lookup[row.skillId or row.factionId or row.name]=row end
        for _,row in ipairs(current) do
            local key=row.skillId or row.factionId or row.name
            local before=lookup[key]
            if before and ((section=="reputation" and before.standing~=row.standing)
                or (section=="professions" and (before.maximumRank~=row.maximumRank
                    or (row.rank and row.maximumRank and row.rank>=row.maximumRank and before.rank<row.maximumRank)))) then
                record(section.."_milestone",tostring(key),before,row)
            end
        end
    end
end

function A.ExportObservation()
    if not A.state or not A.state.collectContext then AzerothAICompanionExport = nil; return end
    -- Player APIs can return cleared/default values while loading or leaving the world.
    -- Keep the last in-world export and its original observation timestamps for disk saving.
    if not inWorld then return end
    local s = A.state
    local ok, encoded = pcall(function()
        local refreshMap = fullCollectionDue or questRefreshDue or collectionEvents.TAXI_NODE_STATUS_CHANGED
        -- Minute-based context capture is independent of one-second position sampling.
        if contextRefreshDue or not A.sections then
            local requested=requestedCollectors()
            local previous=A.sections
            A.Collect(requested)
            if not requested or requested.inventory then observeBagGear() end
            if not requested or requested.talents or requested.legacy then observePoints() end
            if not requested or requested.travel then observeTravel() end
            if milestonesDue then observeMilestones(previous); milestonesDue=false end
            if not requested then contextElapsed=0 end
            fullCollectionDue=false; collectionEvents={}; dirty=false; contextRefreshDue=false
        elseif questRefreshDue then
            refreshQuests()
        end
        observeQuestCompletion(); questRefreshDue = false
        local location = telemetry()
        local mapId = location.data and location.data.mapId
        if A.ObserveMap and (questRefreshDue or not mapCache or mapCacheId ~= mapId
            or refreshMap or now() - mapCache.observedAt >= 30) then
            mapCache = A.ObserveMap(mapId); mapCacheId = mapId
        end
        local sections = A.Object()
        for name, section in pairs(A.sections) do
            if name ~= "location" and name ~= "preferences" then sections[name] = section end
        end
        s.collectorExport = (s.collectorExport or 0) + 1
        local value = { schemaVersion = 2, characterId = s.characterId, sessionId = s.collectorSession,
            exportId = s.collectorSession .. ":" .. s.collectorExport, observedAt = now(), collectorRevision = s.collectorExport,
            sections = sections, events = snapshotEvents(s), telemetry = location, map = mapCache,
            blocked = (InCombatLockdown and InCombatLockdown() or false) or next(npc) ~= nil
                or (location.data and (location.data.onTaxi==true or location.data.inVehicle==true)) or false }
        local json = encodeSnapshot(value)
        if #json > 2000000 then error("Context exceeds 2 MB; export stopped.") end
        if A.VisualContext then
            local prepared=pcall(A.VisualContext.Queue or A.VisualContext.Prepare,value,fragments)
            if not prepared then A.diagnostics.visualContext="Visual context unavailable; normal export remains active." end
        end
        if A.RenderVisualLocation then
            A.visualBlocked=value.blocked
            local displayed=pcall(A.RenderVisualLocation,location)
            if not displayed then
                if A.HideVisualLocation then pcall(A.HideVisualLocation) end
                A.diagnostics.visualLocation="Visual prototype unavailable; normal exports remain active."
            end
        end
        lastExport = value
        return json
    end)
    if ok then AzerothAICompanionExport = encoded; AzerothAICompanionDB.exportOwner = s.characterId; A.diagnostics.export = nil
    else A.diagnostics.export = "Context could not be exported. Check /ai status; previous disk data may be stale." end
end

local opens = { GOSSIP_SHOW="gossip", QUEST_DETAIL="quest", QUEST_PROGRESS="quest", QUEST_COMPLETE="quest",
    MERCHANT_SHOW="merchant", TRAINER_SHOW="trainer", BANKFRAME_OPENED="bank" }
local closes = { GOSSIP_CLOSED="gossip", QUEST_FINISHED="quest", MERCHANT_CLOSED="merchant",
    TRAINER_CLOSED="trainer", BANKFRAME_CLOSED="bank" }

-- Move the previous character's exact disk bytes aside before this login replaces
-- the shared export. The visual worker still verifies identity, session and revision.
local function restoreBaseline(id, state)
    local db = AzerothAICompanionDB
    local owner = db.exportOwner
    local previous = owner and db.characters[owner]
    local raw = AzerothAICompanionExport
    if owner ~= id and previous and previous.collectContext and type(raw) == "string" and #raw <= 2000000 then
        previous.visualBaseline = raw
        previous.baselineSavedAt = now()
    end
    if owner and owner ~= id then raw = state.visualBaseline end
    state.visualBaseline = nil
    state.baselineSavedAt = nil
    -- Bound additional SavedVariables storage and match the receiver's eight slots.
    local entries = {}
    for _, character in pairs(db.characters) do
        if type(character.visualBaseline) == "string" then entries[#entries+1] = character end
    end
    table.sort(entries, function(a,b) return (a.baselineSavedAt or 0) > (b.baselineSavedAt or 0) end)
    local bytes = 0
    for index, character in ipairs(entries) do
        if character.collectContext and index <= 7 and bytes + #character.visualBaseline <= 4000000 then
            bytes = bytes + #character.visualBaseline
        else
            character.visualBaseline = nil
            character.baselineSavedAt = nil
        end
    end
    if A.VisualContext and A.VisualContext.UseSavedSnapshot then A.VisualContext.UseSavedSnapshot(raw) end
    AzerothAICompanionExport = raw
    if owner then db.exportOwner = id end
end

local function event(_, name, ...)
    if name == "PLAYER_LOGIN" then
        A.duelTimes=nil; A.crafterOpen=false
        inWorld = false
        loadingSnapshot = true
        logoutSaved = false
        contextRefreshDue = true
        AzerothAICompanionDB = AzerothAICompanionDB or { schemaVersion = 1, characters = {} }
        if AzerothAICompanionDB.schemaVersion ~= 1 then A.Print("Unsupported saved data."); return end
        local id = UnitGUID("player")
        if (issecretvalue and issecretvalue(id)) or not id then return end
        -- Scope the wire ID before hashing, restoring a baseline or queuing any events.
        if WOW_PROJECT_MAINLINE and WOW_PROJECT_ID == WOW_PROJECT_MAINLINE and GetBuildInfo
            and select(4, GetBuildInfo()) == 120107 then id = "Retail:" .. id end
        local s = AzerothAICompanionDB.characters[id]
        if not s then
            if not A.installedByCompanion then
                A.Print("For maps and advice, get the Windows app. Type /ai for download instructions.")
            end
            s = { characterId = id }
            A.ResetStripeGeometry(s)
        end
        AzerothAICompanionDB.characters[id] = s
        restoreBaseline(id, s)
        A.state = s
        -- Only fill missing choices. Explicit stop, visual off and custom rates survive login.
        if s.collectContext == nil then s.collectContext = not (s.profile and s.profile.shareContext == false) end
        if s.visualLocationEnabled == nil then s.visualLocationEnabled = true end
        s.visualUpdatesPerSecond = A.VisualUpdatesPerSecond()
        s.collectorSession = s.collectorSession or s.sessionId or (id .. ":" .. now() .. ":" .. math.random(100000,999999))
        if not s.collectorEvents then
            s.collectorEvents = {}
            local seen = {}
            for _, group in ipairs({s.flight and s.flight.events or {}, s.pending or {}}) do
                for _, previous in ipairs(group) do
                    if not seen[previous.sequence] then
                        s.collectorEvents[#s.collectorEvents + 1] = A.Copy(previous)
                        seen[previous.sequence] = true
                        s.collectorSequence = math.max(s.collectorSequence or 0, previous.sequence)
                    end
                end
            end
        end
        -- Windows may have received frames/events that never reached SavedVariables before a
        -- crash. Reserve a fresh counter range on login so restoring that older file cannot
        -- reuse their identities or leave complete context below an unseen revision barrier.
        -- These are ordering identifiers only; original observation timestamps stay unchanged.
        local counterFloor = now() * 1000
        s.collectorSequence = math.max(s.collectorSequence or 0, s.sequence or 0, counterFloor)
        s.collectorExport = math.max(s.collectorExport or 0, counterFloor)
        while #s.collectorEvents > 10000 do
            table.remove(s.collectorEvents, 1)
            s.expiredEvents = (s.expiredEvents or 0) + 1
        end
        A.ExportObservation()
        if s.collectContext and not AzerothAICompanionExport and not s.visualBaseline then
            A.Print("Collector ready. After entering the world, use /ai update once to save your character for Windows.")
        end
        return
    end
    if not A.state then return end
    if name == "PLAYER_LEAVING_WORLD" or name == "PLAYER_LOGOUT" then
        if name == "PLAYER_LOGOUT" and not logoutSaved and A.state.collectContext and lastExport then
            -- Finalize the last valid in-world snapshot; never query cleared player APIs here.
            local ok = pcall(function()
                record("session_ended", "logout_or_reload", nil, now())
                local value = A.Copy(lastExport)
                A.state.collectorExport = (A.state.collectorExport or 0) + 1
                value.collectorRevision = A.state.collectorExport
                value.exportId = A.state.collectorSession .. ":" .. value.collectorRevision
                value.observedAt = now()
                value.events = A.Copy(A.state.collectorEvents)
                value.blocked = false -- The character is unloading; observations keep their original timestamps.
                local encoded = A.Json.encode(value)
                if #encoded > 2000000 then error("Context exceeds 2 MB; export stopped.") end
                AzerothAICompanionExport = encoded
                logoutSaved = true
            end)
            if not ok then A.diagnostics.export = "Final snapshot unavailable; previous export retained." end
        end
        inWorld = false
        A.bankOpen=false; A.tradeSkillOpen=false; A.trainerOpen=false; A.merchantOpen=false
        A.duelTimes=nil; A.crafterOpen=false
        A.auctionOpen=false; A.auctionQuery=nil; A.taxiOpen=false; npc={}
        if A.HideVisualLocation then A.HideVisualLocation() end
        return -- SavedVariables persist the last complete in-world export; do not recollect here.
    end
    if name == "PLAYER_ENTERING_WORLD" then
        inWorld = true
        logoutSaved = false
        contextRefreshDue = true
        questRefreshDue = true
        fullCollectionDue=true
    end
    if not inWorld then return end
    if name=="DUEL_REQUESTED" or name=="DUEL_FINISHED" then
        if not A.state.collectContext then return end
        -- No event arguments. An invitation and a finish are independent observations.
        local client=A.collectors.client()
        local key=client.flavor.."/"..client.version.."/"..client.build
        if not A.duelTimes or A.duelTimes.clientKey~=key then A.duelTimes={clientKey=key} end
        if name=="DUEL_REQUESTED" then A.duelTimes.duelRequestedAt=now() else A.duelTimes.duelFinishedAt=now() end
        contextRefreshDue=true
    elseif name=="PLAYER_GUILD_UPDATE" then
        if (...)~="player" then return end
        contextRefreshDue=true
    elseif name=="CRAFTINGORDERS_SHOW_CRAFTER" then A.crafterOpen=true
    elseif name=="CRAFTINGORDERS_HIDE_CRAFTER" then A.crafterOpen=false end
    if name=="PLAYER_SPECIALIZATION_CHANGED" then
        -- This notification also covers party/raid members. Only the player's unit
        -- authorizes a player-context refresh or a strategic specialization event.
        local unit=...
        if unit~="player" then return end
    end
    if name=="PLAYER_INTERACTION_MANAGER_FRAME_HIDE" then
        local kind=...
        if not Enum or not Enum.PlayerInteractionType or kind~=Enum.PlayerInteractionType.ItemUpgrade then return end
    end
    if eventCollectors[name] then collectionEvents[name]=true end
    if A.retailEvents and (A.retailEvents[name] or name=="QUEST_TURNED_IN") then contextRefreshDue=true end
    if name=="NEW_PET_ADDED" or name=="PET_JOURNAL_PET_DELETED"
        or name=="MAP_EXPLORATION_UPDATED" or name=="NEW_MOUNT_ADDED" or name=="PET_STABLE_SHOW"
        or name=="PET_STABLE_UPDATE" or name=="PET_STABLE_CLOSED" then contextRefreshDue=true end
    if name=="ZONE_CHANGED" or name=="ZONE_CHANGED_NEW_AREA" or name=="ZONE_CHANGED_INDOORS"
        or name=="PLAYER_MOUNT_DISPLAY_CHANGED" then
        contextRefreshDue=true
    end
    if fullCollectionEvents[name] then fullCollectionDue=true end
    if name=="HONOR_LEVEL_UPDATE" or name=="UPDATE_INSTANCE_INFO" or name=="PLAYER_PVP_RANK_CHANGED" or name=="HONOR_XP_UPDATE" then contextRefreshDue=true end
    if A.state.collectContext and (name=="ENCOUNTER_END" or name=="PVP_MATCH_COMPLETE" or name=="PLAYER_DEAD"
        or name=="PLAYER_ALIVE" or name=="PLAYER_UNGHOST") then
        contextRefreshDue=true
        if not A.collectors.client then return end
        local client=A.collectors.client()
        local value={sourceEvent=name,client=client}
        if name=="ENCOUNTER_END" then
            local id,label,difficulty,size,success=...
            value.encounterId=id; value.name=label; value.difficultyId=difficulty; value.groupSize=size; value.success=success
            A.Json.encode(value)
            if type(id)=="number" and id>0 and type(difficulty)=="number" and (success==0 or success==1) then
                record("encounter_result",tostring(id)..":"..tostring(difficulty),nil,value)
            end
        elseif name=="PVP_MATCH_COMPLETE" then
            local _,duration=...
            value.duration=duration
            if client.flavor=="Retail" and A.RetailMatch then
                local ok,match=pcall(A.RetailMatch,true)
                if ok then value.match=match end
            end
            A.Json.encode(value)
            record("match_finished","pvp",nil,value)
        elseif name=="PLAYER_DEAD" then
            if not A.deathPending then record("player_death","player",nil,value) end
            A.deathPending=true
        elseif A.deathPending then
            A.deathPending=nil
            record("player_recovery","player",nil,value)
        end
    end
    if name=="LFG_COMPLETION_REWARD" and type(GetInstanceInfo)=="function" then
        -- Observed completion reward only; entering/leaving or killing a boss never proves dungeon completion.
        local title,kind,difficulty,_,_,_,_,instanceId=GetInstanceInfo()
        local observed={name=title,instanceType=kind,difficultyId=difficulty,instanceId=instanceId,sourceEvent=name,client=A.collectors.client and A.collectors.client()}
        A.Json.encode(observed)
        if kind=="party" then
            local key=tostring(instanceId or "observed")..":"..tostring(difficulty or 0)
            local previous=A.state.lastDungeonCompletion
            if not previous or previous.key~=key or now()-previous.observedAt>=30 then
                A.state.lastDungeonCompletion={key=key,observedAt=now()}
                contextRefreshDue=true; record("dungeon_completed",key,nil,observed)
            end
        end
    end
    if name=="TAXIMAP_OPENED" then
        A.taxiOpen=true;npc.taxi=true;contextRefreshDue=true
        -- Capture read-only character routes immediately: the player may choose a flight before the next export tick.
        if A.state.collectContext and A.collectors.travel then pcall(function()
            local data,status,diagnostic=A.collectors.travel()
            A.Json.encode(data)
            A.sections.travel={status=status or "partial",observedAt=now(),data=data,diagnostic=diagnostic}
            observeTravel()
        end) end
    end
    if name=="TAXIMAP_CLOSED" then A.taxiOpen=false;npc.taxi=nil;contextRefreshDue=true end
    if name=="TAXI_NODE_STATUS_CHANGED" then contextRefreshDue=true;mapCache=nil end
    if name=="PLAYER_CONTROL_LOST" or name=="PLAYER_CONTROL_GAINED" then contextRefreshDue=true end
    if name=="HEARTHSTONE_BOUND" then
        if A.CaptureHearthstoneBind then pcall(A.CaptureHearthstoneBind) end
        contextRefreshDue=true
    end
    if name=="UNIT_SPELLCAST_SUCCEEDED" then
        local unit,_,spell=...
        local stone=A.sections and A.sections.travel and A.sections.travel.data and A.sections.travel.data.hearthstone
        if unit=="player" and stone and stone.spellId and stone.spellId==spell then
            contextRefreshDue=true;fullCollectionDue=true;record("hearthstone_used","home",nil,stone.bindName)
        end
    end
    if name=="FACTION_STANDING_CHANGED" or name=="PLAYER_TALENT_UPDATE" or name=="TRAIT_CONFIG_UPDATED"
        or name=="ACHIEVEMENT_EARNED" or name=="SPELLS_CHANGED" then
        A.state.travelPriceRevision=now()
        if A.state.travelCache then A.state.travelCache.fares=A.Object() end
    end
    if name == "QUEST_LOG_UPDATE" or name == "QUEST_ACCEPTED" or name == "QUEST_REMOVED" or name == "QUEST_TURNED_IN" then
        -- Coalesce frequent log events; the next one-second export reads only the quest collector.
        questRefreshDue = true
    end
    if opens[name] then npc[opens[name]] = true end
    if closes[name] then npc[closes[name]] = nil end
    if name=="MAIL_SHOW" then
        contextRefreshDue=true; fullCollectionDue=true
        record("mailbox_opened","mailbox",nil,now())
    end
    if name=="BANKFRAME_OPENED" then A.bankOpen=true; contextRefreshDue=true end
    if name=="BANKFRAME_CLOSED" then A.bankOpen=false; contextRefreshDue=true end
    if name=="TRADE_SKILL_SHOW" then A.tradeSkillOpen=true; contextRefreshDue=true end
    if name=="TRADE_SKILL_LIST_UPDATE" and A.tradeSkillOpen then contextRefreshDue=true end
    if name=="TRADE_SKILL_CLOSE" then A.tradeSkillOpen=false; contextRefreshDue=true end
    if name=="TRAINER_SHOW" then A.trainerOpen=true; contextRefreshDue=true end
    if name=="TRAINER_CLOSED" then A.trainerOpen=false; contextRefreshDue=true end
    if (name=="TRAINER_UPDATE" or name=="TRAINER_SERVICE_INFO_NAME_UPDATE" or name=="TRAINER_DESCRIPTION_UPDATE")
        and A.trainerOpen then contextRefreshDue=true end
    if name=="MERCHANT_SHOW" then A.merchantOpen=true; contextRefreshDue=true end
    if name=="MERCHANT_CLOSED" then A.merchantOpen=false; contextRefreshDue=true end
    if name=="MERCHANT_UPDATE" and A.merchantOpen then contextRefreshDue=true end
    if name=="AUCTION_HOUSE_SHOW" then A.auctionOpen=true; A.auctionQuery=nil; npc.auction=true; contextRefreshDue=true end
    if name=="AUCTION_HOUSE_CLOSED" then A.auctionOpen=false; A.auctionQuery=nil; npc.auction=nil; contextRefreshDue=true end
    if A.auctionOpen and (name=="COMMODITY_SEARCH_RESULTS_UPDATED" or name=="ITEM_SEARCH_RESULTS_UPDATED"
        or name=="ITEM_SEARCH_RESULTS_ADDED") then
        local key=...
        local query=name=="COMMODITY_SEARCH_RESULTS_UPDATED" and {kind="commodity",itemId=key} or {kind="item",itemKey=key}
        A.Json.encode(query)
        A.auctionQuery=query; contextRefreshDue=true
    end
    if name=="PLAYER_LEVEL_UP" or name=="PLAYER_EQUIPMENT_CHANGED" or name=="SPELLS_CHANGED"
        or name=="EQUIPMENT_SETS_CHANGED" or name=="EQUIPMENT_SWAP_FINISHED"
        or name=="GROUP_ROSTER_UPDATE" or name=="BAG_UPDATE_DELAYED" or name=="PLAYERBANKSLOTS_CHANGED"
        or name=="ITEM_DATA_LOAD_RESULT" or name=="PLAYER_MONEY" or name=="UPDATE_INVENTORY_DURABILITY" or name=="NEW_RECIPE_LEARNED"
        or name=="PLAYER_TALENT_UPDATE" or name=="TRAIT_CONFIG_UPDATED" or name=="TRAIT_TREE_CURRENCY_INFO_UPDATED"
        or name=="PLAYER_MAX_LEVEL_UPDATE" or name=="PLAYER_SPECIALIZATION_CHANGED" or name=="ACHIEVEMENT_EARNED" then contextRefreshDue=true end
    if name == "PLAYER_ENTERING_WORLD" then
        local _, reloaded = ...
        if loadingSnapshot and A.state.collectContext then
            -- Login restores SavedVariables; only an explicit UI reload queues new advice.
            record(reloaded and "session_started" or "session_loaded", reloaded and "reload" or "login", nil, now())
        end
        loadingSnapshot = false
    elseif name == "QUEST_ACCEPTED" then local id = ...; record("quest_accepted", tostring(id), nil, id)
    elseif name == "QUEST_TURNED_IN" then local id = ...; record("quest_turned_in", tostring(id), nil, id)
    elseif name == "QUEST_REMOVED" then local id = ...; record("quest_removed", tostring(id), nil, id)
    elseif name == "PLAYER_LEVEL_UP" then local level = ...; record("level_changed", "level", nil, level)
    elseif name == "PLAYER_EQUIPMENT_CHANGED" then local slot = ...; record("equipment_changed", tostring(slot), nil, GetInventoryItemID("player", slot))
    elseif name == "ZONE_CHANGED_NEW_AREA" then
        if not (UnitOnTaxi and UnitOnTaxi("player")) and not (UnitInVehicle and UnitInVehicle("player"))
            and GetUnitSpeed and GetUnitSpeed("player")>0 then record("zone_changed", "zone", nil, GetZoneText()) end
    elseif name == "NEW_RECIPE_LEARNED" then local id = ...; record("recipe_learned", tostring(id), nil, id)
    elseif name == "LEARNED_SPELL_IN_TAB" then local id = ...; record("spell_learned", tostring(id), nil, id); contextRefreshDue=true
    elseif name == "GROUP_ROSTER_UPDATE" then record("group_changed", "party")
    elseif name == "NEW_MOUNT_ADDED" then local id = ...; record("mount_acquired", tostring(id), nil, id)
    elseif name == "PLAYER_SPECIALIZATION_CHANGED" then record("specialization_changed", "player")
    elseif name == "ACHIEVEMENT_EARNED" and not A.retailEvents then
        local id = ...
        local constants = Constants and Constants.LegacyConsts
        local ok, reward = pcall(function()
            return C_Traits.GetTraitCurrencyForAchievement(constants.LEGACY_POINTS_TRAIT_CURRENCY_ID, id)
        end)
        if ok and reward and reward > 0 then record("legacy_challenge_completed", tostring(id), nil, id) end
    elseif name == "CHAT_MSG_SYSTEM" then return -- Never export chat text.
    elseif name == "SKILL_LINES_CHANGED" or name == "FACTION_STANDING_CHANGED" then
        -- Coalesce bursts before comparing milestones; do not enumerate all collectors per event.
        milestonesDue=true; contextRefreshDue=true
    end
    dirty = true
end

frame:SetScript("OnEvent", function(...)
    local ok = pcall(event, ...)
    if not ok then A.diagnostics.events = "An event was unavailable; other collectors remain active." end
end)
for name in pairs(A.retailEvents or {}) do
    if not pcall(frame.RegisterEvent,frame,name) then A.diagnostics[name]="Event unavailable on this client." end
end
for _, name in ipairs({"PLAYER_LOGIN","PLAYER_LOGOUT","PLAYER_LEAVING_WORLD","PLAYER_ENTERING_WORLD","QUEST_ACCEPTED","QUEST_TURNED_IN",
    "QUEST_REMOVED","QUEST_LOG_UPDATE","PLAYER_LEVEL_UP","PLAYER_EQUIPMENT_CHANGED","EQUIPMENT_SETS_CHANGED","EQUIPMENT_SWAP_FINISHED","ZONE_CHANGED","ZONE_CHANGED_NEW_AREA",
    "PLAYER_MOUNT_DISPLAY_CHANGED","ZONE_CHANGED_INDOORS",
    "PLAYER_XP_UPDATE","PLAYER_MAX_LEVEL_UPDATE","PLAYER_MONEY","BAG_UPDATE_DELAYED","ITEM_DATA_LOAD_RESULT","UPDATE_INVENTORY_DURABILITY","AREA_POIS_UPDATED","TAXI_NODE_STATUS_CHANGED","TAXIMAP_OPENED","TAXIMAP_CLOSED","PLAYER_CONTROL_LOST","PLAYER_CONTROL_GAINED","HEARTHSTONE_BOUND","UNIT_SPELLCAST_SUCCEEDED",
    "SKILL_LINES_CHANGED","FACTION_STANDING_CHANGED","PLAYER_TALENT_UPDATE","TRAIT_CONFIG_UPDATED","PLAYER_SPECIALIZATION_CHANGED",
    "TRAIT_TREE_CURRENCY_INFO_UPDATED","ACHIEVEMENT_EARNED",
    "ENCOUNTER_END","UPDATE_INSTANCE_INFO","PVP_MATCH_COMPLETE","PLAYER_PVP_RANK_CHANGED","HONOR_XP_UPDATE","HONOR_LEVEL_UPDATE",
    "DUEL_REQUESTED","DUEL_FINISHED","PLAYER_GUILD_UPDATE",
    "PLAYER_DEAD","PLAYER_ALIVE","PLAYER_UNGHOST","MAP_EXPLORATION_UPDATED","PET_STABLE_SHOW","PET_STABLE_UPDATE","PET_STABLE_CLOSED",
    "NEW_RECIPE_LEARNED","NEW_MOUNT_ADDED","NEW_PET_ADDED","PET_JOURNAL_PET_DELETED","LFG_COMPLETION_REWARD","GOSSIP_SHOW","GOSSIP_CLOSED","QUEST_DETAIL","QUEST_PROGRESS","QUEST_COMPLETE",
    "QUEST_FINISHED","MAIL_SHOW","MERCHANT_SHOW","MERCHANT_CLOSED","TRAINER_SHOW","TRAINER_CLOSED","BANKFRAME_OPENED","BANKFRAME_CLOSED",
    "TRAINER_UPDATE","TRAINER_SERVICE_INFO_NAME_UPDATE","TRAINER_DESCRIPTION_UPDATE","MERCHANT_UPDATE",
    "AUCTION_HOUSE_SHOW","AUCTION_HOUSE_CLOSED","COMMODITY_SEARCH_RESULTS_UPDATED","ITEM_SEARCH_RESULTS_UPDATED","ITEM_SEARCH_RESULTS_ADDED",
    "PLAYERBANKSLOTS_CHANGED","TRADE_SKILL_SHOW","TRADE_SKILL_LIST_UPDATE","TRADE_SKILL_CLOSE","SPELLS_CHANGED","LEARNED_SPELL_IN_TAB","GROUP_ROSTER_UPDATE"}) do
    local ok = pcall(frame.RegisterEvent, frame, name)
    if not ok then A.diagnostics[name] = "Event unavailable on this client." end
end
frame:SetScript("OnUpdate", function(_, delta)
    if A.VisualContext and A.VisualContext.Update then A.VisualContext.Update() end
    elapsed = elapsed + delta
    exportElapsed=exportElapsed+delta
    if inWorld then contextElapsed = contextElapsed + delta end
    if not A.state then return end
    local interval=1/A.VisualUpdatesPerSecond()
    if elapsed+0.000001 < interval then return end
    -- Do not catch up missed frames with a burst of expensive exports.
    elapsed=math.max(0,elapsed-interval)
    if elapsed>=interval then elapsed=0 end
    if contextElapsed+0.000001 >= 60 then contextRefreshDue = true; fullCollectionDue=true end
    samples = samples + 1
    -- Faster display pages and position samples never accelerate character collection or disk serialization.
    if exportElapsed+0.000001>=1 then
        exportElapsed=math.max(0,exportElapsed-1)
        if exportElapsed>=1 then exportElapsed=0 end
        A.ExportObservation()
    elseif inWorld and A.state.collectContext and A.state.visualLocationEnabled and A.RenderVisualLocation then
        local location=telemetry()
        A.visualBlocked=(InCombatLockdown and InCombatLockdown() or false) or next(npc)~=nil
            or (location.data and (location.data.onTaxi==true or location.data.inVehicle==true)) or false
        local ok=pcall(A.RenderVisualLocation,location)
        if not ok then
            if A.HideVisualLocation then pcall(A.HideVisualLocation) end
            A.diagnostics.visualLocation="Visual prototype unavailable; normal exports remain active."
        end
    end
end)

local function reloadInterface()
    if C_UI and C_UI.Reload then C_UI.Reload() else ReloadUI() end
end

SLASH_AZEROTHAICOMPANION1 = "/ai"
SLASH_AZEROTHAICOMPANIONLEGACY1 = "/azerothaicompanion"
SLASH_AZEROTHAICOMPANIONLEGACY2 = "/aac"
local function printCollectorHelp()
    A.Print("/ai opens Collector settings. /ai help lists commands.")
    A.Print("/ai update reloads the UI and saves collected data. /ai refresh collects a fresh snapshot.")
    A.Print("/ai export resumes collection. /ai stop pauses collection. /ai status prints diagnostics.")
    A.Print("/ai visual on or off toggles the display. /ai fps:1 through /ai fps:5 sets its update rate.")
    A.Print("/ai stripe, compact or legacy changes display mode. /ai top, bottom, left or right changes the edge.")
    A.Print("/ai unlock or lock controls dragging in legacy mode. /ai reset restores the default display position.")
end

local function collectorCommand(input)
    local command = (input or ""):lower():match("^%s*(%S*)")
    if command == "help" then return printCollectorHelp() end
    if not A.state then A.Print("Character context is not ready."); return end
    if command=="compact" or command=="stripe" or command=="legacy" or command=="top" or command=="bottom" or command=="left" or command=="right"
        or command=="reset" or command=="lock" or command=="unlock" then
        A.StripeCommand(command)
    elseif command=="fps" or command:match("^fps:") then
        local text=(input or ""):lower():match("^%s*fps%s*:%s*(.-)%s*$")
            or (input or ""):lower():match("^%s*fps%s+(.-)%s*$")
        local rate=tonumber(text)
        if not rate or rate<1 or rate>5 or rate%1~=0 then A.Print("Usage: /ai fps:1 through /ai fps:5."); return end
        A.state.visualUpdatesPerSecond=rate; elapsed=0
        A.Print("Visual display rate: "..rate.." updates per second. Windows synchronizes automatically. Collection and display settings are unchanged.")
    elseif command == "export" or command == "update" or command == "refresh" then
        A.state.collectContext = true; dirty = true; contextRefreshDue = true; fullCollectionDue=true; A.ExportObservation()
        A.Print("Local export enabled. Use /ai update, or log out, to save it for Windows. This does not send data to an AI provider.")
    elseif command == "visual" then
        local mode = (input or ""):lower():match("^%s*visual%s+(%S+)")
        if mode ~= "on" and mode ~= "off" then A.Print("/ai visual on | off. Show or hide the read-only visual display. Windows capture is always enabled."); return end
        A.state.visualLocationEnabled = mode == "on"
        if mode == "off" and A.HideVisualLocation then A.HideVisualLocation() end
        A.Print(mode == "on" and "Experimental visual location display enabled. No game input or AI request is generated. Policy approval is unverified."
            or "Visual location display disabled.")
    elseif command == "stop" then
        A.duelTimes=nil; A.crafterOpen=false
        A.state.collectContext = false; AzerothAICompanionExport = nil
        if A.HideVisualLocation then A.HideVisualLocation() end
        A.Print("Local export disabled. Use /ai export to resume.")
    elseif command == "status" then
        A.Print((A.state.collectContext and "Local export enabled." or "Local export disabled.")
            .. " Save with /ai update or logout; no live connection. Events retained: " .. #A.state.collectorEvents
            .. "; expired journal entries: " .. (A.state.expiredEvents or 0).."; visual updates/sec: "..A.VisualUpdatesPerSecond())
        for key, message in pairs(A.diagnostics) do A.Print(key .. ": " .. message) end
    else
        printCollectorHelp()
    end
end
local openOptions
-- The legacy aliases keep their export-only update behavior.
SlashCmdList.AZEROTHAICOMPANIONLEGACY = collectorCommand
SlashCmdList.AZEROTHAICOMPANION = function(input)
    local text = (input or ""):lower()
    if text:match("^%s*$") and openOptions then return openOptions() end
    if text:match("^%s*update%s*$") then return reloadInterface() end
    if text:match("^%s*update%s") then return A.Print("Usage: /ai update") end
    return collectorCommand(input)
end

-- Register once for either edition. Build widgets on first show, after character
-- selection. Reading a setting must never trigger an export or change a choice.
local function buildCollectorPanel(panel)
    local refresh
    local function label(parent,text,x,y,font)
        local item=parent:CreateFontString(nil,"ARTWORK",font or "GameFontHighlight")
        item:SetPoint("TOPLEFT",parent,"TOPLEFT",x,-y)
        item:SetText(text)
        return item
    end
    local function action(command)
        if not A.state then return end
        collectorCommand(command)
        refresh()
    end
    local function button(text,x,y,width,click)
        local item=CreateFrame("Button",nil,panel,"UIPanelButtonTemplate")
        item:SetPoint("TOPLEFT",panel,"TOPLEFT",x,-y)
        item:SetSize(width,26)
        item:SetText(text)
        item:SetScript("OnClick",click)
        return item
    end
    local function check(text,y,on,off)
        local item=CreateFrame("CheckButton",nil,panel,"UICheckButtonTemplate")
        item:SetPoint("TOPLEFT",panel,"TOPLEFT",16,-y)
        item:SetSize(28,28)
        item:SetHitRectInsets(0,-300,0,0)
        label(item,text,32,7)
        item:SetScript("OnClick",function(self) action(self:GetChecked() and on or off) end)
        return item
    end

    label(panel,"AzerothAICompanion",20,14,"GameFontNormalLarge")
    label(panel,"Changes apply immediately to this character.",20,43,"GameFontHighlightSmall")
    local export=check("Collect and export local game context",68,"export","stop")
    local display=check("Show the visual display",98,"visual on","visual off")
    local legacy=check("Use the original movable display",128,"legacy","stripe")
    label(panel,"Updates per second",20,176,"GameFontNormal")
    local rates={}
    for i=1,5 do
        local rate=i
        rates[i]=button(tostring(rate),190+(i-1)*52,169,48,function() action("fps:"..rate) end)
    end

    local sizeLabel=label(panel,"Height (pixels)",20,208,"GameFontNormal")
    local sizes={}
    for i=1,3 do
        local n=i
        sizes[i]=button(tostring(i),190+(i-1)*52,201,48,function()
            A.state.stripeSize=n
            refresh()
        end)
    end
    label(panel,"Start offset (px)",20,242,"GameFontNormal")
    local offsetLabel=label(panel,"0",277,242)
    local function shift(delta)
        A.state.stripeOffset=math.min(256,math.max(0,(A.state.stripeOffset or 0)+delta))
        refresh()
    end
    local offsets={}
    for i,d in ipairs({-16,-1,1,16}) do
        local delta=d
        offsets[i]=button(d>0 and "+"..d or tostring(d),({175,222,320,367})[i],235,44,function() shift(delta) end)
    end
    local top=button("Top",20,276,48,function() action("top") end)
    local bottom=button("Bottom",72,276,72,function() action("bottom") end)
    local left=button("Left",148,276,50,function() action("left") end)
    local right=button("Right",202,276,58,function() action("right") end)
    local drag=button("Unlock",264,276,72,function()
        action(A.StripeUnlocked() and "lock" or "unlock")
    end)
    local reset=button("Reset stripe",340,276,106,function() action("reset") end)
    local mode=label(panel,"",20,316,"GameFontHighlightSmall")
    label(panel,"Local export",20,358,"GameFontNormal")
    local summary=label(panel,"",20,382,"GameFontHighlightSmall")
    local update=button("Refresh data",20,406,130,function() action("refresh") end)
    local status=button("Print diagnostics",156,406,150,function() action("status") end)
    local reload=button("Reload UI",312,406,134,reloadInterface)
    label(panel,"Save with /ai update or logout.",20,446,"GameFontHighlightSmall")

    if not A.installedByCompanion then
        label(panel,"Get the Windows app for maps and advice",20,470,"GameFontNormal")
        label(panel,"Click the project address, press Ctrl+C and paste it into your browser.",20,490,"GameFontHighlightSmall")
        label(panel,"Go to Releases and download the latest AzerothAICompanion.exe.",20,506,"GameFontHighlightSmall")
        local url="https://github.com/Zaleo80/AzerothAICompanion"
        local link=CreateFrame("EditBox",nil,panel,"InputBoxTemplate")
        link:SetPoint("TOPLEFT",panel,"TOPLEFT",26,-523)
        link:SetSize(420,26)
        link:SetAutoFocus(false)
        link:SetText(url)
        link:SetCursorPosition(0)
        link:SetScript("OnMouseUp",function(self) self:HighlightText() end)
        link:SetScript("OnTextChanged",function(self,userInput)
            if userInput then self:SetText(url); self:HighlightText() end
        end)
        link:SetScript("OnEscapePressed",function(self) self:ClearFocus() end)
        link:SetScript("OnEnterPressed",function(self) self:ClearFocus() end)
        link:SetScript("OnEditFocusLost",function(self)
            self:HighlightText(0,0)
            self:SetCursorPosition(0)
        end)
    end

    refresh=function()
        local state=A.state
        local ready=state~=nil
        local automatic=ready and not state.legacyDisplay
        export:SetChecked(ready and state.collectContext or false)
        display:SetChecked(ready and state.visualLocationEnabled or false)
        legacy:SetChecked(ready and state.legacyDisplay or false)
        for _,item in ipairs({export,display,legacy,reset,status,reload}) do item:SetEnabled(ready) end
        update:SetEnabled(ready and state.collectContext or false)
        for i,item in ipairs(rates) do
            local selected=ready and i==A.VisualUpdatesPerSecond()
            item:SetEnabled(ready)
            item:SetButtonState(selected and "PUSHED" or "NORMAL",selected)
            item:SetText(selected and ("|cffffd100"..i.."|r") or tostring(i))
        end
        local active=ready and state.collectContext and state.visualLocationEnabled
        for _,item in ipairs({top,bottom,left,right,offsets[1],offsets[2],offsets[3],offsets[4]}) do item:SetEnabled(active and automatic or false) end
        sizeLabel:SetText(ready and state.stripeEdge and "Width (pixels)" or "Height (pixels)")
        offsetLabel:SetText(tostring(ready and state.stripeOffset or 0))
        for i,item in ipairs(sizes) do
            item:SetEnabled(active and automatic or false)
            local selected=ready and (state.stripeSize or 1)==i
            item:SetButtonState(selected and "PUSHED" or "NORMAL",selected)
        end
        local count,offset,length=A.StripeDimensions()
        drag:SetEnabled(active and not automatic or false)
        local unlocked=A.StripeUnlocked()
        drag:SetText(unlocked and "Lock" or "Unlock")
        local edge=ready and (state.stripeEdge or (state.stripePosition==1 and "bottom" or "top"))
        mode:SetText(not active and "Enable collection and visual display to position it."
            or unlocked and "Drag the handle, then click it to lock."
            or state.legacyDisplay and "Original display. Unlock to move or reset to return to the top left."
            or not A.StripeVisible() and "Switching display or using the original display in a small window."
            or (edge.." · "..count.." px thick · "..length.." px long · offset "..offset.." px"))
        summary:SetText(ready and ("Events retained: "..#(state.collectorEvents or {})..
            "     Expired: "..(state.expiredEvents or 0)) or "")
    end
    local elapsed=0
    panel:SetScript("OnUpdate",function(_,delta)
        elapsed=elapsed+delta
        if elapsed>=.5 then elapsed=0; refresh() end
    end)
    return refresh
end

local function registerCollectorPanel()
    local modern=Settings and Settings.RegisterCanvasLayoutCategory and Settings.RegisterAddOnCategory
    if not modern and not InterfaceOptions_AddCategory then return end
    local panel=CreateFrame("Frame",nil,UIParent)
    panel.name="AzerothAICompanion"
    panel:Hide()
    local refresh
    panel:SetScript("OnShow",function()
        refresh=refresh or buildCollectorPanel(panel)
        refresh()
    end)
    if modern then
        local category=Settings.RegisterCanvasLayoutCategory(panel,panel.name)
        Settings.RegisterAddOnCategory(category)
        openOptions=function()
            if Settings.OpenToCategory then Settings.OpenToCategory(category:GetID())
            else collectorCommand("help") end
        end
    else
        InterfaceOptions_AddCategory(panel)
        openOptions=function()
            if InterfaceOptionsFrame_OpenToCategory then InterfaceOptionsFrame_OpenToCategory(panel)
            else collectorCommand("help") end
        end
    end
end
registerCollectorPanel()
