local _, A = ...
local frame, cells, positionHeaders
local sequence = 0
local SIZE = 2
local CELLS = 128
local header = { {255,0,0}, {0,255,0}, {0,0,255}, {0,255,255}, {255,0,255}, {255,255,0} }
A.VisualLocation = {}

function A.VisualLocation.DisplayBits(bytes)
    local bits={}
    if bytes then
        for _,value in ipairs(bytes) do
            for shift=7,0,-1 do bits[#bits+1]=math.floor(value/2^shift)%2 end
        end
    end
    return bits
end

function A.VisualLocation.HashCharacter(id)
    local hash = 5381
    for index = 1, #id do hash = (hash * 33 + id:byte(index)) % 4294967296 end
    return hash
end

-- Only the map hint survives a tick. Never reuse a previous corpse coordinate.
local deathMap
local function corpseOn(mapId)
    local point = C_DeathInfo.GetCorpseMapPosition(mapId)
    if (issecretvalue and issecretvalue(point)) or not point then return end
    local x,y = point:GetXY()
    A.Json.encode({x=x,y=y})
    if type(x)=="number" and type(y)=="number" and x>=0 and x<=1 and y>=0 and y<=1
        and (x~=0 or y~=0) then return {mapId=mapId,x=x,y=y} end
end

local function life(mapId)
    local dead = UnitIsDeadOrGhost("player")
    if (issecretvalue and issecretvalue(dead)) or type(dead)~="boolean" then return end
    if not dead then deathMap=nil; return false end
    deathMap=deathMap or mapId
    local ok,corpse=pcall(corpseOn,deathMap)
    if deathMap~=mapId and (not ok or not corpse) then ok,corpse=pcall(corpseOn,mapId) end
    if ok and corpse then deathMap=corpse.mapId; return true,corpse end
    return true
end

function A.VisualLocation.Encode(data, characterId, observedAt, seq, updatesPerSecond)
    -- Encoding is permitted only after the normal telemetry serializer accepts unrestricted data.
    A.Json.encode(data)
    if type(data.mapId) ~= "number" or data.mapId <= 0 or data.mapId > 2147483647 or data.mapId % 1 ~= 0 then return nil end
    if type(data.x) ~= "number" or data.x < 0 or data.x > 1 or data.x ~= data.x then return nil end
    if type(data.y) ~= "number" or data.y < 0 or data.y > 1 or data.y ~= data.y then return nil end
    if observedAt <= 0 or observedAt > 4294967295 then return nil end
    local facing = data.facing
    if facing and (type(facing) ~= "number" or facing ~= facing or facing < 0 or facing >= math.pi * 2) then return nil end
    local ok,dead,corpse=pcall(life,data.mapId)
    if not ok then dead,corpse=nil,nil end
    local flags=(facing and 1 or 0)+(dead and 2 or 0)+(corpse and 4 or 0)
    local bytes = {65,73,76,dead==nil and 1 or 2,flags}
    local function put(value, count)
        for index = 1, count do bytes[#bytes + 1] = value % 256; value = math.floor(value / 256) end
    end
    put(data.mapId,4); put(math.floor(data.x * 1000000 + .5),4); put(math.floor(data.y * 1000000 + .5),4)
    put(math.floor((facing or 0) * 1000000 + .5),4); put(observedAt,4)
    local rate=updatesPerSecond or 1
    if type(rate)~="number" or rate<1 or rate>5 or rate%1~=0 then return nil end
    put(A.VisualLocation.HashCharacter(characterId),4); put(seq % 65536,2); put(rate==1 and 0 or rate,1)
    if corpse then
        put(corpse.mapId,4); put(math.floor(corpse.x*1000000+.5),4); put(math.floor(corpse.y*1000000+.5),4)
    end
    local a,b = 1,0
    for _, value in ipairs(bytes) do a=(a+value)%65521; b=(b+a)%65521 end
    put(b * 65536 + a,4)
    return bytes
end

local function create()
    frame = CreateFrame("Frame", "AzerothAICompanionVisualLocation", UIParent)
    frame:SetSize(math.max(CELLS * SIZE,A.VisualContext and A.VisualContext.columns or 0)+4,
        SIZE*2+(A.VisualContext and (A.VisualContext.rows+1)*3 or 0)+4)
    frame:SetScale(1 / UIParent:GetEffectiveScale())
    frame:SetPoint("TOPLEFT", UIParent, "TOPLEFT", 8, -8)
    frame:SetFrameStrata("HIGH"); frame:EnableMouse(false)
    local background = frame:CreateTexture(nil,"BACKGROUND")
    background:SetAllPoints(); background:SetColorTexture(0,0,0,1)
    local function cell(index,row)
        local texture = frame:CreateTexture(nil,"ARTWORK")
        texture:SetSize(SIZE,SIZE)
        texture:SetPoint("TOPLEFT",frame,"TOPLEFT",2+index*SIZE,-2-row*SIZE)
        return texture
    end
    positionHeaders={}
    for index=1,#header do positionHeaders[index]=cell(index-1,0) end
    cells={}
    for index=1,CELLS do cells[index]=cell(index-1,1) end
    if A.VisualContext then
        local top=2+SIZE*2
        A.VisualContext.CreateDisplay(frame,2,top)
        A.VisualContext.CreateDisplay(frame,2,top+A.VisualContext.rows+1,"changes")
        A.VisualContext.CreateDisplay(frame,2,top+(A.VisualContext.rows+1)*2,"event")
    end
end

function A.HideVisualLocation()
    if frame then frame:Hide() end
end

function A.RenderVisualLocation(location)
    if not A.state or not A.state.visualLocationEnabled or not A.state.collectContext then A.HideVisualLocation(); return end
    local ok, bytes = pcall(A.VisualLocation.Encode, location.data, A.state.characterId, location.observedAt, sequence,A.VisualUpdatesPerSecond())
    if not ok or (location.status ~= "available" and location.status ~= "partial") then bytes=nil end
    local context=A.VisualContext and A.VisualContext.NextPacket(A.visualBlocked,true)
    if not bytes and not context then A.HideVisualLocation(); return end
    if not frame then create() end
    -- UI scale and resolution can change without reloading the addon. Keep cells in
    -- physical pixels and resize only the occupied rows, never shrink data cells.
    frame:SetScale(1 / UIParent:GetEffectiveScale())
    local changes=A.VisualContext and A.VisualContext.NextChangedPacket(A.visualBlocked)
    local event=A.VisualContext and A.VisualContext.NextEventPacket(A.visualBlocked)
    if A.VisualContext then
        local top=2+SIZE*2
        A.VisualContext.MoveDisplay("recovery",top)
        top=top+A.VisualContext.DisplayRows(context)
        A.VisualContext.MoveDisplay("changes",top)
        top=top+A.VisualContext.DisplayRows(changes)
        A.VisualContext.MoveDisplay("event",top)
        frame:SetSize(math.max(bytes and #bytes*8/3*SIZE or 0,A.VisualContext.columns)+4,top+A.VisualContext.DisplayRows(event)+2)
    end
    for index,color in ipairs(header) do
        positionHeaders[index]:SetColorTexture(bytes and color[1]/255 or 0,bytes and color[2]/255 or 0,bytes and color[3]/255 or 0,1)
    end
    local bits=A.VisualLocation.DisplayBits(bytes)
    for index=1,CELLS do
        local first=(index-1)*3+1
        cells[index]:SetColorTexture(bits[first] or 0,bits[first+1] or 0,bits[first+2] or 0,first<=#bits and 1 or 0)
    end
    sequence=(sequence+1)%65536
    if A.VisualContext then
        A.VisualContext.Render(context)
        A.VisualContext.Render(changes,"changes")
        A.VisualContext.Render(event,"event")
    end
    frame:Show()
end
