local _, A = ...
local V = { columns=192, rows=15, cell=1, payload=1024, bytes=1064 }
A.VisualContext = V
local current, pending, urgent, pendingUrgent, lastSignature, lastPrepared, lastQuickKey, lastFullPrepared
local frameSequence=0
local displays = {}
local notice, noticeSequence, changed, pendingChanged, stableBase
local queuedWork, worker
local savedSnapshot, savedBase, savedMode, savedCurrent, pendingSaved
local questChange, pendingQuestChange, lastQuestKey, questTurn
local lastFastRevision, lastFastSignature
local semanticCache=setmetatable({}, {__mode="k"})
local function sectionSignature(section,name)
    if not section then return "none" end
    if semanticCache[section] then return semanticCache[section] end
    local function facts(value,key)
        if type(value)~="table" then return value end
        local result=getmetatable(value) and getmetatable(value).__jsontype=="object" and A.Object() or {}
        for field,item in pairs(value) do
            if A.workActive then A.WorkCheckpoint() end
            -- Repeated collection is not new evidence. Keep original values in the file/patch;
            -- only omit observation clocks when deciding whether facts actually changed.
            if field~="observedAt" and not ((name=="travel" or name=="zone") and key=="hearthstone"
                and (field=="currentTime" or field=="remainingSeconds")) then
                result[field]=facts(item,field)
            end
        end
        if name=="quests" and key=="active" then
            table.sort(result,function(a,b)return a.id<b.id end)
        end
        return result
    end
    local result=A.Json.encode({status=section.status,data=facts(section.data),diagnostic=section.diagnostic})
    semanticCache[section]=result
    return result
end

local function sectionPatch(previous,current)
    local changes={}
    local function compare(before,after,path)
        if A.workActive then A.WorkCheckpoint() end
        if #changes>1024 then return end
        if type(before)=="table" and type(after)=="table" then
            local function array(value)
                return not (getmetatable(value) and getmetatable(value).__jsontype=="object")
                    and (rawget(value,1)~=nil or next(value)==nil)
            end
            local beforeArray,afterArray=array(before),array(after)
            if beforeArray==afterArray and (not beforeArray or #before==#after) then
                local keys={}
                for key in pairs(before) do keys[key]=true end
                for key in pairs(after) do keys[key]=true end
                for key in pairs(keys) do
                    local child={}
                    for index,part in ipairs(path) do child[index]=part end
                    child[#child+1]=type(key)=="number" and tostring(key-1) or key
                    compare(before[key],after[key],child)
                end
                return
            end
        elseif before==after then return end
        changes[#changes+1]={path=path,remove=after==nil or nil,value=after}
    end
    compare(previous,current,{})
    if #changes<=1024 then return changes end
end
local questKinds={quest_accepted=true,quest_turned_in=true,quest_removed=true,
    quest_objectives_completed=true,quest_objectives_reopened=true}

local function prepareQuestChange(value,fragments)
    local baseTransfer=savedBase or stableBase or current
    local base=baseTransfer and baseTransfer.raw
    if not base or base.characterId~=value.characterId or base.sessionId~=value.sessionId
        or not value.sections.quests or (value.collectorRevision or 0)<=(base.collectorRevision or 0) then return end
    local baseSequence=0
    for _,event in ipairs(base.events) do baseSequence=math.max(baseSequence,event.sequence) end
    local events={}
    for _,event in ipairs(value.events) do
        if event.sequence>baseSequence and questKinds[event.kind] then events[#events+1]=event end
    end
    if #events==0 then return end
    local key=tostring(baseTransfer.hash)..":"..events[#events].sequence
    if key==lastQuestKey then return end
    -- Publish quest observations before walking/compressing unrelated sections and map data.
    -- This partial delta cannot satisfy the full-context revision barrier in Windows.
    local delta={schemaVersion=5,type="quest-change",characterId=value.characterId,sessionId=value.sessionId,
        exportId=value.exportId..":quests",baseExportId=base.exportId,observedAt=value.observedAt,
        sections={quests=value.sections.quests},removedSections={},events=events,blocked=value.blocked,
        collectorRevision=value.collectorRevision}
    local encoded=V.Compress(A.Json.encodeWithFragments(delta,fragments))
    if encoded and #encoded<=262144 then
        pendingQuestChange={encoded=encoded,hash=V.Checksum(encoded),observedAt=value.observedAt,
            characterHash=A.VisualLocation.HashCharacter(value.characterId),index=0,count=math.ceil(#encoded/V.payload),
            baseHash=baseTransfer.hash,revision=value.collectorRevision,encoding=savedMode and 1 or 0}
        lastQuestKey=key
        if A.workActive then coroutine.yield() end
    end
end

local function prepareSectionChange(value,fragments)
    local baseTransfer=savedBase or stableBase or current
    local base=baseTransfer and baseTransfer.raw
    if not base or base.characterId~=value.characterId or base.sessionId~=value.sessionId
        or (value.collectorRevision or 0)<=(base.collectorRevision or 0) then return end
    -- Quest lifecycle updates already have the first fast slot. Other observations use
    -- the same slot, without waiting for large archives, inventories or map payloads.
    if pendingQuestChange and pendingQuestChange.revision==value.collectorRevision
        or questChange and questChange.revision==value.collectorRevision then return end
    local key=tostring(baseTransfer.hash)..":"..tostring(value.collectorRevision)..":"..value.exportId
    if key==lastFastRevision then return end
    local sections=A.Object()
    local semanticSections={}
    for name,section in pairs(value.sections) do
        local encoded=fragments and fragments[section] or A.Json.encode(section)
        if #encoded<=4096 then
            local previous=base.sections[name]
            local function semantic(s) return s and A.Json.encodeWithFragments(
                {status=s.status,data=s.data,diagnostic=s.diagnostic},fragments) or "none" end
            local previousBytes=previous and fragments and fragments[previous]
            local currentSignature=semantic(section)
            if previousBytes and #previousBytes>4096 or currentSignature~=semantic(previous) then
                sections[name]=section
                semanticSections[#semanticSections+1]=name..":"..currentSignature
            end
        end
    end
    if not next(sections) then lastFastSignature=nil;return end
    local sequence=0
    for _,event in ipairs(base.events) do sequence=math.max(sequence,event.sequence) end
    local events={}
    for _,event in ipairs(value.events) do if event.sequence>sequence then events[#events+1]=event end end
    table.sort(semanticSections)
    -- Export IDs, collector revisions and observation timestamps are not new facts.
    -- Replaying unchanged cumulative sections must not keep moving Windows' full-context barrier.
    local signature=tostring(baseTransfer.hash)..":"..A.Json.encodeWithFragments({sections=semanticSections,events=events},fragments)
    if signature==lastFastSignature then return end
    local delta={schemaVersion=6,type="section-change",characterId=value.characterId,sessionId=value.sessionId,
        exportId=value.exportId..":sections",baseExportId=base.exportId,observedAt=value.observedAt,
        sections=sections,removedSections={},events=events,blocked=value.blocked,collectorRevision=value.collectorRevision}
    local encoded=V.Compress(A.Json.encodeWithFragments(delta,fragments))
    -- Bound the fast lane. Larger changes still travel in the complete delta.
    if encoded and #encoded<=4096 then
        pendingQuestChange={encoded=encoded,hash=V.Checksum(encoded),observedAt=value.observedAt,
            characterHash=A.VisualLocation.HashCharacter(value.characterId),index=0,count=math.ceil(#encoded/V.payload),
            baseHash=baseTransfer.hash,revision=value.collectorRevision,encoding=savedMode and 1 or 0}
        lastFastRevision=key
        lastFastSignature=signature
        if A.workActive then coroutine.yield() end
    end
end

function V.UseSavedSnapshot(raw)
    -- Retain the exact outbound file bytes before the first in-world export replaces them.
    -- Parsing and checksumming run in the existing budgeted visual worker, not PLAYER_LOGIN.
    savedMode=true
    savedBase=nil; savedCurrent=nil; pendingSaved=nil
    current=nil; pending=nil; stableBase=nil; changed=nil; pendingChanged=nil
    urgent=nil; pendingUrgent=nil; questChange=nil; pendingQuestChange=nil
    notice=nil; noticeSequence=nil
    worker=nil; queuedWork=nil; lastQuickKey=nil; lastSignature=nil; lastPrepared=nil
    lastQuestKey=nil; lastFastSignature=nil; lastFastRevision=nil
    savedSnapshot=type(raw)=="string" and #raw<=2000000 and raw or nil
end
local channelHeaders = {
    recovery={{0,0,255},{255,0,0},{0,255,0},{255,0,255},{255,255,0},{0,255,255}},
    changes={{0,255,0},{0,0,255},{255,0,0},{255,0,255},{255,255,0},{0,255,255}},
    event={{0,255,0},{255,0,0},{0,0,255},{255,0,255},{255,255,0},{0,255,255}}
}
local priorityKinds={level_changed=true,equipment_changed=true,quest_accepted=true,quest_turned_in=true,
    quest_removed=true,quest_objectives_completed=true,quest_objectives_reopened=true,recipe_learned=true,
    spell_learned=true,specialization_changed=true,mount_acquired=true,
    professions_milestone=true,reputation_milestone=true,talent_points_earned=true,talent_points_available=true,
    talent_points_changed=true,legacy_points_earned=true,legacy_points_available=true,legacy_points_changed=true,
    legacy_challenge_completed=true,hearthstone_bind_changed=true,hearthstone_used=true,
    session_started=true,session_ended=true}

local function prepareNotice(value)
    if not value.collectorRevision or value.collectorRevision<=0 then return end
    -- Saved history already arrived through the file. Do not turn its latest event
    -- into a new revision barrier while the budgeted worker is decoding that file.
    if savedMode and not savedBase then return end
    local savedSequence=savedBase and savedBase.sequence or 0
    for index=#value.events,1,-1 do
        local event=value.events[index]
        if event.sequence>savedSequence and priorityKinds[event.kind] then
            if noticeSequence==event.sequence then return end
            local raw={schemaVersion=4,type="event",characterId=value.characterId,sessionId=value.sessionId,
                sequence=event.sequence,kind=event.kind,eventAt=event.observedAt,observedAt=value.observedAt,
                contextRevision=value.collectorRevision}
            local encoded=V.Compress(A.Json.encode(raw),true)
            if encoded and #encoded<=V.payload then
                notice={encoded=encoded,hash=V.Checksum(encoded),observedAt=value.observedAt,
                    characterHash=A.VisualLocation.HashCharacter(value.characterId),index=0,count=1}
                noticeSequence=event.sequence
            end
            return
        end
    end
end

local function quickKey(value)
    local zone=value.telemetry and value.telemetry.data or {}
    return A.Json.encode({version=A.state.version,quests=A.visualQuestRevision,sequence=A.state.collectorSequence,
        blocked=value.blocked,mapAt=value.map and value.map.observedAt,mapId=zone.mapId,minimapMapId=zone.minimapMapId,zone=zone.zone,subzone=zone.subzone})
end

function V.Checksum(value)
    local a,b=1,0
    for index=1,#value do
        if A.workActive then A.WorkCheckpoint() end
        a=(a+value:byte(index))%65521; b=(b+a)%65521
    end
    return b*65536+a
end

function V.Compress(value,legacy)
    if #value==0 or #value>2000000 then return nil end
    if savedMode and not legacy then return A.Deflate:CompressZlib(value,{level=1}) end
    local dictionary={}
    for index=0,255 do dictionary[string.char(index)]=index end
    local nextCode=256
    local output={}
    local prefix=value:sub(1,1)
    local function emit(code) output[#output+1]=string.char(code%256,math.floor(code/256)) end
    for index=2,#value do
        if A.workActive then A.WorkCheckpoint() end
        local char=value:sub(index,index)
        local combined=prefix..char
        if dictionary[combined] then prefix=combined
        else
            emit(dictionary[prefix])
            if nextCode<65536 then dictionary[combined]=nextCode; nextCode=nextCode+1 end
            prefix=char
        end
    end
    emit(dictionary[prefix])
    return table.concat(output)
end

function V.Prepare(value, fragments, noticePrepared, capturedKey)
    if not A.state or not A.state.visualLocationEnabled or not A.state.collectContext then return end
    if not noticePrepared then prepareNotice(value) end
    if savedSnapshot then
        local raw=savedSnapshot; savedSnapshot=nil
        local decoder=coroutine.create(function() return A.Json.decode(raw) end)
        local ok,base=coroutine.resume(decoder)
        while ok and coroutine.status(decoder)~="dead" do
            coroutine.yield()
            ok,base=coroutine.resume(decoder)
        end
        if ok and type(base)=="table" and base.schemaVersion==2 and base.characterId==value.characterId and base.sessionId==value.sessionId
            and type(base.sections)=="table" and type(base.events)=="table"
            and type(base.observedAt)=="number" and time()-base.observedAt>=0
            and (base.collectorRevision or 0)<(value.collectorRevision or 0) then
            local sequence=0
            for _,event in ipairs(base.events) do sequence=math.max(sequence,event.sequence) end
            savedBase={raw=base,hash=V.Checksum(raw),sequence=sequence}
        end
    end
    if savedMode and not savedBase then
        A.diagnostics.visualContext="Use /acc update or /accupdate once in the world to save this character. The strip needs a matching SavedVariables baseline."
        return
    end
    if savedMode then prepareNotice(value)
    else prepareQuestChange(value,fragments) end
    local function encode(data) return A.Json.encodeWithFragments(data,fragments) end
    local location=value.telemetry
    local key=capturedKey or quickKey(value)
    if key==lastQuickKey and lastPrepared and time()-lastPrepared<60 then return end
    lastQuickKey=key
    if not savedMode then prepareSectionChange(value,fragments) end
    local sections=A.Object()
    local semantic=A.Object()
    for name, section in pairs(value.sections) do
        sections[name]=section
        semantic[name]={status=section.status,data=section.data,diagnostic=section.diagnostic}
    end
    -- Strategic zone context deliberately excludes coordinates, facing and movement.
    if location and location.data then
        local data=location.data
        sections.zone={status=location.status,observedAt=location.observedAt,
            data={zone=data.zone,subzone=data.subzone,mapId=data.mapId,minimapMapId=data.minimapMapId,hearthstone=data.hearthstone}}
        semantic.zone={status=location.status,data=sections.zone.data}
    end
    local signature=encode({sections=semantic,events=value.events,blocked=value.blocked,
        map=value.map and {status=value.map.status,data=value.map.data}})
    if signature==lastSignature and lastPrepared and time()-lastPrepared<60 then return end
    local export={schemaVersion=2,characterId=value.characterId,sessionId=value.sessionId,
        exportId=value.exportId..":visual",observedAt=value.observedAt,sections=sections,events=value.events,blocked=value.blocked,
        map=value.map,collectorRevision=value.collectorRevision}
    lastSignature=signature; lastPrepared=time()
    local function transfer(payload,raw,baseHash)
        return {encoded=payload,hash=V.Checksum(payload),observedAt=value.observedAt,
            characterHash=A.VisualLocation.HashCharacter(value.characterId),index=0,count=math.ceil(#payload/V.payload),
            raw=raw,baseHash=baseHash,encoding=savedMode and 1 or 0}
    end
    if current or savedBase then
        local baseTransfer=savedBase or stableBase or current
        local base=baseTransfer.raw
        local changed,patches,removed,events=A.Object(),A.Object(),{},{}
        local patchCount=0
        local function signature(section,name)
            if savedBase then return sectionSignature(section,name) end
            return section and encode({status=section.status,data=section.data,diagnostic=section.diagnostic}) or "none"
        end
        for name,section in pairs(export.sections) do
            local previous=base.sections[name]
            if savedBase and name=="zone" and not previous and base.telemetry and base.telemetry.data then
                local data=base.telemetry.data
                previous={status=base.telemetry.status,observedAt=base.telemetry.observedAt,
                    data={zone=data.zone,subzone=data.subzone,mapId=data.mapId,minimapMapId=data.minimapMapId,hearthstone=data.hearthstone}}
            end
            if signature(section,name)~=signature(previous,name) then
                local patch=savedBase and previous and sectionPatch(previous,section)
                if patch and patchCount+#patch<=4096 and #A.Json.encode(patch)<#encode(section) then
                    patches[name]=patch;patchCount=patchCount+#patch
                else changed[name]=section end
            end
        end
        for name in pairs(base.sections) do if not export.sections[name] then removed[#removed+1]=name end end
        local baseSequence=0
        for _,event in ipairs(base.events) do baseSequence=math.max(baseSequence,event.sequence) end
        for _,event in ipairs(export.events) do if event.sequence>baseSequence then events[#events+1]=event end end
        local delta={schemaVersion=savedBase and 8 or 3,type=savedBase and "saved-delta" or "delta",characterId=export.characterId,sessionId=export.sessionId,
            exportId=export.exportId,baseExportId=base.exportId,observedAt=export.observedAt,
            sections=changed,sectionPatches=savedBase and patches or nil,removedSections=removed,events=events,blocked=export.blocked,
            replaceMap=signature(export.map,"map")~=signature(base.map,"map"),map=export.map,
            collectorRevision=export.collectorRevision}
        if not delta.replaceMap then delta.map=nil end
        local compressed=V.Compress(encode(delta))
        if compressed and #compressed<=262144 then
            if savedBase then
                pendingSaved=transfer(compressed,nil,baseTransfer.hash)
            else
                pendingUrgent=transfer(compressed,nil,baseTransfer.hash)
                pendingChanged=transfer(compressed,nil,baseTransfer.hash)
            end
            if A.workActive then coroutine.yield() end
        end
    end
    if savedMode then A.diagnostics.visualContext=nil;return end
    -- Release compact changes before preparing the much larger recovery transfer.
    if not current or not lastFullPrepared or time()-lastFullPrepared>=60 then
        local encoded=V.Compress(encode(export))
        if not encoded or #encoded>262144 then
            A.diagnostics.visualContext="Context exceeds the visual channel limit; SavedVariables export remains available."
            return
        end
        pending=transfer(encoded,A.Copy(export)); lastFullPrepared=time()
    end
    A.diagnostics.visualContext=nil
end

function V.Queue(value, fragments)
    if not A.state or not A.state.visualLocationEnabled or not A.state.collectContext then return end
    -- Announce the newest revision immediately; an older queued job must never replace its barrier.
    prepareNotice(value)
    queuedWork={value=value,fragments=fragments,key=quickKey(value)}
end

function V.Update()
    if not A.state or not A.state.visualLocationEnabled or not A.state.collectContext then
        if worker or queuedWork then lastQuickKey=nil; lastSignature=nil; lastPrepared=nil end
        worker=nil; queuedWork=nil; return
    end
    if not worker and queuedWork then
        local job=queuedWork; queuedWork=nil
        worker=coroutine.create(function() V.Prepare(job.value,job.fragments,true,job.key) end)
    end
    if not worker then return end
    -- Compression, JSON traversal and baseline copying share a one-millisecond frame budget.
    A.workOperations=0; A.workDeadline=debugprofilestop and debugprofilestop()+1 or 0
    A.workActive=true
    local ok=coroutine.resume(worker)
    A.workActive=false
    if not ok then
        lastQuickKey=nil; lastSignature=nil; lastPrepared=nil
        worker=nil; A.diagnostics.visualContext="Visual context unavailable; normal export remains active."
    elseif coroutine.status(worker)=="dead" then worker=nil end
end

function V.NextPacket(blocked,recoveryOnly)
    if savedMode then
        -- The exact file snapshot remains the anchor until the next player-controlled reload.
        -- Repeat only its cumulative changes so late or missed frames recover without resending the file.
        if not savedCurrent or savedCurrent.index>=savedCurrent.count then
            if pendingSaved then savedCurrent=pendingSaved; pendingSaved=nil end
            if savedCurrent then savedCurrent.index=0 end
        end
        if not savedCurrent or time()-savedCurrent.observedAt>360 then return nil end
        return V.EncodeTransfer(savedCurrent,blocked)
    end
    if not current or current.index>=current.count then
        if current then
            current.cycles=(current.cycles or 0)+1
            -- Keep changes on the previous validated baseline while its replacement is first transmitted.
            if recoveryOnly and stableBase~=current then
                stableBase=current; savedBase=nil; changed=nil; pendingChanged=nil; lastQuickKey=nil; lastSignature=nil
            end
        end
        -- A receiver may start late or miss a frame. Send the first full cycle without interleaving,
        -- then repeat the baseline before replacing it so missing pages can be recovered.
        local replace=not current or (current.cycles or 0)>=3
            -- Reserve two seconds inside the receiver's unchanged 360-second limit.
            -- A 330-second cutoff silently denied the third pass to 116-page transfers.
            or time()-current.observedAt+current.count/A.VisualUpdatesPerSecond()>358
        if pending and replace then
            current=pending; pending=nil; urgent=nil; pendingUrgent=nil
            if recoveryOnly then stableBase=stableBase or savedBase or current
            else changed=nil; pendingChanged=nil end
            lastQuickKey=nil; lastSignature=nil
        end
        if current then current.index=0 end
    end
    if not current then return nil end
    if not urgent or urgent.index>=urgent.count then
        if pendingUrgent then urgent=pendingUrgent; pendingUrgent=nil end
    end
    frameSequence=frameSequence+1
    -- Prioritize changed context while reserving progress for the complete recovery baseline.
    -- Large/aging baselines receive every frame to stay within the 360-second source limit.
    local useUrgent=not recoveryOnly and urgent and (current.cycles or 0)>0 and frameSequence%2~=0
        and time()-current.observedAt+(current.count-current.index)*2/A.VisualUpdatesPerSecond()<300
    local selected=useUrgent and urgent or current
    if selected.index>=selected.count then selected.index=0 end
    return V.EncodeTransfer(selected,blocked)
end

function V.EncodeTransfer(selected,blocked)
    local bytes={65,73,67,selected.encoding==1 and 3 or selected.baseHash and 2 or 1,(blocked and 3 or 1)+(selected.baseHash and 4 or 0)}
    local function put(value,count)
        for index=1,count do bytes[#bytes+1]=value%256; value=math.floor(value/256) end
    end
    put(selected.characterHash,4); put(selected.hash,4); put(selected.observedAt,4); put(time(),4)
    put(#selected.encoded,4); put(selected.index,2); put(selected.count,2)
    local part=selected.encoded:sub(selected.index*V.payload+1,(selected.index+1)*V.payload)
    local rate=A.VisualUpdatesPerSecond()
    put(#part,2); put(selected.baseHash or 0,4); put(rate==1 and 0 or rate,1)
    for index=1,#part do bytes[#bytes+1]=part:byte(index) end
    while #bytes<V.bytes-4 do bytes[#bytes+1]=0 end
    local a,b=1,0
    for _,value in ipairs(bytes) do a=(a+value)%65521; b=(b+a)%65521 end
    put(b*65536+a,4); selected.index=selected.index+1
    return bytes
end

function V.NextEventPacket(blocked)
    if not notice or time()-notice.observedAt>360 then return nil end
    notice.index=0
    return V.EncodeTransfer(notice,blocked)
end

function V.NextChangedPacket(blocked)
    if not current and not savedBase then return nil end
    local base=savedBase or stableBase or current
    if questChange and questChange.baseHash~=base.hash then questChange=nil end
    if pendingQuestChange and pendingQuestChange.baseHash~=base.hash then pendingQuestChange=nil end
    if pendingQuestChange and (not questChange or questChange.index>=questChange.count) then
        if not questChange then questTurn=true end
        questChange=pendingQuestChange; pendingQuestChange=nil
    end
    if changed and changed.baseHash~=base.hash then changed=nil end
    if not changed or changed.index>=changed.count then
        if pendingChanged and pendingChanged.baseHash==base.hash then changed=pendingChanged; pendingChanged=nil end
    end
    if questChange and time()-questChange.observedAt>360 then questChange=nil end
    if changed and time()-changed.observedAt>360 then changed=nil end
    -- The next changes page prioritizes compact observations. Alternate afterwards so
    -- repeated changes cannot starve the complete delta; recovery keeps its own channel.
    if questChange and (questTurn or not changed) then
        questTurn=false
        if questChange.index>=questChange.count then questChange.index=0 end
        return V.EncodeTransfer(questChange,blocked)
    end
    questTurn=true
    if not changed then return nil end
    if changed.index>=changed.count then changed.index=0 end
    return V.EncodeTransfer(changed,blocked)
end

function V.CreateDisplay(frame,x,y,channel)
    channel=channel or "recovery"
    local headers,textures={},{}
    local function texture(column,row)
        local cell=frame:CreateTexture(nil,"ARTWORK")
        cell:SetSize(V.cell,V.cell)
        cell:SetPoint("TOPLEFT",frame,"TOPLEFT",x+column*V.cell,-y-row*V.cell)
        return cell
    end
    for index=1,#channelHeaders[channel] do headers[index]=texture(index-1,0) end
    for index=1,V.columns*V.rows do textures[index]=texture((index-1)%V.columns,1+math.floor((index-1)/V.columns)) end
    displays[channel]={headers=headers,textures=textures,colors={},x=x,y=y,frame=frame}
end

function V.DisplayBytes(bytes)
    if not bytes or #bytes~=V.bytes then return bytes end
    -- Omit only known zero padding; retain the original fixed-packet checksum.
    local length=bytes[30]+bytes[31]*256
    local compact={}
    for index=1,36+length do compact[#compact+1]=bytes[index] end
    for index=V.bytes-3,V.bytes do compact[#compact+1]=bytes[index] end
    return compact
end

function V.DisplayRows(bytes)
    if not bytes then return 0 end
    return 1+math.ceil(#V.DisplayBytes(bytes)*8/(V.columns*3))
end

function V.MoveDisplay(channel,y)
    local display=displays[channel]
    if not display or display.y==y then return end
    display.y=y
    for index,texture in ipairs(display.headers) do
        texture:SetPoint("TOPLEFT",display.frame,"TOPLEFT",display.x+(index-1)*V.cell,-y)
    end
    for index,texture in ipairs(display.textures) do
        texture:SetPoint("TOPLEFT",display.frame,"TOPLEFT",display.x+(index-1)%V.columns*V.cell,
            -y-(1+math.floor((index-1)/V.columns))*V.cell)
    end
end

function V.Render(bytes,channel)
    channel=channel or "recovery"
    local display=displays[channel]
    if not display then return end
    local enabled=bytes~=nil
    if not enabled and display.enabled==false then return end
    local headers,textures=display.headers,display.textures
    if display.enabled~=enabled then
        for index,color in ipairs(channelHeaders[channel]) do
            headers[index]:SetColorTexture(bytes and color[1]/255 or 0,bytes and color[2]/255 or 0,bytes and color[3]/255 or 0,1)
        end
        display.enabled=enabled
    end
    local bits=A.VisualLocation.DisplayBits(V.DisplayBytes(bytes))
    local visible=math.ceil(#bits/(V.columns*3))*V.columns
    for index=1,#textures do
        local shown=index<=visible
        if display.visible==nil or shown~=(index<=display.visible) then textures[index]:SetShown(shown) end
        if shown or display.colors[index]~=0 then
            local first=(index-1)*3+1
            local red,green,blue=bits[first] or 0,bits[first+1] or 0,bits[first+2] or 0
            local color=red*4+green*2+blue
            if display.colors[index]~=color then
                textures[index]:SetColorTexture(red,green,blue,1)
                display.colors[index]=color
            end
        end
    end
    display.visible=visible
end
