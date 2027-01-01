---@meta
-- Collector-facing contracts for UI globals outside the generated System functions.
---@alias Frame table
---@class CollectorStablePet
---@field petNumber number
---@field name string
---@field familyName string
---@field level number
---@field loyaltyLevel? number
---@field experience? number
---@field experienceNeeded? number

---@type table
Enum = {}
---@type table
Constants = {}
---@type table
Settings = {}
---@type table
GameRulesUtil = {}
---@type table
SlashCmdList = {}
---@type table
DEFAULT_CHAT_FRAME = {}
---@type Frame
UIParent = {}
---@param kind string
---@param name? string
---@param parent? Frame
---@param template? string
---@return Frame
function CreateFrame(kind, name, parent, template) end
function ReloadUI() end
---@return boolean
function InCombatLockdown() end

---@type number
WOW_PROJECT_ID = nil
---@type number
WOW_PROJECT_MAINLINE = nil
---@type number
HEARTHSTONE_ITEM_ID = nil
---@type number
NUM_BAG_SLOTS = nil
---@type number
NUM_REAGENTBAG_SLOTS = nil
---@type number
NUM_TOTAL_EQUIPPED_BAG_SLOTS = nil
---@type number
EQUIPMENT_SET_EMPTY_SLOT = nil
---@type number
EQUIPMENT_SET_IGNORED_SLOT = nil
---@type number
EQUIPMENT_SET_ITEM_MISSING = nil

---@param unit string
---@param slot number
---@return number?
function GetInventoryItemID(unit, slot) end
---@param unit string
---@param slot number
---@return string?
function GetInventoryItemLink(unit, slot) end
-- Pinned Blizzard_Collections ToyBox and PetCollection call sites.
---@return boolean?
function PlayerHasToy(itemID) end
C_ToyBox = {}
---@return number?
function C_ToyBox.GetNumFilteredToys() end
---@return number?
function C_ToyBox.GetToyFromIndex(index) end
---@type { IsInBattle: fun(): boolean? }
C_PetBattles = {}
-- Blizzard_FrameXMLBase/Constants.lua and Blizzard_PVPUI/Mainline/Blizzard_PVPUI.lua.
---@type number[]
CONQUEST_BRACKET_INDEXES = {}
---@return number?
function GetCurrentArenaSeason() end
---@return any ...
function GetPersonalRatedInfo(bracketIndex) end
---@return number?, number?
function GetInventoryItemDurability(slot) end
---@return table?
function EquipmentManager_GetLocationData(location) end
---@return any ...
function GetItemInfo(item) end
---@return string?
function GetUnitName(unit, showRealm) end
---@return number
function GetNumGroupMembers() end
---@return boolean
function IsInGroup() end
---@return boolean
function IsInRaid() end
---@return number
function GetNumSavedInstances() end
---@return any ...
function GetSavedInstanceInfo(index) end
---@return number
function GetTaxiMapID() end
---@return number
function TaxiNodeCost(slot) end
---@return string
function TaxiNodeGetType(slot) end

---@return number[]
function GetCategoryList() end
---@return number
function GetCategoryNumAchievements(category) end
---@return any ...
function GetAchievementInfo(id, ...) end
---@return number
function GetAchievementNumCriteria(id) end
---@return any ...
function GetAchievementCriteriaInfo(id, index) end
---@return number?
function GetNextAchievement(id) end

---@return number
function GetNumTrainerServices() end
---@return any ...
function GetTrainerServiceInfo(index) end
---@return number
function GetTrainerServiceCost(index) end
---@return string?, number?, boolean?
function GetTrainerServiceSkillReq(index) end
---@return number
function GetTrainerServiceNumAbilityReq(index) end
---@return string?, boolean?
function GetTrainerServiceAbilityReq(index, requirement) end
---@return boolean
function CanMerchantRepair() end
---@return number, boolean
function GetRepairAllCost() end
---@return number
function GetMerchantNumItems() end
---@return number?
function GetMerchantItemID(index) end
---@return string?
function GetMerchantItemLink(index) end
---@return number
function GetMerchantItemCostInfo(index) end
---@return any ...
function GetMerchantItemCostItem(index, cost) end
