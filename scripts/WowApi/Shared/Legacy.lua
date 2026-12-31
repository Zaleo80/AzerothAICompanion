---@meta
-- Optional legacy fallbacks probed by the shared adapters.
---@param panel Frame
function InterfaceOptions_AddCategory(panel) end
---@param panel Frame
function InterfaceOptionsFrame_OpenToCategory(panel) end

---@param link string
---@return table?
function GetItemStats(link) end
---@param unit string
---@return boolean
function UnitUsesAmmo(unit) end

---@type number?
BANK_CONTAINER = nil
---@type number?
NUM_BANKBAGSLOTS = nil

---@return number
function GetNumTradeSkills() end
---@param index number
---@return string, string, number
function GetTradeSkillInfo(index) end
---@param index number
---@return number
function GetTradeSkillNumReagents(index) end
---@param index number
---@param reagent number
---@return string?, unknown, number, number
function GetTradeSkillReagentInfo(index, reagent) end
---@param index number
---@param reagent number
---@return string?
function GetTradeSkillReagentItemLink(index, reagent) end
---@param index number
---@return string?
function GetTradeSkillRecipeLink(index) end
---@return string?, number?, number?
function GetTradeSkillLine() end
