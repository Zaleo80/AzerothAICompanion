local _, A = ...
A.collectors = {}
A.diagnostics = {}
A.collectorVersion = "0.10.0"
function A.ResetStripeGeometry(s)
    s.stripeEdge,s.stripePosition,s.stripeSize,s.stripeOffset="left",0,2,0
end
local defaultRate = 2
function A.VisualUpdatesPerSecond()
    local rate=A.state and A.state.visualUpdatesPerSecond
    return type(rate)=="number" and rate>=1 and rate<=5 and rate%1==0 and rate or defaultRate
end
function A.Object(value) return setmetatable(value or {}, { __jsontype = "object" }) end
function A.Print(message)
    if DEFAULT_CHAT_FRAME then DEFAULT_CHAT_FRAME:AddMessage("|cffffd100AzerothAICompanion — Collector:|r " .. tostring(message):gsub("|", "||")) end
end
function A.Copy(value)
    if A.workActive then A.WorkCheckpoint() end
    if type(value) ~= "table" then return value end
    local result = {}
    for key, child in pairs(value) do result[key] = A.Copy(child) end
    return setmetatable(result, getmetatable(value))
end

-- Used only by visual preparation resumed outside collector pcall boundaries.
-- A bounded number of operations also guarantees progress without a profiling clock.
function A.WorkCheckpoint()
    if not A.workActive then return end
    A.workOperations = A.workOperations + 1
    if A.workOperations % 128 ~= 0 then return end
    -- With a profiling clock, use the actual one-millisecond budget instead of
    -- limiting every frame to 2048 cheap operations. Keep a finite safety ceiling
    -- and the conservative fallback for clients without the profiling clock.
    local limit=debugprofilestop and 16384 or 2048
    if A.workOperations >= limit or (debugprofilestop and debugprofilestop() >= A.workDeadline) then
        coroutine.yield()
    end
end
