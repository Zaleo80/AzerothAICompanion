local _, A = ...
local function api(value, name)
    if type(value) ~= "function" then error("Unavailable API: " .. name) end
    return value
end

A.collectors.professions = function()
    local skills = C_SkillInfo or {}
    local count = api(skills.GetNumSkillLines, "C_SkillInfo.GetNumSkillLines")()
    local observed = {}
    for index = 1, count do
        local info = api(skills.GetSkillLineInfo, "C_SkillInfo.GetSkillLineInfo")(index)
        if info and not info.isHeader then
            observed[#observed + 1] = { skillId = info.skillID, name = info.name, rank = info.rank,
                maximumRank = info.maxRank, categoryId = info.skillLineCategoryID,
                parentSkillLineId = info.parentSkillLineID }
        end
    end
    return { observedSkillLines = observed,
        coverage = "Visible skill rows, including profession and other skills; collapsed categories may be omitted. Recipes are not collected." },
        "partial", "Observed skill ranks only; collapsed rows and learned recipes may be unavailable."
end

A.collectors.reputation = function()
    local reputation = C_Reputation or {}
    local count = api(reputation.GetNumFactions, "C_Reputation.GetNumFactions")()
    local factions = {}
    for index = 1, count do
        local info = api(reputation.GetFactionDataByIndex, "C_Reputation.GetFactionDataByIndex")(index)
        if info and (not info.isHeader or info.isHeaderWithRep) then
            factions[#factions + 1] = { factionId = info.factionID, name = info.name, standing = info.reaction,
                reputation = info.currentStanding, currentThreshold = info.currentReactionThreshold,
                nextThreshold = info.nextReactionThreshold,
                isAccountWide = A.RetailField and A.RetailField(info, "isAccountWide") }
        end
    end
    return { observedFactions = factions, coverage = "Visible faction rows; collapsed categories may be omitted." },
        "partial", "Visible reputation rows only; omitted factions are unknown, not confirmed absent."
end

-- Spell descriptions may reflect the current rank. Keep them separate from rank costs.
local function traitText(read, id, limit)
    if type(read) ~= "function" or (issecretvalue and issecretvalue(id)) or type(id) ~= "number" then return nil end
    local ok, value = pcall(read, id)
    if not ok or (issecretvalue and issecretvalue(value)) or type(value) ~= "string" then return nil end
    if #value > 0 and #value <= limit then return value end
end

local function observeTraits(configId, treeIds)
    local traits = C_Traits or {}
    if not configId then error("An active trait configuration is unavailable on this client.") end
    local config = api(traits.GetConfigInfo, "C_Traits.GetConfigInfo")(configId)
    if not config then error("Trait configuration information is not loaded.") end
    local nodes = {}
    local choices = {}
    local currencies = {}
    local observedTrees = treeIds or config.treeIDs
    if not observedTrees or #observedTrees == 0 or #observedTrees > 16 then error("Trait trees unavailable or excessive.") end
    for _, treeId in ipairs(observedTrees) do
        local ids = api(traits.GetTreeNodes, "C_Traits.GetTreeNodes")(treeId)
        if not ids then error("Trait tree information is not loaded.") end
        if #ids > 1024 then error("Trait tree exceeds observation bounds.") end
        for _, nodeId in ipairs(ids) do
            local node = api(traits.GetNodeInfo, "C_Traits.GetNodeInfo")(configId, nodeId)
            if node and node.ranksPurchased > 0 then
                local active = node.activeEntry
                local entry = active and traits.GetEntryInfo and traits.GetEntryInfo(configId, active.entryID)
                local definition = entry and entry.definitionID and traits.GetDefinitionInfo and traits.GetDefinitionInfo(entry.definitionID)
                nodes[#nodes + 1] = { nodeId = nodeId, treeId = treeId, ranksPurchased = node.ranksPurchased,
                    currentRank = node.currentRank, activeEntry = active, maximumRanks = node.maxRanks,
                    spellId = definition and definition.spellID, nameOverride = definition and definition.overrideName }
            end
            if node and node.isVisible and node.isAvailable and node.currentRank < node.maxRanks then
                if #(node.entryIDs or {}) > 64 then error("Trait entries exceed observation bounds.") end
                for _, entryId in ipairs(node.entryIDs or {}) do
                    if #choices >= 64 then break end
                    if traits.CanPurchaseRank and traits.CanPurchaseRank(configId, nodeId, entryId) then
                        local entry = api(traits.GetEntryInfo, "C_Traits.GetEntryInfo")(configId, entryId)
                        local definition = entry and entry.definitionID and traits.GetDefinitionInfo(entry.definitionID)
                        choices[#choices + 1] = { nodeId = nodeId, treeId = treeId, entryId = entryId,
                            currentRank = node.currentRank, maximumRanks = node.maxRanks,
                            spellId = definition and definition.spellID, nameOverride = definition and definition.overrideName,
                            spellName = traitText(C_Spell and C_Spell.GetSpellName, definition and definition.spellID, 128),
                            spellDescription = traitText(C_Spell and C_Spell.GetSpellDescription, definition and definition.spellID, 384),
                            costs = traits.GetNodeCost and traits.GetNodeCost(configId, nodeId),
                            canPurchase = true }
                    end
                end
            end
        end
        if traits.GetTreeCurrencyInfo then
            currencies[#currencies + 1] = { treeId = treeId, currencies = traits.GetTreeCurrencyInfo(configId, treeId, true) }
        end
    end
    return { configId = configId, name = config.name, allocatedNodes = nodes, purchasableEntries = choices,
        treeCurrencies = currencies, hasStagedChanges = traits.ConfigHasStagedChanges and traits.ConfigHasStagedChanges(configId),
        coverage = "Currencies exclude staged changes; node ranks and up to 64 purchasable entries may include staged UI changes. Omitted choices are unknown. No points are spent by the addon." }
end

A.collectors.talents = function()
    local talents = C_ClassTalents or {}
    local configId = talents.GetActiveConfigID and talents.GetActiveConfigID()
    local specialization = C_SpecializationInfo or {}
    local inspected,index=pcall(function()
        return specialization.GetActiveSpecGroup and specialization.GetActiveSpecGroup()
    end)
    local group
    if inspected and not (issecretvalue and issecretvalue(index)) and type(index)=="number"
        and index>0 and index%1==0 and index<=2147483647 then group=index end
    if not configId and group and specialization.GetCombatConfigIDForSpecGroup then
        configId = specialization.GetCombatConfigIDForSpecGroup(group)
    end
    local data=observeTraits(configId)
    local ok,client=pcall(A.collectors.client)
    if ok and client and client.flavor=="Forever" then data.activeSpecGroup=group end
    return data,
        "partial", "Observed trait configuration only; unsupported talent systems remain unavailable."
end

local function legacyChallenges(currencyId)
    local categories = api(GetCategoryList, "GetCategoryList")()
    if not categories or #categories > 128 then error("Challenge categories unavailable or excessive.") end
    local challenges, seen, scanned = {}, {}, 0
    local function observe(id, categoryId)
        while id and not seen[id] do
            seen[id] = true; scanned = scanned + 1
            if scanned > 512 then error("Challenge list exceeds observation bounds.") end
            local reward = api(C_Traits.GetTraitCurrencyForAchievement, "C_Traits.GetTraitCurrencyForAchievement")(currencyId, id)
            if reward and reward > 0 then
                local observedId, name, _, completed, _, _, _, description, _, _, _, _, earnedByMe = GetAchievementInfo(id)
                local criteria = {}
                local count = api(GetAchievementNumCriteria, "GetAchievementNumCriteria")(id)
                if not count or count > 32 then error("Challenge criteria unavailable or excessive.") end
                for index = 1, count do
                    local text, kind, done, quantity, required, _, _, assetId =
                        api(GetAchievementCriteriaInfo, "GetAchievementCriteriaInfo")(id, index)
                    criteria[#criteria + 1] = { text = text, kind = kind, completed = done,
                        quantity = quantity, requiredQuantity = required, assetId = assetId }
                end
                challenges[#challenges + 1] = { id = observedId, categoryId = categoryId, name = name,
                    description = description, completed = completed, earnedByMe = earnedByMe,
                    rewardPoints = reward, criteria = criteria }
            end
            id = GetNextAchievement and GetNextAchievement(id)
        end
    end
    for _, categoryId in ipairs(categories) do
        local count = api(GetCategoryNumAchievements, "GetCategoryNumAchievements")(categoryId)
        if not count or count > 512 then error("Challenge count unavailable or excessive.") end
        for index = 1, count do observe(api(GetAchievementInfo, "GetAchievementInfo")(categoryId, index), categoryId) end
    end
    return challenges
end

A.collectors.legacy = function()
    local constants = Constants and Constants.LegacyConsts
    if not constants then error("Legacy constants are unavailable on this client.") end
    local trees = {}
    for _, key in ipairs({ "LEGACY_TREE_PROFESSIONS_ID", "LEGACY_TREE_ADVENTURE_ID", "LEGACY_TREE_PROGRESSION_ID" }) do
        local treeId = constants[key]
        local ok, data = pcall(function()
            local configId = api(C_Traits and C_Traits.GetConfigIDByTreeID, "C_Traits.GetConfigIDByTreeID")(treeId)
            return observeTraits(configId, {treeId})
        end)
        trees[#trees + 1] = { treeId = treeId, status = ok and "partial" or "unavailable", data = ok and data or nil }
    end
    local ok, challenges = pcall(legacyChallenges, constants.LEGACY_POINTS_TRAIT_CURRENCY_ID)
    return { trees = trees, challenges = ok and challenges or nil,
        challengesStatus = ok and "partial" or "unavailable",
        coverage = "Observed Legacy trees and positive point-reward challenges only; omitted challenges and account/ruleset eligibility remain unknown." },
        "partial", "Account completion differs from this character's completion; verify reward eligibility before recommending a point."
end
