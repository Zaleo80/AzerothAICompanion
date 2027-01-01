local _, A = ...
local function required(fn, name)
    if type(fn) ~= "function" then error("Unavailable API: "..name) end
    return fn
end
local function cached(name, collect)
    A.state.contextCache=A.state.contextCache or {}
    if collect then
        local data=collect()
        if A.collectors.client then
            local ok, client=pcall(A.collectors.client)
            if ok then data.observedClient=client end
        end
        A.Json.encode(data) -- Never retain restricted values.
        A.state.contextCache[name]={data=data,observedAt=time()}
        return data,"partial","Only observed public data is included."
    end
    local previous=A.state.contextCache[name]
    if previous then return previous.data,"stale","Last observed while the relevant window was open.",previous.observedAt end
    return nil,"unavailable","Open the relevant window manually to observe this context."
end

A.collectors.bank=function()
    return cached("bank",A.bankOpen and function()
        local api=C_Container or {}
        local slots=required(api.GetContainerNumSlots,"C_Container.GetContainerNumSlots")
        local item=required(api.GetContainerItemInfo,"C_Container.GetContainerItemInfo")
        local bags={BANK_CONTAINER or -1}
        if C_Bank and C_Bank.FetchPurchasedBankTabData and Enum and Enum.BankType then
            if C_Bank.CanViewBank and not C_Bank.CanViewBank(Enum.BankType.Character) then error("Character bank not viewable") end
            local tabs=C_Bank.FetchPurchasedBankTabData(Enum.BankType.Character)
            if not tabs then error("Character bank tabs not loaded") end
            bags={}
            for _,tab in ipairs(tabs) do bags[#bags+1]=tab.ID end
        else
            -- Legacy character-bank constants, never account/reagent banks.
            for index=1,(NUM_BANKBAGSLOTS or 0) do bags[#bags+1]=(NUM_BAG_SLOTS or 4)+index end
        end
        local contents={}
        for _,bag in ipairs(bags) do
            for slot=1,slots(bag) do
                local info=item(bag,slot)
                if info then contents[#contents+1]={bag=bag,slot=slot,itemId=info.itemID,
                    link=info.hyperlink,stackCount=info.stackCount} end
            end
        end
        return {contents=contents,coverage="Observed character bank only; account/reagent banks are unknown."}
    end or nil)
end

A.collectors.companions=function()
    local ids=C_PetJournal.GetOwnedPetIDs()
    local known,seen={},{}
    for index=1,math.min(512,#ids) do
        local info=C_PetJournal.GetPetInfoTableByPetID(ids[index])
        if info then
            local species=info.speciesID
            A.Json.encode(species)
            if type(species)=="number" and species>0 and not seen[species] then
                known[#known+1]={id=species,name=info.name}
                seen[species]=true
            end
        end
    end
    return {known=known},"partial","Observed journal species only. No personal acquisition or summon eligibility claim."
end

A.collectors.titles=function()
    local count=GetNumTitles()
    A.Json.encode(count)
    local known={}
    for id=1,math.min(2048,count) do
        local learned=IsTitleKnown(id)
        A.Json.encode(learned)
        if learned==true then known[#known+1]={id=id,name=GetTitleName(id)} end
    end
    return {known=known},"partial","Positive visible title unlocks only."
end

A.collectors.spells=function()
    local api=C_SpellBook or {}
    local rows={}
    local count=required(api.GetNumSpellBookSkillLines,"C_SpellBook.GetNumSpellBookSkillLines")()
    local bank=Enum and Enum.SpellBookSpellBank and Enum.SpellBookSpellBank.Player
    local spellType=Enum and Enum.SpellBookItemType and Enum.SpellBookItemType.Spell
    if not bank or not spellType then error("Spell book enums unavailable") end
    for line=1,count do
        local info=required(api.GetSpellBookSkillLineInfo,"C_SpellBook.GetSpellBookSkillLineInfo")(line)
        if info and not info.offSpecID and not info.shouldHide then
            for index=info.itemIndexOffset+1,info.itemIndexOffset+info.numSpellBookItems do
                local spell=required(api.GetSpellBookItemInfo,"C_SpellBook.GetSpellBookItemInfo")(index,bank)
                if spell and spell.itemType==spellType and not spell.isOffSpec then
                    rows[#rows+1]={spellId=spell.spellID,name=spell.name,rank=spell.subName,passive=spell.isPassive}
                end
            end
        end
    end
    return {known=rows,coverage="Visible learned player spell-book entries; flyouts and hidden ranks may be omitted."},"partial"
end

-- The visible recipe list can still belong to the previous book while changing professions.
-- Use a recipe's own skill line when available. Preserve the existing positive observation
-- boundary on clients without these optional fields.
local function recipeField(row, key)
    if issecretvalue and issecretvalue(row) then return nil end
    if type(row) ~= "table" then return nil end
    local ok, value = pcall(function() return row[key] end)
    if not ok or (issecretvalue and issecretvalue(value)) then return nil end
    if type(value) == "boolean" or (type(value) == "number" and value > 0 and value < 2147483648) then return value end
    return nil
end

local function recipeOwner(api, id)
    if type(api.GetProfessionInfoByRecipeID) ~= "function" then return nil, nil end
    local ok, owner = pcall(api.GetProfessionInfoByRecipeID, id)
    if not ok then return nil, nil end
    local skill = recipeField(owner, "professionID")
    local parent = recipeField(owner, "parentProfessionID")
    if type(skill) == "number" then return skill, type(parent) == "number" and parent or nil end
    return nil, nil
end

A.collectors.recipes=function()
    return cached("recipes",A.tradeSkillOpen and function()
        local api=C_TradeSkillUI or {}
        if api.GetFilteredRecipeIDs and api.GetRecipeInfo and api.GetBaseProfessionInfo then
            -- Linked, guild and NPC lists are not this character's learned recipes.
            for _,name in ipairs({"IsTradeSkillLinked","IsTradeSkillGuild","IsTradeSkillGuildMember","IsNPCCrafting"}) do
                if api[name] and api[name]() then error("Recipe list is not the player's own profession") end
            end
            local info=api.GetBaseProfessionInfo()
            if not info or not info.professionID then error("Profession data not yet loaded") end
            local previous=A.state.contextCache.recipes
            -- Never promote retained schematics from a different client to the current build.
            if previous and previous.data.observedClient then
                local old=previous.data.observedClient
                local current=A.collectors.client()
                if old.flavor~=current.flavor or old.version~=current.version or old.build~=current.build then previous=nil end
            end
            local professions=previous and A.Copy(previous.data.professions) or A.Object()
            local key=tostring(info.professionID)
            local known=professions[key] and A.Copy(professions[key].knownById) or A.Object()
            for _,id in ipairs(api.GetFilteredRecipeIDs() or {}) do
                local recipe=api.GetRecipeInfo(id)
                local skill, parent
                if recipe and recipe.learned then skill, parent = recipeOwner(api, id) end
                if recipe and recipe.learned and (not skill or skill == info.professionID or parent == info.professionID) then
                    local row={recipeId=id,observedAt=time(),name=recipe.name,difficulty=recipe.relativeDifficulty,
                        professionID=skill,parentProfessionID=parent}
                    local skillUp = recipeField(recipe, "canSkillUp")
                    if type(skillUp) == "boolean" then row.canSkillUp=skillUp end
                    if A.RetailRecipe then A.RetailRecipe(row,recipe) end
                    if api.GetRecipeSchematic then
                        local schematic=api.GetRecipeSchematic(id,false)
                        if schematic then
                            row.outputItemId=schematic.outputItemID; row.outputQuantity=schematic.quantityMax
                            row.minimumOutput=schematic.quantityMin
                            row.reagents={}
                            for _,slot in ipairs(schematic.reagentSlotSchematics or {}) do
                                local reagents={}
                                for _,reagent in ipairs(slot.reagents or {}) do
                                    reagents[#reagents+1]={itemID=reagent.itemID,currencyID=reagent.currencyID}
                                end
                                row.reagents[#row.reagents+1]={quantityRequired=slot.quantityRequired,reagents=reagents,
                                    required=slot.required,variableQuantities=slot.variableQuantities}
                            end
                        end
                    end
                    known[tostring(id)]=row
                end
            end
            -- Merge positive observations; a filter never deletes previously learned recipes.
            professions[key]={name=info.professionName,professionId=info.professionID,rank=info.skillLevel,
                maximumRank=info.maxSkillLevel,knownById=known,observedAt=time()}
            return {professions=professions,coverage="Positive learned observations merged from visible recipe lists; omitted recipes are unknown."}
        end
        local count=required(GetNumTradeSkills,"GetNumTradeSkills")()
        local rows={}
        for index=1,count do
            local name,kind,available=required(GetTradeSkillInfo,"GetTradeSkillInfo")(index)
            if kind and kind~="header" then
                local reagents={}
                if GetTradeSkillNumReagents and GetTradeSkillReagentInfo then
                    for reagent=1,GetTradeSkillNumReagents(index) do
                        local label,_,needed,owned=GetTradeSkillReagentInfo(index,reagent)
                        reagents[#reagents+1]={name=label,needed=needed,carried=owned,
                            link=GetTradeSkillReagentItemLink and GetTradeSkillReagentItemLink(index,reagent)}
                    end
                end
                rows[#rows+1]={name=name,difficulty=kind,craftable=available,reagents=reagents,
                    link=GetTradeSkillRecipeLink and GetTradeSkillRecipeLink(index)}
            end
        end
        local name,rank,maximum
        if GetTradeSkillLine then name,rank,maximum=GetTradeSkillLine() end
        local key=name or "Observed profession"
        local previous=A.state.contextCache.recipes
        local professions=previous and A.Copy(previous.data.professions) or A.Object()
        professions[key]={name=name,rank=rank,maximumRank=maximum,known=rows,observedAt=time()}
        return {professions=professions,coverage="Visible recipes only; filters/collapsed categories may omit recipes. Never infer unlearned from absence."}
    end or nil)
end

A.collectors.party=function()
    local grouped=required(IsInGroup,"IsInGroup")()
    local raid=IsInRaid and IsInRaid() or false
    local members={}
    local count=required(GetNumGroupMembers,"GetNumGroupMembers")()
    for index=1,math.min(count,40) do
        local unit=raid and ("raid"..index) or (index==count and "player" or "party"..index)
        if UnitExists and UnitExists(unit) then
            local class,token=UnitClass(unit)
            members[#members+1]={class=class,classToken=token,level=UnitLevel(unit),
                role=UnitGroupRolesAssigned and UnitGroupRolesAssigned(unit)}
        end
    end
    return {grouped=grouped,raid=raid,memberCount=count,members=members,
        coverage="Observed roster classes/levels/roles only; unknown roles and readiness remain unknown."},"partial"
end

A.collectors.progression=function()
    local name,kind,difficulty,difficultyName,maximum,_,_,instanceId=required(GetInstanceInfo,"GetInstanceInfo")()
    return {currentInstance={name=name,kind=kind,difficulty=difficulty,difficultyName=difficultyName,
        maximumPlayers=maximum,instanceId=instanceId},
        coverage="Current instance only. Attunements, dungeon access and unobserved prerequisites remain unknown."},"partial"
end

-- These collectors only read windows and results opened/requested by the player.
local function publicRead(fn, ...)
    if type(fn) ~= "function" then return nil end
    local ok, value = pcall(function(...)
        local result = fn(...)
        A.Json.encode(result)
        return result
    end, ...)
    if ok then return value end
end
-- Only project selected scalar fields. Neither a link, a private name nor an opaque
-- object may enter activities. Missing/filtered data cannot prove a negative.
local function safe(fn,...)
    if type(fn) ~= "function" then return nil end
    local ok,value = pcall(fn,...)
    if ok and not (issecretvalue and issecretvalue(value)) then return value end
    return nil
end
local function cell(row,key) return row[key] end
local function number(value,minimum)
    if issecretvalue and issecretvalue(value) then return nil end
    if type(value)=="number" and value%1==0 and value>=(minimum or 1) and value<=2147483647 then return value end
end
local function flag(fn,...)
    local value=safe(fn,...)
    if type(value)=="boolean" then return value end
end
local function equippedAppearance(slot)
    local api=C_TransmogCollection or {}
    local link=safe(GetInventoryItemLink,"player",slot)
    if type(link)~="string" or not api.GetItemInfo then return end
    local rawVisual,rawSource=api.GetItemInfo(link)
    local source,visual=number(rawSource),number(rawVisual)
    if not source or not visual then return end
    local info=safe(api.GetSourceInfo,source)
    if number(safe(cell,info,"sourceID"))==source and number(safe(cell,info,"visualID"))==visual
        and flag(cell,info,"isCollected")==true then
        return {sourceId=source,visualId=visual,collected=true}
    end
end
local function appearanceRows()
    local rows,seen={},{}
    for slot=1,19 do
        local row=safe(equippedAppearance,slot)
        if row and not seen[row.sourceId] then
            rows[#rows+1]=row
            seen[row.sourceId]=true
        end
    end
    if next(rows) then return rows end
end
local function toyRows()
    local api=C_ToyBox or {}
    local count=number(safe(api.GetNumFilteredToys))
    if not count then return end
    local rows,seen={},{}
    for index=1,math.min(24,count) do
        local key=number(safe(api.GetToyFromIndex,index))
        if key and not seen[key] and flag(PlayerHasToy,key)==true then
            rows[#rows+1]={itemId=key,owned=true}
            seen[key]=true
        end
    end
    if next(rows) then return rows end
end

-- Read only visible, discovered currency rows. A merchant cost or an item ID
-- cannot supply a balance. Use the same ID and visibility checks for both adapters.
function A.VisibleCurrencies(limit,project)
    local api=C_CurrencyInfo or {}
    local count=number(safe(api.GetCurrencyListSize),0)
    if not count then return end
    local balances,seen={},{}
    for index=1,math.min(count,limit) do
        local info=safe(api.GetCurrencyListInfo,index)
        local key=number(safe(cell,info,"currencyID"))
        if key and not seen[key] and flag(cell,info,"isHeader")==false and flag(cell,info,"discovered")==true then
            local row=safe(project,info,key)
            if row then balances[#balances+1]=row; seen[key]=true end
        end
    end
    return balances
end

local function gameplay()
    local client=publicRead(A.collectors.client)
    if not client or not tonumber(client.build) or not number(tonumber(client.build)) then return end
    if client.flavor=="Forever" and client.version~="1.60.1" then return end
    local pvp=C_PvP or {}
    local data={inGuild=flag(IsInGuild),pvpFlagged=flag(UnitIsPVP,"player"),regionId=number(safe(GetCurrentRegion)),
        appearances=safe(appearanceRows),toys=safe(toyRows)}
    local zone=safe(pvp.GetZonePVPInfo)
    if type(zone)=="string" and #zone<=32 and zone:match("^[%a]+$") then data.zonePvpType=zone end
    if client.flavor=="Retail" then
        if A.RetailGameplay then pcall(A.RetailGameplay,data) end
    else
        local currencies=A.VisibleCurrencies(32,function(info,key)
            local amount=number(safe(cell,info,"quantity"),0)
            if amount then return {currencyId=key,quantity=amount} end
        end)
        if currencies and next(currencies) then data.currencies=currencies end
    end
    local key=client.flavor.."/"..client.version.."/"..client.build
    if A.duelTimes and A.duelTimes.clientKey==key then
        data.duelRequestedAt=A.duelTimes.duelRequestedAt
        data.duelFinishedAt=A.duelTimes.duelFinishedAt
    end
    if not next(data) then return end
    data.clientKey=key
    data.observedAt=time()
    return data
end
-- Read already loaded information only. No requests to refresh the instance list.
A.collectors.activities=function()
    local calendar=C_DateAndTime or {}
    local data={honor=publicRead(UnitHonor,"player"),honorLevel=publicRead(UnitHonorLevel,"player"),
        honorMax=publicRead(UnitHonorMax,"player"),dailySeconds=publicRead(calendar.GetSecondsUntilDailyReset),
        weeklySeconds=publicRead(calendar.GetSecondsUntilWeeklyReset)}
    local count=publicRead(GetNumSavedInstances)
    if type(count)=="number" and count>=0 then
        data.locks={}
        for i=1,math.min(64,count) do
            local ok,row=pcall(function()
                local name,_,reset,difficulty,locked,extended,_,raid=GetSavedInstanceInfo(i)
                local value={name=name,resetSeconds=reset,difficulty=difficulty,locked=locked,extended=extended,raid=raid}
                A.Json.encode(value)
                if locked==true and type(reset)=="number" and reset>0 then return value end
            end)
            if ok and row then data.locks[#data.locks+1]=row end
        end
    end
    data.retail=publicRead(A.RetailActivities)
    data.gameplay=publicRead(gameplay)
    if not next(data) then return nil,"unavailable","Activity information unavailable." end
    return data,"partial","Partial loaded observations only. Missing rows cannot establish availability. Reset clocks require separate activity applicability.",
        data.gameplay and data.gameplay.observedAt
end

local function source()
    local version, build, _, interface
    if GetBuildInfo then version, build, _, interface = GetBuildInfo() end
    return { npcName=publicRead(GetUnitName,"npc"), npcGuid=publicRead(UnitGUID,"npc"),
        zone=publicRead(GetZoneText), mapId=publicRead(C_Map and C_Map.GetBestMapForUnit,"player"),
        realm=publicRead(GetRealmName), version=version, build=build, interface=interface }
end
local function boundedCount(fn, limit, ...)
    local count=required(fn,"Window row count")(...)
    A.Json.encode(count)
    if type(count)~="number" or count<0 or count%1~=0 or count>100000 then error("Invalid window row count") end
    return count, math.min(count,limit)
end

A.collectors.trainer=function()
    return cached("trainer",A.trainerOpen and function()
        local count, limit=boundedCount(GetNumTrainerServices,256)
        local kind=publicRead(C_Trainer and C_Trainer.GetTrainerType)
        local pet=Enum and Enum.TrainerType and Enum.TrainerType.Pet
        local rows, skipped={},0
        for index=1,limit do
            local ok, row=pcall(function()
                local name, serviceType, _, level, subText, category=required(GetTrainerServiceInfo,"GetTrainerServiceInfo")(index)
                local value={name=name,serviceType=serviceType,requiredLevel=level,subText=subText,category=category,
                    costAmount=publicRead(GetTrainerServiceCost,index)}
                A.Json.encode(value)
                if not value.name then error("Trainer service not loaded") end
                if kind~=nil and pet~=nil then
                    value.costUnit=kind==pet and "petTrainingPoints" or "copper"
                    if kind~=pet then value.costCopper=value.costAmount end
                end
                if GetTrainerServiceSkillReq then
                    local skill, rank, met=GetTrainerServiceSkillReq(index)
                    value.skillRequirement={name=skill,rank=rank,met=met}
                end
                if GetTrainerServiceNumAbilityReq and GetTrainerServiceAbilityReq then
                    local _, abilities=boundedCount(GetTrainerServiceNumAbilityReq,16,index)
                    value.abilityRequirements={}
                    for requirement=1,abilities do
                        local ability, met=GetTrainerServiceAbilityReq(index,requirement)
                        value.abilityRequirements[#value.abilityRequirements+1]={name=ability,met=met}
                    end
                end
                A.Json.encode(value)
                return value
            end)
            if ok then rows[#rows+1]=row else skipped=skipped+1 end
        end
        return {source=source(),trainerType=kind,services=rows,totalRows=count,truncated=count>limit,unavailableRows=skipped,
            coverage="Visible filtered trainer services and quoted costs only. No filters changed and no training purchased."}
    end or nil)
end

A.collectors.merchant=function()
    return cached("merchant",A.merchantOpen and function()
        local count, limit=boundedCount(GetMerchantNumItems,128)
        local rows, skipped={},0
        for index=1,limit do
            local ok, row=pcall(function()
                local info=required(C_MerchantFrame and C_MerchantFrame.GetItemInfo,"C_MerchantFrame.GetItemInfo")(index)
                A.Json.encode(info)
                if not info or not info.name then error("Merchant item not loaded") end
                local value={name=info.name,itemId=publicRead(GetMerchantItemID,index),link=publicRead(GetMerchantItemLink,index),
                    purchasePriceCopper=info.price,purchaseQuantity=info.stackCount,numAvailable=info.numAvailable,
                    purchasable=info.isPurchasable,usable=info.isUsable,hasExtendedCost=info.hasExtendedCost,
                    extendedCosts={}}
                if info.hasExtendedCost then
                    local _, costs=boundedCount(GetMerchantItemCostInfo,8,index)
                    for cost=1,costs do
                        local _, quantity, link, currencyName=required(GetMerchantItemCostItem,"GetMerchantItemCostItem")(index,cost)
                        value.extendedCosts[#value.extendedCosts+1]={quantity=quantity,link=link,currencyName=currencyName}
                    end
                end
                A.Json.encode(value)
                return value
            end)
            if ok then rows[#rows+1]=row else skipped=skipped+1 end
        end
        local data={source=source(),items=rows,totalRows=count,truncated=count>limit,unavailableRows=skipped,
            canRepair=publicRead(CanMerchantRepair),
            coverage="Visible filtered merchant offers; purchase prices are per quoted bundle, not per item or auction values. No purchases, sales or repairs performed."}
        if data.canRepair==true and GetRepairAllCost then
            local ok, quote=pcall(function()
                local cost, needed=GetRepairAllCost()
                local value={costCopper=cost,canRepairEquipment=needed}
                A.Json.encode(value)
                return value
            end)
            if ok then data.repairQuote=quote end
        end
        return data
    end or nil)
end

A.collectors.auctions=function()
    return cached("auctions",A.auctionOpen and A.auctionQuery and function()
        local api=C_AuctionHouse or {}
        local query=A.auctionQuery
        A.Json.encode(query)
        local commodity=query.kind=="commodity"
        local key=commodity and query.itemId or query.itemKey
        local count,limit=boundedCount(commodity and api.GetNumCommoditySearchResults or api.GetNumItemSearchResults,64,key)
        local rows,skipped={},0
        for index=1,limit do
            local ok,row=pcall(function()
                local info=required(commodity and api.GetCommoditySearchResultInfo or api.GetItemSearchResultInfo,"Auction result reader")(key,index)
                A.Json.encode(info)
                if not info then error("Auction result not loaded") end
                -- Exclude seller/bidder identities and preserve unit-price versus total-buyout semantics.
                return {quantity=info.quantity,unitPriceCopper=commodity and info.unitPrice or nil,
                    buyoutCopper=not commodity and info.buyoutAmount or nil,
                    bidCopper=not commodity and info.bidAmount or nil,
                    itemLink=not commodity and info.itemLink or nil}
            end)
            if ok then rows[#rows+1]=row else skipped=skipped+1 end
        end
        return {source=source(),query=A.Copy(query),results=rows,totalRows=count,truncated=count>limit,unavailableRows=skipped,
            hasFullResults=publicRead(commodity and api.HasFullCommoditySearchResults or api.HasFullItemSearchResults,key),
            coverage="Loaded results for the latest manually requested search only; dated asking prices, not sale values or guaranteed income. No queries or transactions issued."}
    end or nil)
end
