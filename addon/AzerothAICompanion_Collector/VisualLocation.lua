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

-- One physical row. Reserve capacity for all channels even on quiet frames.
local stripe, handle, dragging
local pixels, previous = {}, {}
local function dimensions()
    -- Use the physical render surface even when an addon resizes UIParent.
    if type(GetPhysicalScreenSize)=="function" then
        local ok,width,height=pcall(GetPhysicalScreenSize)
        if ok and type(width)=="number" and type(height)=="number"
            and width>0 and height>0 and width<=32768 and height<=32768 then
            return math.floor(width+.5),math.floor(height+.5)
        end
    end
    local scale=UIParent:GetEffectiveScale()
    return math.floor(UIParent:GetWidth()*scale+.5),math.floor(UIParent:GetHeight()*scale+.5)
end

local vertical,unit=false,1
local minLength=1773
local function anchor(cell,index)
    cell:SetSize(unit,unit)
    cell:SetPoint("TOPLEFT",stripe,"TOPLEFT",vertical and 0 or (index-1)*unit,vertical and -(index-1)*unit or 0)
end
local function position()
    local width,height=dimensions()
    local edge=A.state.stripeEdge
    local column=height>=minLength and (width<minLength or edge=="left" or edge=="right")
    local y=math.floor((height-1)*math.max(0,math.min(1,tonumber(A.state.stripePosition) or 0))+.5)
    -- WoW's unscaled coordinate space is 768 units tall. At 1920 pixels,
    -- an effective scale of 1 would stretch each marker across 2.5 pixels.
    local scale=768/height
    if stripe.SetIgnoreParentScale then
        stripe:SetIgnoreParentScale(true)
        stripe:SetScale(scale)
    else
        stripe:SetScale(scale/UIParent:GetEffectiveScale())
    end
    local pixel=stripe.GetEffectiveScale and scale/stripe:GetEffectiveScale() or 1
    if math.abs(pixel-1)<0.000001 then pixel=1 end
    if vertical~=column or pixel~=unit then
        vertical,unit=column,pixel
        for i,cell in ipairs(pixels) do
            cell:ClearAllPoints()
            anchor(cell,i)
        end
    end
    stripe:SetSize((column and 1 or width)*unit,(column and height or 1)*unit)
    stripe:ClearAllPoints()
    stripe:SetPoint("TOPLEFT",UIParent,"TOPLEFT",column and edge=="right" and (width-1)*unit or 0,column and 0 or -y*unit)
    if handle and column then
        handle:Hide()
    elseif handle then
        handle:ClearAllPoints()
        handle:SetPoint("CENTER",UIParent,"TOP",0,-math.max(16,math.min(height-16,y+(y<height/2 and 17 or -17)))*unit)
    end
    return column and height or width
end

function A.VerticalStripe()
    return vertical
end

function A.StripeVisible()
    return stripe and stripe:IsShown() and not A.state.legacyDisplay or false
end

function A.StripeUnlocked()
    return A.StripeVisible() and handle and handle:IsShown() or false
end

function A.SetStripePosition(fraction)
    if not A.state then return end
    A.state.stripeEdge=nil
    A.state.stripePosition=math.max(0,math.min(1,fraction))
    if stripe then position() end
end

function A.StripeCommand(command)
    if command=="legacy" or command=="stripe" then
        A.state.legacyDisplay=command=="legacy"
    elseif command=="left" or command=="right" then
        A.state.legacyDisplay=false
        A.state.stripeEdge=command
    elseif command=="unlock" then
        local width=dimensions()
        if width<minLength then
            A.Print("Use /acc left or /acc right for a tall window. Dragging needs 1,773 pixels of width.")
            return
        end
        if not stripe or not stripe:IsShown() then
            A.Print("Enable /acc visual on and /acc stripe in a wide enough window first.")
            return
        end
        A.state.stripeEdge=nil
        if not handle then
            handle=CreateFrame("Button",nil,stripe,"UIPanelButtonTemplate")
            handle:SetSize(220,30)
            handle:SetText("Drag stripe  |  Click to lock")
            handle:SetScript("OnClick",function() A.StripeCommand("lock") end)
            handle:RegisterForDrag("LeftButton")
            handle:SetScript("OnDragStart",function()
                local _,cursor=GetCursorPosition()
                local _,height=dimensions()
                dragging=cursor+height*(tonumber(A.state.stripePosition) or 0)
            end)
            handle:SetScript("OnUpdate",function()
                if not dragging then return end
                local _,cursor=GetCursorPosition()
                local _,height=dimensions()
                A.SetStripePosition((dragging-cursor)/height)
            end)
            handle:SetScript("OnDragStop",function() dragging=nil end)
            handle:SetScript("OnHide",function() dragging=nil end)
        end
        position()
        handle:Show()
        return
    elseif command=="top" or command=="bottom" or command=="reset" then
        A.SetStripePosition(command=="bottom" and 1 or 0)
        A.state.legacyDisplay=false
    end
    if handle then handle:Hide() end
    A.Print(A.state.legacyDisplay and "Original visual display selected." or "Automatic stripe selected. Use /acc legacy if reception fails.")
end

-- Six colour sentinels, a grey calibration ramp, then little-endian packed RGB.
function A.VisualLocation.PackRow(width,location,recovery,changes,event,paint)
    local bits
    for n=1,5 do
        if 6+2^n+math.ceil((48+3*1064+12)*8/(3*n))<=width then bits=n; break end
    end
    if not bits then return false end
    local levels=2^bits
    -- Keep calibration and payload clear of crushed blacks and clipped highlights.
    -- The six marker pixels retain their full-contrast primaries.
    local function intensity(value)
        return 0.125+0.75*value/(levels-1)
    end
    local index=0
    local function emit(r,g,b)
        index=index+1
        paint(index,r,g,b)
    end
    emit(1,0,1); emit(0,1,1); emit(1,1,0); emit(0,0,1); emit(1,0,0); emit(0,1,0)
    for i=0,levels-1 do
        local v=intensity(i)
        emit(v,v,v)
    end
    local parts={location or {},A.VisualContext.DisplayBytes(recovery) or {},
        A.VisualContext.DisplayBytes(changes) or {},A.VisualContext.DisplayBytes(event) or {}}
    local data={}
    for _,part in ipairs(parts) do
        data[#data+1]=#part%256
        data[#data+1]=math.floor(#part/256)
    end
    local check=A.VisualContext.Checksum(string.char(data[1],data[2],data[3],data[4],data[5],data[6],data[7],data[8]))
    for i=1,4 do data[#data+1]=check%256; check=math.floor(check/256) end
    for _,part in ipairs(parts) do
        for _,value in ipairs(part) do data[#data+1]=value end
    end
    local buffer,count,at=0,0,1
    local function nextLevel()
        if count<bits then
            buffer=buffer+(data[at] or 0)*2^count
            at=at+1
            count=count+8
        end
        local value=buffer%levels
        buffer=math.floor(buffer/levels)
        count=count-bits
        return intensity(value)
    end
    for i=1,math.ceil(#data*8/(3*bits)) do
        local r=nextLevel()
        local g=nextLevel()
        emit(r,g,nextLevel())
    end
    return index
end

local function paint(index,r,g,b)
    local cell=pixels[index]
    if not cell then
        cell=stripe:CreateTexture(nil,"ARTWORK")
        if cell.SetSnapToPixelGrid then cell:SetSnapToPixelGrid(false) end
        if cell.SetTexelSnappingBias then cell:SetTexelSnappingBias(0) end
        anchor(cell,index)
        pixels[index]=cell
    end
    local key=r*4096+g*64+b
    if previous[index]~=key then
        cell:SetColorTexture(r,g,b,1)
        if not previous[index] then cell:Show() end
        previous[index]=key
    end
end

local function renderRow(location,recovery,changes,event)
    if A.state.legacyDisplay or not UIParent.GetWidth or not A.VisualContext then return false end
    if not stripe then
        stripe=CreateFrame("Frame",nil,UIParent)
        stripe:Hide()
        stripe:SetFrameStrata("HIGH")
        stripe:EnableMouse(false)
        local background=stripe:CreateTexture(nil,"BACKGROUND")
        background:SetAllPoints()
        background:SetColorTexture(0,0,0,1)
    end
    local length=position()
    local used=A.VisualLocation.PackRow(length,location,recovery,changes,event,paint)
    if not used then return false end
    for i=used+1,#pixels do
        if not previous[i] then break end
        pixels[i]:Hide()
        previous[i]=nil
    end
    stripe:Show()
    return true
end

function A.HideVisualLocation()
    if handle then handle:Hide() end
    if stripe then stripe:Hide() end
    if frame then frame:Hide() end
end

function A.RenderVisualLocation(location)
    if not A.state or not A.state.visualLocationEnabled or not A.state.collectContext then A.HideVisualLocation(); return end
    local ok, bytes = pcall(A.VisualLocation.Encode, location.data, A.state.characterId, location.observedAt, sequence,A.VisualUpdatesPerSecond())
    if not ok or (location.status ~= "available" and location.status ~= "partial") then bytes=nil end
    local context=A.VisualContext and A.VisualContext.NextPacket(A.visualBlocked,true)
    if not bytes and not context then A.HideVisualLocation(); return end
    local changes=A.VisualContext and A.VisualContext.NextChangedPacket(A.visualBlocked)
    local event=A.VisualContext and A.VisualContext.NextEventPacket(A.visualBlocked)
    local success,shown=pcall(renderRow,bytes,context,changes,event)
    if success and shown then
        if frame then frame:Hide() end
        sequence=(sequence+1)%65536
        return
    end
    if handle then handle:Hide() end
    if stripe then stripe:Hide() end
    if not frame then create() end
    -- UI scale and resolution can change without reloading the addon. Keep cells in
    -- physical pixels and resize only the occupied rows, never shrink data cells.
    frame:SetScale(1 / UIParent:GetEffectiveScale())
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
