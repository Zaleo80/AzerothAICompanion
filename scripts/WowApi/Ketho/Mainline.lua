---@meta
-- Optional collector capabilities absent from Ketho's Mainline annotations.
-- These describe the shapes consumed by the adapters, never client availability.
---@class CollectorStablePet : PetInfo
---@field loyaltyLevel? number
---@field experience? number
---@field experienceNeeded? number

---@type { GetTrainerType: fun(): number? }
C_Trainer = {}
C_SkillInfo = {}
---@return number
function C_SkillInfo.GetNumSkillLines() end
---@param index number
---@return table?
function C_SkillInfo.GetSkillLineInfo(index) end
