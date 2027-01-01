local _, A = ...
-- Reuse the collector's exact Mainline gate. Older or unsupported clients keep
-- their existing collectors and never register Mainline-only events.
local supported, client = pcall(A.collectors.client)
if not supported or client.flavor ~= "Retail" then return end
A.collectors.legacy = nil

-- Only copy explicitly selected public fields. A failed or restricted read
-- cannot supply a default zero, a negative answer or an opaque game object.
local function read(fn, ...)
    if type(fn) ~= "function" then return nil end
    local ok, value = pcall(fn, ...)
    if not ok or (issecretvalue and issecretvalue(value)) then return nil end
    return value
end
local function scalar(value)
    if issecretvalue and issecretvalue(value) then return nil end
    if type(value) == "boolean" or type(value) == "string" and #value <= 512
        or type(value) == "number" and value == value and math.abs(value) < 1e15 then return value end
    return nil
end
local function get(row, key) return row[key] end
local function field(row, key) return scalar(read(get, row, key)) end
A.RetailField = field
local function selectFields(row, keys)
    if type(row) ~= "table" then return nil end
    local data = A.Object()
    for _, key in ipairs(keys) do data[key] = field(row, key) end
    if next(data) then return data end
    return nil
end
local function id(value)
    return type(value) == "number" and value > 0 and value <= 2147483647 and value % 1 == 0
end
local function rows(list, limit, project)
    if type(list) ~= "table" then return nil end
    local result = {}
    for i = 1, math.min(#list, limit) do
        local item = read(get, list, i)
        if item ~= nil then
            local row = read(project, item)
            if row then result[#result+1] = row end
        end
    end
    return result
end
local function partial(data, diagnostic)
    if not next(data) then return nil, "unavailable", diagnostic end
    return data, "partial", diagnostic
end

-- These are independent observations even when no mount is active.
function A.FlightArea()
    local map = read(C_Map.GetBestMapForUnit, "player")
    if not id(map) then return end
    local area = {mapId=map}
    local function flag(key, fn)
        local value = read(fn)
        if type(value) == "boolean" then area[key] = value end
    end
    flag("steady", IsFlyableArea)
    flag("advanced", IsAdvancedFlyableArea)
    flag("unlocked", (C_MountJournal or {}).IsDragonridingUnlocked)
    if area.steady ~= nil or area.advanced ~= nil or area.unlocked ~= nil then return area end
end

-- A journal entry alone cannot establish permission at the current position.
-- Use the current player's collected flight list without changing journal filters.
function A.PersonalFlight(flying, air, area)
    local api = C_MountJournal or {}
    -- Switching styles, owning a mount and being in a flyable area are
    -- independent of this character's ability on the currently active mount.
    local gliding,canGlide = C_PlayerInfo.GetGlidingInfo()
    local advanced = area.advanced == true and area.unlocked == true
        and scalar(canGlide) == true
    local steady = area.steady == true and flying == true and scalar(gliding) == false
        and type(air) == "number" and air > 7 and air <= 100
    if steady then return {steady=true, airborne=true, gliding=false, flightSpeed=air} end
    if not advanced then return nil end
    local mounts = read(api.GetCollectedDragonridingMounts)
    if type(mounts) ~= "table" then return nil end
    for i = 1, math.min(#mounts, 512) do
        local mount = read(get, mounts, i)
        if id(mount) and read(api.GetMountUsabilityByID, mount, true) == true then
            ---@cast mount number
            local _,_,_,active=api.GetMountInfoByID(mount)
            if scalar(active) == true then
                return {mountId=mount, active=true, usable=true, advanced=true, unlocked=true, canGlide=true}
            end
        end
    end
end

function A.RetailSpecialization()
    local api = C_SpecializationInfo or {}
    local index = read(api.GetSpecialization)
    if not id(index) then return nil end
    ---@cast index number
    return read(function()
        local spec, name, _, _, role, stat = api.GetSpecializationInfo(index)
        spec = scalar(spec)
        if id(spec) then return { id=spec, name=scalar(name), role=scalar(role), primaryStat=scalar(stat) } end
    end)
end

function A.RetailItemLevel(link)
    local level = scalar(read(C_Item and C_Item.GetDetailedItemLevelInfo, link))
    if id(level) then return level end
end

function A.RetailQuest(info)
    local data = selectFields(info, {"campaignID","frequency","isTask","isStory","isBounty","isScaling","questClassification"}) or A.Object()
    local api = C_QuestLog or {}
    local quest = field(info, "questID")
    if not id(quest) then return nil end
    data.worldQuest = scalar(read(api.IsWorldQuest, quest))
    data.accountQuest = scalar(read(api.IsAccountQuest, quest))
    data.accountCompletionFlag = scalar(read(api.IsQuestFlaggedCompletedOnAccount, quest))
    if not id(data.campaignID) then data.campaignID = scalar(read(C_CampaignInfo and C_CampaignInfo.GetCampaignID, quest)) end
    if data.worldQuest == true then
        data.zoneId = scalar(read(C_TaskQuest and C_TaskQuest.GetQuestZoneID, quest))
    end
    if next(data) then return data end
end

A.collectors.campaigns = function()
    local api = C_CampaignInfo or {}
    local campaigns = rows(read(api.GetAvailableCampaigns), 48, function(key)
        if not id(key) then return end
        local info = read(api.GetCampaignInfo, key)
        local chapter = scalar(read(api.GetCurrentChapterID, key))
        local detail = id(chapter) and read(api.GetCampaignChapterInfo, chapter) or nil
        return { campaignID=key, name=field(info,"name"), state=scalar(read(api.GetState,key)),
            chapterID=chapter, chapterName=field(detail,"name") }
    end)
    return partial({campaigns=campaigns}, "Loaded campaigns only. A chapter or account flag does not establish personal quest completion.")
end

-- Specialized lists can repeat a general POI. Keep its exact identity and
-- apply the same timer checks even when it occurs in several lists.
function A.RetailAreaLayers(zone, layer)
    local api,seen = C_AreaPoiInfo or {},{}
    local function collect(key,fn,kind,limit)
        layer(key,function()
            if not id(zone) or zone~=scalar(read(C_Map and C_Map.GetBestMapForUnit,"player")) then return end
            return rows(read(fn,zone),limit,function(poi)
                if not id(poi) or seen[poi] then return end
                local info = read(api.GetAreaPOIInfo,zone,poi)
                if field(info,"areaPoiID")~=poi then return end
                seen[poi] = true
                if field(info,"isLocked")~=false then return end
                local name = field(info,"name")
                local position = read(get,info,"position")
                if not position or type(name)~="string" or #name==0 or #name>260 then return end
                local x,y = position:GetXY()
                x,y = scalar(x),scalar(y)
                if type(x)~="number" or type(y)~="number" or x<0 or x>1 or y<0 or y>1 then return end
                local timed = read(api.IsAreaPOITimed,poi)
                if type(timed)~="boolean" then return end
                local expiry
                if timed then
                    local seconds = scalar(read(api.GetAreaPOISecondsLeft,poi))
                    if not id(seconds) then return end
                    expiry = time()+seconds
                end
                if kind=="Event" and (not expiry or field(info,"isCurrentEvent")~=true) then return end
                return {id="area:"..poi,mapId=zone,name=kind=="Landmark" and name or kind.." · "..name,
                    category="Landmark",areaKind=kind,areaExpiresAt=expiry,x=x,y=y,
                    source="Game area POI API",notes=field(info,"description")}
            end)
        end)
    end
    collect("events",api.GetEventsForMap,"Event",64)
    collect("delves",api.GetDelvesForMap,"Delve",64)
    collect("races",api.GetDragonridingRacesForMap,"Dragonriding race",64)
    collect("questHubs",api.GetQuestHubsForMap,"Quest hub",64)
    collect("landmarks",api.GetAreaPOIForMap,"Landmark",256)
end

-- The journal identifies the instance. Its entrance cannot identify a player floor.
function A.JournalEntrances(zone)
    if not id(zone) or zone~=scalar(read(C_Map and C_Map.GetBestMapForUnit,"player")) then return end
    local seen = {}
    return rows(read(C_EncounterJournal and C_EncounterJournal.GetDungeonEntrancesForMap,zone),64,function(info)
        local poi, journal, name = field(info,"areaPoiID"),field(info,"journalInstanceID"),field(info,"name")
        if not id(poi) or not id(journal) or seen[poi] or type(name)~="string" or #name==0 or #name>300 then return end
        local position = read(get,info,"position")
        if not position then return end
        local x,y = position:GetXY()
        x,y = scalar(x),scalar(y)
        if type(x)~="number" or type(y)~="number" or x<0 or x>1 or y<0 or y>1 then return end
        ---@cast poi number
        seen[poi] = true
        return {id="retail:area:"..poi,mapId=zone,name=name,category="Landmark",journalInstanceId=journal,
            x=x,y=y,source="Game Encounter Journal",notes="Observed entrance. Access and floor unknown."}
    end)
end

-- Map task coordinates belong to the separate map channel. These are only
-- public offers in the current zone, never entries in the active quest log.
local function worldTasks(zone, markers)
    local api = C_TaskQuest or {}
    local seen = {}
    return rows(read(api.GetQuestsOnMap, zone), 64, function(info)
        local quest = field(info,"questID")
        if not id(quest) or field(info,"mapID") ~= zone
            or read(C_QuestLog and C_QuestLog.IsWorldQuest,quest) ~= true then return end
        local seconds = scalar(read(api.GetQuestTimeLeftSeconds,quest))
        local title = scalar(read(api.GetQuestInfoByQuestID,quest))
        local expiry = id(seconds) and time()+seconds or nil
        if markers then
            local x,y = field(info,"x"),field(info,"y")
            if seen[quest] or not expiry or type(title)~="string" or #title==0 or #title>250
                or type(x)~="number" or type(y)~="number" or x<0 or x>1 or y<0 or y>1 then return end
            ---@cast quest number
            seen[quest] = true
            return {id="worldquest:"..quest, mapId=zone, name="World quest · "..title, category="Landmark",
                x=x, y=y, worldQuestExpiresAt=expiry, source="Game task quest map API",
                notes="Reported world quest area. Access, acceptance and completion unknown."}
        end
        return {questID=quest, name=title, inProgress=field(info,"inProgress"), expiresAt=expiry}
    end)
end

function A.WorldQuestMarkers(zone)
    if id(zone) and zone==scalar(read(C_Map and C_Map.GetBestMapForUnit, "player")) then
        return worldTasks(zone,true)
    end
end

A.collectors.worldQuests = function()
    local zone = scalar(read(C_Map and C_Map.GetBestMapForUnit, "player"))
    if not id(zone) then return nil, "unavailable", "Current zone unavailable." end
    local offers = worldTasks(zone,false)
    if not offers then return nil, "unavailable", "World quest data unavailable." end
    return {zoneId=zone,offers=offers},"partial","Loaded zone offers only. Verify phase, eligibility and expiry. No acceptance or completion implied."
end

A.collectors.renown = function()
    local api = C_MajorFactions or {}
    local factions = rows(read(api.GetMajorFactionIDs), 64, function(key)
        if not id(key) then return end
        local row = selectFields(read(api.GetMajorFactionData, key), {"factionID","name","expansionID","isUnlocked",
            "renownLevel","maxLevel","renownReputationEarned","renownLevelThreshold"})
        if row and row.factionID == key then
            row.isAccountWide = field(read(C_Reputation and C_Reputation.GetFactionDataByID,key), "isAccountWide")
            return row
        end
    end)
    return partial({factions=factions}, "Major faction observations. Unknown scope or omitted factions do not establish personal progress.")
end

A.collectors.currencies = function()
    local balances=A.VisibleCurrencies(160,function(info)
        return selectFields(info, {"currencyID","name","quantity","maxQuantity",
            "quantityEarnedThisWeek","maxWeeklyQuantity","isAccountWide","isAccountTransferable","useTotalEarnedForMaxQty","totalEarned"})
    end)
    return partial({balances=balances}, "Visible currencies only. Collapsed rows are unknown. Transferable balances are not pooled.")
end

local function boolean(fn,...)
    local value=read(fn,...)
    if type(value)=="boolean" then return value end
end
local function whole(value)
    if type(value)=="number" and value>=0 and value<=2147483647 and value%1==0 then return value end
end
local function instance()
    return select(8,GetInstanceInfo())
end

-- Read the current instance at the event itself. Never join a new match to an
-- earlier result by name, bracket, elapsed time or the last cached observation.
function A.RetailMatch(ending)
    local api=C_PvP or {}
    local active=boolean(api.IsMatchActive)
    if ending then
        if boolean(api.IsMatchComplete)~=true then return end
    elseif active~=true then return end
    local match={active=active,battleground=boolean(api.IsBattleground),
        ratedArena=boolean(api.IsRatedArena),ratedBattleground=boolean(api.IsRatedBattleground),
        soloRbg=boolean(api.IsRatedSoloRBG),soloShuffle=boolean(api.IsRatedSoloShuffle)}
    if not (match.battleground or match.ratedArena or match.ratedBattleground or match.soloRbg or match.soloShuffle) then return end
    if (match.ratedArena or match.soloShuffle) and (match.battleground or match.ratedBattleground or match.soloRbg) then return end
    local instanceId=read(instance)
    local bracket=read(api.GetActiveMatchBracket)
    local season=read(GetCurrentArenaSeason)
    if id(instanceId) then match.instanceId=instanceId end
    if id(bracket) then match.bracket=bracket end
    if id(season) then match.seasonId=season end
    if match.instanceId or match.bracket then return match end
end

-- Bracket names and indices from 12.1.7 Blizzard_FrameXMLBase/Constants.lua.
-- Use the current personal rating only. Historic and weekly bests are unrelated.
local modes={[1]="2v2",[2]="3v3",[4]="RatedBattleground",[7]="SoloShuffle",[9]="BattlegroundBlitz"}
local function ratings()
    local season=read(GetCurrentArenaSeason)
    if not id(season) then return end
    local list=rows(CONQUEST_BRACKET_INDEXES,8,function(bracket)
        if not id(bracket) or not modes[bracket] then return end
        local rating=whole(read(GetPersonalRatedInfo,bracket))
        if rating then return {seasonId=season,bracket=bracket,rating=rating,mode=modes[bracket]} end
    end)
    if list and next(list) then return list end
end

local function criterion(key,index)
    local _,_,rawDone,_,_,_,_,_,_,rawId=GetAchievementCriteriaInfo(key,index)
    local done,criterionId=scalar(rawDone),scalar(rawId)
    if id(criterionId) and type(done)=="boolean" then return {id=criterionId,completed=done} end
end
local function achievement(key)
    if not id(key) then return end
    local returned,_,_,rawCompleted,_,_,_,_,_,_,_,guild,rawPersonal=GetAchievementInfo(key)
    if scalar(returned)~=key or scalar(guild)~=false then return end
    local completed,personal=scalar(rawCompleted),scalar(rawPersonal)
    if type(completed)~="boolean" or personal==true and not completed then return end
    local row={id=key,completed=completed}
    if type(personal)=="boolean" then row.earnedByMe=personal end
    local count=whole(read(GetAchievementNumCriteria,key))
    if count then
        local criteria={}
        for i=1,math.min(count,6) do
            local item=read(criterion,key,i)
            if item then criteria[#criteria+1]=item end
        end
        if next(criteria) then row.criteria=criteria end
    end
    return row
end
local function trackedAchievements()
    local kind=Enum and Enum.ContentTrackingType and Enum.ContentTrackingType.Achievement
    if not kind then return end
    local tracking=C_ContentTracking or {}
    local list=rows(read(tracking.GetTrackedIDs,kind),6,achievement)
    if list and next(list) then return list end
end

-- Loaded crafter view only. Reagents describe the observed order, never the
-- full recipe, spendable inventory, a buyer identity or a guaranteed payout.
local function suppliedReagent(entry)
    local info=read(get,entry,"reagentInfo")
    local item=field(read(get,info,"reagent"),"itemID")
    local count=field(info,"quantity")
    if id(item) and id(count) then return {itemId=item,quantity=count,source=whole(field(entry,"source"))} end
end
local function craftingOrders()
    if not A.crafterOpen then return end
    local api=C_CraftingOrders or {}
    local list=rows(read(api.GetCrafterOrders),5,function(info)
        local kind=whole(field(info,"orderType"))
        local spell=field(info,"spellID")
        local expiry=field(info,"expirationTime")
        if not kind or not id(spell) or not id(expiry) or expiry<=time() then return end
        local row={orderType=kind,spellId=spell,expiresAt=expiry,minQuality=whole(field(info,"minQuality")),
            orderState=whole(field(info,"orderState"))}
        local reagents=rows(read(get,info,"reagents"),6,suppliedReagent)
        if reagents and next(reagents) then row.reagents=reagents end
        return row
    end)
    if list and next(list) then return list end
end
function A.RetailGameplay(data)
    local pvp=C_PvP or {}
    local pets=C_PetBattles or {}
    data.warModeActive=boolean(pvp.IsWarModeActive)
    data.petBattle=boolean(pets.IsInBattle)
    data.match=read(A.RetailMatch,false)
    data.ratings=read(ratings)
    data.achievements=read(trackedAchievements)
    data.orders=read(craftingOrders)
end
function A.RetailActivities()
    local season, perks = C_SeasonInfo or {}, C_PerksActivities or {}
    local data = { displaySeasonID=scalar(read(season.GetCurrentDisplaySeasonID)),
        expansionID=scalar(read(season.GetCurrentDisplaySeasonExpansion)) }
    local info = read(perks.GetPerksActivitiesInfo)
    local log = selectFields(info, {"activePerksMonth","displayMonthName"})
    if log then
        local seconds = field(info,"secondsRemaining")
        if id(seconds) then log.expiresAt=time()+seconds end
        log.objectives = rows(read(get,info,"activities"), 128, function(activity)
            if field(activity,"tracked") ~= true and field(activity,"inProgress") ~= true then return end
            local key = field(activity,"ID")
            if not id(key) then return end
            return selectFields(activity, {"ID","activityName","tracked","inProgress","completed","thresholdContributionAmount"})
        end)
        log.thresholds = rows(read(get,info,"thresholds"), 12, function(threshold)
            return selectFields(threshold, {"thresholdOrderIndex","requiredContributionAmount","pendingReward","currencyAwardAmount"})
        end)
        log.scope = "Loaded tracked or in-progress Traveler's Log entries. No personal completion or reward claim implied."
        data.travelersLog = log
    end
    if next(data) then return data end
    return nil
end

A.collectors.weeklyRewards = function()
    local api = C_WeeklyRewards or {}
    local slots = rows(read(api.GetActivities), 32, function(info)
        local row = selectFields(info, {"type","index","threshold","progress","id","activityTierID","level"})
        if row and row.type ~= nil and row.index ~= nil then return row end
    end)
    return partial({slots=slots, hasAvailableRewards=scalar(read(api.HasAvailableRewards)),
        currentRewardPeriod=scalar(read(api.AreRewardsForCurrentRewardPeriod))},
        "Loaded Great Vault progress only. Thresholds do not establish a claimed reward.")
end

A.collectors.mythicPlus = function()
    local api = C_MythicPlus or {}
    local history = rows(read(api.GetRunHistory, false, false, true), 32, function(info)
        if field(info,"thisWeek") == true and field(info,"completed") == true then
            return selectFields(info, {"mapChallengeModeID","level","season","runScore","durationSec","completed","thisWeek"})
        end
    end)
    local result = { season=scalar(read(api.GetCurrentSeason)), completedThisWeek=history,
        dungeonScore=scalar(read(C_ChallengeMode and C_ChallengeMode.GetOverallDungeonScore)) }
    local map = scalar(read(api.GetOwnedKeystoneChallengeMapID))
    local level = scalar(read(api.GetOwnedKeystoneLevel))
    if id(map) and id(level) then result.keystone={challengeMapID=map, level=level} end
    return partial(result, "Loaded Mythic+ observations only. Missing runs or keystone details are unknown.")
end

A.collectors.delves = function()
    local api = C_DelvesUI or {}
    local tier = selectFields(read(api.GetActiveDelveTier), {"tier","suggestedILvl","difficultyID"})
    if not tier or not id(tier.tier) then tier = nil end
    return partial({season=scalar(read(api.GetCurrentDelvesSeasonNumber)), activeTier=tier,
        minimumLevel=scalar(read(api.GetDelvesMinRequiredLevel)), factionID=scalar(read(api.GetDelvesFactionForSeason))},
        "Loaded Delve data. An active tier does not prove a clear or access to other tiers.")
end

function A.RetailRecipe(row, recipe)
    row.skillLineAbilityID = field(recipe,"skillLineAbilityID")
    row.firstCraft = field(recipe,"firstCraft")
    row.maxQuality = field(recipe,"maxQuality")
end

A.collectors.professionSpecializations = function()
    local api, specs = C_TradeSkillUI or {}, C_ProfSpecs or {}
    for _, name in ipairs({"IsTradeSkillLinked","IsTradeSkillGuild","IsTradeSkillGuildMember","IsNPCCrafting"}) do
        if api[name] and read(api[name]) ~= false then return nil, "unavailable", "Personal profession data not confirmed." end
    end
    local function describe(info, key)
        local skill = selectFields(info, {"professionID","professionName",
            "parentProfessionID","parentProfessionName","expansionName","skillLevel","maxSkillLevel","skillModifier"})
        if not skill or skill.professionID ~= key or not id(skill.skillLevel) then return end
        local config = scalar(read(specs.GetConfigIDForSkillLine,key))
        if id(config) then
            skill.knowledge = selectFields(read(specs.GetCurrencyInfoForSkillLine,key), {"numAvailable","currencyName"})
            skill.tabs = rows(read(specs.GetSpecTabIDsForSkillLine,key), 12, function(tab)
                if id(tab) then return {treeID=tab, name=field(read(specs.GetTabInfo,tab),"name"),
                    state=scalar(read(specs.GetStateForTab,tab,config))} end
            end)
        end
        return skill
    end
    local professions = rows(read(api.GetAllProfessionTradeSkillLines), 64, function(key)
        if id(key) then return describe(read(api.GetProfessionInfoBySkillLineID,key), key) end
    end)
    local expansions
    if A.tradeSkillOpen then
        local parent = field(read(api.GetBaseProfessionInfo), "professionID")
        if id(parent) then
            expansions = rows(read(api.GetChildProfessionInfos), 32, function(info)
                local key = field(info,"professionID")
                if id(key) and field(info,"parentProfessionID") == parent then return describe(info, key) end
            end)
        end
    end
    return partial({professions=professions, visibleExpansions=expansions}, "Positive skill ranks only. Visible expansion ranks may overlap the skill list. Never add ranks or knowledge across rows.")
end

A.collectors.itemUpgrade = function()
    local kind = Enum and Enum.PlayerInteractionType and Enum.PlayerInteractionType.ItemUpgrade
    local manager = C_PlayerInteractionManager or {}
    if not kind or read(manager.IsInteractingWithNpcOfType, kind) ~= true then
        return nil, "unavailable", "No visible item upgrade interaction."
    end
    local api = C_ItemUpgrade or {}
    local info = read(api.GetItemUpgradeItemInfo)
    local item = selectFields(info, {"name","itemUpgradeable","currUpgrade","maxUpgrade","minItemLevel","maxItemLevel","customUpgradeString"})
    if item then
        item.link = scalar(read(api.GetItemHyperlink))
        item.levels = rows(read(get,info,"upgradeLevelInfos"), 20, function(level)
            local row = selectFields(level, {"upgradeLevel","itemLevelIncrement","moneyCost"})
            if not row then return end
            row.currencyCosts = rows(read(get,level,"currencyCostsToUpgrade"), 8, function(cost)
                return selectFields(cost, {"currencyID","cost"})
            end)
            return row
        end)
    end
    return partial({item=item}, "Selected item in the open upgrade window. Costs are partial and do not establish affordability.")
end

-- These notifications invalidate only their observations. They never enter the gameplay journal.
A.retailEvents = {
    CRAFTINGORDERS_SHOW_CRAFTER={"activities"},CRAFTINGORDERS_HIDE_CRAFTER={"activities"},
    CRAFTINGORDERS_UPDATE_ORDER_COUNT={"activities"},PVP_MATCH_ACTIVE={"activities"},
    PVP_MATCH_INACTIVE={"activities"},PVP_RATED_STATS_UPDATE={"activities"},WAR_MODE_STATUS_UPDATE={"activities"},
    PLAYER_CAN_GLIDE_CHANGED={"travel"},
    PERKS_ACTIVITIES_UPDATED={"activities"}, PERKS_ACTIVITIES_TRACKED_UPDATED={"activities"},
    PERKS_ACTIVITIES_TRACKED_LIST_CHANGED={"activities"}, PERKS_ACTIVITY_COMPLETED={"activities"},
    CURRENCY_DISPLAY_UPDATE={"currencies"}, MAJOR_FACTION_RENOWN_LEVEL_CHANGED={"renown"},
    MAJOR_FACTION_UNLOCKED={"renown"}, WEEKLY_REWARDS_UPDATE={"weeklyRewards"},
    MYTHIC_PLUS_NEW_WEEKLY_RECORD={"mythicPlus"}, ACTIVE_DELVE_DATA_UPDATE={"delves"},
    SKILL_LINE_SPECS_RANKS_CHANGED={"professionSpecializations"}, SKILL_LINE_SPECS_UNLOCKED={"professionSpecializations"},
    ITEM_UPGRADE_MASTER_SET_ITEM={"itemUpgrade"}, ITEM_UPGRADE_MASTER_UPDATE={"itemUpgrade"},
    PLAYER_INTERACTION_MANAGER_FRAME_HIDE={"itemUpgrade"}, TASK_PROGRESS_UPDATE={"worldQuests"},
    CHALLENGE_MODE_COMPLETED={"mythicPlus","weeklyRewards"}
}
