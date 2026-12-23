using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace AzerothAICompanion.Core;

public enum VisualContextEncoding { Lzw, Zlib }

/// <summary>Bounded local display pages. Checksums detect errors, not a trusted sender.</summary>
public sealed record VisualContextPacket(uint CharacterHash, uint TransferHash, long ObservedAt, long EmittedAt,
    int TotalBytes, ushort PageIndex, ushort PageCount, byte[] Payload, bool Blocked, bool IsDelta=false, uint BaseHash=0, int UpdatesPerSecond=1,
    VisualContextEncoding Encoding=VisualContextEncoding.Lzw)
{
    public const int PayloadBytes = 1024, HeaderBytes = 36, ByteCount = HeaderBytes + PayloadBytes + 4;
    public const int MaximumCompressedBytes = 262144, Columns = 96, Rows = 8;
    public bool Valid => Encoding is VisualContextEncoding.Lzw or VisualContextEncoding.Zlib && UpdatesPerSecond is >=1 and <=5 && TotalBytes is > 0 and <= MaximumCompressedBytes && PageCount == (TotalBytes + PayloadBytes - 1) / PayloadBytes
        && PageIndex < PageCount && Payload.Length == Math.Min(PayloadBytes, TotalBytes - PageIndex * PayloadBytes)
        && ObservedAt is > 0 and <= uint.MaxValue && EmittedAt is > 0 and <= uint.MaxValue;
    public bool Fresh(long now) => Valid && now - EmittedAt is >= -2 and <= 3 && EmittedAt - ObservedAt is >= -2 and <= 360;
    public byte[] Encode()
    {
        if (!Valid) throw new ArgumentException("Invalid context display page.");
        var bytes = new byte[ByteCount]; bytes[0] = 65; bytes[1] = 73; bytes[2] = 67; bytes[3] = Encoding==VisualContextEncoding.Zlib?(byte)3:IsDelta?(byte)2:(byte)1;
        bytes[4]=(byte)(1|(Blocked?2:0)|(IsDelta?4:0));
        void Put(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at), value);
        Put(5, CharacterHash); Put(9, TransferHash); Put(13, (uint)ObservedAt); Put(17, (uint)EmittedAt); Put(21, (uint)TotalBytes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(25), PageIndex); BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(27), PageCount);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(29), (ushort)Payload.Length); Payload.CopyTo(bytes, HeaderBytes);
        if(IsDelta) Put(31,BaseHash);
        bytes[35]=UpdatesPerSecond==1?(byte)0:(byte)UpdatesPerSecond;
        Put(ByteCount - 4, VisualLocationPacket.Checksum(bytes.AsSpan(0, ByteCount - 4))); return bytes;
    }
    public static VisualContextPacket? Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != ByteCount || bytes[0] != 65 || bytes[1] != 73 || bytes[2] != 67
            || !(bytes[3]==1 && bytes[4] is 1 or 3 || bytes[3]==2 && bytes[4] is 5 or 7 || bytes[3]==3 && bytes[4] is 1 or 3 or 5 or 7)
            || ((bytes[4]&4)==0 && bytes.Slice(31,4).IndexOfAnyExcept((byte)0)>=0) || bytes[35]>5
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[^4..]) != VisualLocationPacket.Checksum(bytes[..^4])) return null;
        var total = Read(bytes, 21); var length = BinaryPrimitives.ReadUInt16LittleEndian(bytes[29..]);
        if (total > MaximumCompressedBytes || length > PayloadBytes || bytes.Slice(HeaderBytes + length, PayloadBytes - length).IndexOfAnyExcept((byte)0) >= 0) return null;
        var packet = new VisualContextPacket(Read(bytes, 5), Read(bytes, 9), Read(bytes, 13), Read(bytes, 17), (int)total,
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[25..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[27..]),
            bytes.Slice(HeaderBytes, length).ToArray(), (bytes[4]&2)!=0,(bytes[4]&4)!=0,(bytes[4]&4)!=0?Read(bytes,31):0,bytes[35]==0?1:bytes[35],
            bytes[3]==3?VisualContextEncoding.Zlib:VisualContextEncoding.Lzw);
        return packet.Valid ? packet : null;
    }
    private static uint Read(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(at, 4));
}

public static class VisualContextCompression
{
    public static byte[] Encode(ReadOnlySpan<byte> data,VisualContextEncoding encoding)
    {
        if(encoding==VisualContextEncoding.Lzw)return Encode(data);
        if(encoding!=VisualContextEncoding.Zlib || data.Length is 0 or >Protocol.MaximumExchangeBytes)
            throw new ProtocolException("Invalid context compression input.");
        using var output=new MemoryStream();
        using(var compressor=new System.IO.Compression.ZLibStream(output,System.IO.Compression.CompressionLevel.Fastest,true))compressor.Write(data);
        return output.ToArray();
    }
    public static byte[] Encode(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0 || data.Length > Protocol.MaximumExchangeBytes) throw new ProtocolException("Invalid context compression size.");
        var dictionary = new Dictionary<int, int>(); var next = 256; var prefix = (int)data[0]; var output = new List<byte>();
        void Emit(int code) { output.Add((byte)code); output.Add((byte)(code >> 8)); }
        foreach (var value in data[1..])
        {
            var key = prefix * 256 + value;
            if (dictionary.TryGetValue(key, out var code)) prefix = code;
            else { Emit(prefix); if (next < 65536) dictionary[key] = next++; prefix = value; }
        }
        Emit(prefix); return output.ToArray();
    }
    public static byte[] Decode(ReadOnlySpan<byte> data,VisualContextEncoding encoding=VisualContextEncoding.Lzw)
    {
        if(encoding==VisualContextEncoding.Zlib)
        {
            if(data.Length is <6 or >VisualContextPacket.MaximumCompressedBytes || (data[0]&15)!=8 || (data[0]>>4)>7
                || ((data[0]<<8)+data[1])%31!=0 || (data[1]&32)!=0)
                throw new ProtocolException("Invalid zlib context header.");
            try
            {
                using var input=new MemoryStream(data.ToArray(),false);
                using var decompressor=new System.IO.Compression.ZLibStream(input,System.IO.Compression.CompressionMode.Decompress);
                using var restored=new MemoryStream();
                var buffer=new byte[8192];int count;
                while((count=decompressor.Read(buffer))>0)
                {
                    if(restored.Length+count>Protocol.MaximumExchangeBytes)throw new ProtocolException("Decompressed context exceeds 2 MB.");
                    restored.Write(buffer,0,count);
                }
                var result=restored.ToArray();
                if(result.Length==0 || BinaryPrimitives.ReadUInt32BigEndian(data[^4..])!=VisualLocationPacket.Checksum(result))
                    throw new ProtocolException("Invalid zlib context checksum.");
                return result;
            }
            catch(System.IO.InvalidDataException){throw new ProtocolException("Invalid zlib context stream.");}
        }
        if(encoding!=VisualContextEncoding.Lzw)throw new ProtocolException("Unknown context compression encoding.");
        if (data.Length == 0 || data.Length % 2 != 0 || data.Length > VisualContextPacket.MaximumCompressedBytes)
            throw new ProtocolException("Invalid compressed context size.");
        var prefix = new int[65536]; var suffix = new byte[65536]; var stack = new byte[65536];
        for (var i = 0; i < 256; i++) { prefix[i] = -1; suffix[i] = (byte)i; }
        using var output = new MemoryStream(); var next = 256;
        byte Write(int code)
        {
            var size = 0;
            while (code >= 0)
            {
                if (code >= next || size == stack.Length) throw new ProtocolException("Invalid context compression code.");
                stack[size++] = suffix[code]; code = prefix[code];
            }
            if (output.Length + size > Protocol.MaximumExchangeBytes) throw new ProtocolException("Decompressed context exceeds 2 MB.");
            var first = stack[size - 1]; for (var i = size - 1; i >= 0; i--) output.WriteByte(stack[i]); return first;
        }
        var previous = (int)BinaryPrimitives.ReadUInt16LittleEndian(data); if (previous > 255) throw new ProtocolException("Invalid initial context code.");
        var firstByte = Write(previous);
        for (var at = 2; at < data.Length; at += 2)
        {
            var code = (int)BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
            if (code == next)
            {
                firstByte = Write(previous);
                if (output.Length >= Protocol.MaximumExchangeBytes) throw new ProtocolException("Decompressed context exceeds 2 MB.");
                output.WriteByte(firstByte);
            }
            else firstByte = Write(code);
            if (next < 65536) { prefix[next] = previous; suffix[next] = firstByte; next++; }
            previous = code;
        }
        return output.ToArray();
    }
}

public sealed class VisualContextAssembler(TimeProvider clock)
{
    private sealed record Transfer(VisualContextPacket Header,byte[]?[] Pages);
    private readonly Dictionary<(uint,uint,long,bool),Transfer> streams=[];
    private readonly Dictionary<(string,uint),ObservationExport> bases=[];
    private readonly HashSet<(string,uint)> savedBases=[];
    private readonly Dictionary<(string,uint,long), (VisualContextPacket Header,string Json)> waiting=[];
    private readonly HashSet<(uint,uint,long,bool)> completed=[];
    private readonly Dictionary<string,long> latest=[];
    private Transfer? active;
    private VisualContextPacket? recovery;
    public string LastRejection { get; private set; } = "";
    public int RecoveryReceivedPages => recovery is null ? 0
        : completed.Contains((recovery.CharacterHash,recovery.TransferHash,recovery.ObservedAt,recovery.IsDelta)) ? recovery.PageCount
        : streams.TryGetValue((recovery.CharacterHash,recovery.TransferHash,recovery.ObservedAt,recovery.IsDelta),out var stream)
            ? stream.Pages.Count(p=>p is not null) : 0;
    public int RecoveryPageCount => recovery?.PageCount??0;
    public string RecoveryProgress => recovery is null ? "No recovery packet received."
        : $"{(recovery.IsDelta?"SavedVariables updates":"Recovery")} {RecoveryReceivedPages}/{recovery.PageCount}; frame {recovery.PageIndex+1}/{recovery.PageCount}; source age {clock.GetUtcNow().ToUnixTimeSeconds()-recovery.ObservedAt}s; transfer {recovery.TransferHash:x8}"
            +(streams.TryGetValue((recovery.CharacterHash,recovery.TransferHash,recovery.ObservedAt,recovery.IsDelta),out var stream)
                ? "; missing "+string.Join(",",stream.Pages.Select((p,i)=>(p,i)).Where(p=>p.p is null).Take(12).Select(p=>p.i+1)) : "")+".";
    public int ReceivedPages => active?.Pages.Count(p=>p is not null)??0;
    public int PageCount => active?.Pages.Length??0;
    public void Clear() {streams.Clear(); bases.Clear(); savedBases.Clear(); waiting.Clear(); completed.Clear(); latest.Clear(); active=null; recovery=null;LastRejection="";}
    public void ClearSavedSnapshots()
    {
        foreach (var key in savedBases) bases.Remove(key);
        savedBases.Clear();
    }
    public ObservationExport? SeedSavedSnapshot(string json)
    {
        // Hash the exact validated file payload, not a reserialized or partially assembled snapshot.
        // This is a local baseline only; seeding alone never creates an event or refresh request.
        var export=ObservationProtocol.Read(json);
        var now=clock.GetUtcNow().ToUnixTimeSeconds();
        if(now-export.ObservedAt < -2) return null;
        // A file is an exact structural anchor, not a fresh observation. Only a fresh,
        // fully validated delta can reconstruct new context from an older saved file.
        var restored=RegisterBaseline(export,VisualLocationPacket.Checksum(Encoding.UTF8.GetBytes(json)),true);
        if(ReferenceEquals(restored,export) || latest.TryGetValue(restored.CharacterId,out var at) && restored.ObservedAt<at) return null;
        latest[restored.CharacterId]=restored.ObservedAt;
        return restored;
    }
    private ObservationExport RegisterBaseline(ObservationExport export,uint hash,bool saved=false)
    {
        var key=(export.CharacterId,hash);
        if(saved)
            foreach(var previous in savedBases.Where(p=>p.Item1==export.CharacterId && p!=key).ToArray())
            {savedBases.Remove(previous);bases.Remove(previous);}
        if(!bases.ContainsKey(key) && bases.Count>=8)
        {
            var removable=bases.Where(p=>!savedBases.Contains(p.Key)).ToArray();
            var oldest=removable.Length>0?removable.MinBy(p=>p.Value.ObservedAt).Key:bases.MinBy(p=>p.Value.ObservedAt).Key;
            bases.Remove(oldest);savedBases.Remove(oldest);
        }
        bases[key]=export;
        if(saved)savedBases.Add(key);
        var original=export;
        foreach(var pending in waiting.Where(p=>p.Key.Item1==export.CharacterId && p.Value.Header.BaseHash==hash)
            .OrderBy(p=>p.Value.Header.ObservedAt).ToArray())
        {
            try
            {
                if(clock.GetUtcNow().ToUnixTimeSeconds()-pending.Value.Header.ObservedAt is < -2 or > 360)
                {waiting.Remove(pending.Key);continue;}
                var reconstructed=VisualContextDelta.Apply(pending.Value.Json,original,savedBases.Contains(key));
                // Deliver the complete baseline first. A repeated compact bundle can then
                // update selected sections in that session without masking the baseline.
                if(reconstructed.IsPartialChange) continue;
                waiting.Remove(pending.Key);
                if(reconstructed.CharacterId==export.CharacterId && reconstructed.ObservedAt==pending.Value.Header.ObservedAt)
                {
                    if(reconstructed.ObservedAt>export.ObservedAt || reconstructed.ObservedAt==export.ObservedAt && reconstructed.CollectorRevision>=export.CollectorRevision) export=reconstructed;
                    completed.Add((pending.Value.Header.CharacterHash,pending.Value.Header.TransferHash,pending.Value.Header.ObservedAt,true));
                }
            }
            catch(Exception error) when(error is ProtocolException or System.Text.Json.JsonException) { waiting.Remove(pending.Key); }
        }
        return export;
    }
    public ObservationExport? Accept(VisualContextPacket packet, IReadOnlyCollection<string> known,bool recoveryChannel=false)
    {
        var now=clock.GetUtcNow().ToUnixTimeSeconds();
        if(!packet.IsDelta || recoveryChannel)recovery=packet;
        if (!packet.Fresh(now)) {LastRejection="Packet expired or invalid.";return null;}
        var matches = known.Where(id => VisualLocationPacket.HashCharacter(id) == packet.CharacterHash).Take(2).ToArray();
        // Only a complete baseline can discover an identity. A location hash or a delta
        // cannot establish a new character, and known hash collisions remain ambiguous.
        if (matches.Length > 1 || matches.Length == 0 && packet.IsDelta) return null;
        var character=matches.SingleOrDefault(); var key=(packet.CharacterHash,packet.TransferHash,packet.ObservedAt,packet.IsDelta);
        foreach(var old in streams.Where(p=>now-p.Value.Header.ObservedAt>360).Select(p=>p.Key).ToArray()) streams.Remove(old);
        foreach(var old in waiting.Where(p=>now-p.Value.Header.ObservedAt>360).Select(p=>p.Key).ToArray()) waiting.Remove(old);
        foreach(var old in bases.Where(p=>!savedBases.Contains(p.Key) && now-p.Value.ObservedAt>360).Select(p=>p.Key).ToArray()) bases.Remove(old);
        if(completed.Contains(key)) return null;
        if(!streams.TryGetValue(key,out var stream))
        {
            if(streams.Count>=4)
            {
                // Every delta needs its complete baseline. Churning partial deltas must never
                // evict recovery pages, or one missed frame can stall all subsequent imports.
                var partialDeltas=streams.Where(p=>p.Value.Header.IsDelta).ToArray();
                if(partialDeltas.Length>0) streams.Remove(partialDeltas.MinBy(p=>p.Value.Header.ObservedAt).Key);
                else if(packet.IsDelta) return null;
                else streams.Remove(streams.MinBy(p=>p.Value.Header.ObservedAt).Key);
            }
            stream=new(packet,new byte[packet.PageCount][]); streams[key]=stream;
        }
        active=stream;
        if(stream.Header.PageCount!=packet.PageCount || stream.Header.TotalBytes!=packet.TotalBytes || stream.Header.BaseHash!=packet.BaseHash || stream.Header.Encoding!=packet.Encoding) return null;
        stream.Pages[packet.PageIndex]=packet.Payload;
        if(ReceivedPages!=PageCount) return null;
        var bytes=stream.Pages.SelectMany(p=>p!).ToArray(); streams.Remove(key); active=null;
        if(bytes.Length!=packet.TotalBytes || VisualLocationPacket.Checksum(bytes)!=packet.TransferHash)
        {LastRejection="Complete transfer checksum mismatch.";return null;}
        try
        {
            var json=new UTF8Encoding(false,true).GetString(VisualContextCompression.Decode(bytes,packet.Encoding));
            ObservationExport? export;
            if(packet.IsDelta)
            {
                if(!bases.TryGetValue((character!,packet.BaseHash),out var baseline))
                {
                    if(waiting.Count>=4) waiting.Remove(waiting.MinBy(p=>p.Value.Header.ObservedAt).Key);
                    waiting[(character!,packet.TransferHash,packet.ObservedAt)]=(packet,json);
                    LastRejection="Updates are waiting for the exact matching SavedVariables baseline; no context was applied.";
                    return null;
                }
                export=VisualContextDelta.Apply(json,baseline,savedBases.Contains((character!,packet.BaseHash)));
                waiting.Remove((character!,packet.TransferHash,packet.ObservedAt));
            }
            else
            {
                export=ObservationProtocol.Read(json);
                if(character is null && !GameProduct.IsPlayer(export.CharacterId)
                    || VisualLocationPacket.HashCharacter(export.CharacterId)!=packet.CharacterHash
                    || character is not null && export.CharacterId!=character || export.ObservedAt!=packet.ObservedAt) return null;
                character=export.CharacterId;
                export=RegisterBaseline(export,packet.TransferHash);
            }
            if(export.CharacterId!=character || packet.IsDelta && export.ObservedAt!=packet.ObservedAt) return null;
            if(completed.Count>=64) completed.Clear(); completed.Add(key);
            if(latest.TryGetValue(character,out var at) && export.ObservedAt<at) return null;
            if(!export.IsPartialChange) latest[character]=export.ObservedAt;
            LastRejection="";
            return export;
        }
        catch (Exception error) when (error is ProtocolException or System.Text.Json.JsonException or DecoderFallbackException)
        {LastRejection="Complete transfer rejected: "+error.GetType().Name+".";return null;}
    }
}

public sealed record VisualContextDelta(int SchemaVersion,string Type,string CharacterId,string SessionId,string ExportId,
    string BaseExportId,long ObservedAt,Dictionary<string,ObservedSection> Sections,List<string> RemovedSections,
    List<GameplayEvent> Events,bool Blocked,bool ReplaceMap=false,ObservedSection? Map=null,
    bool ReplaceDiagnostics=false,ObservedSection? Diagnostics=null,long CollectorRevision=0,
    Dictionary<string,List<VisualContextPatch>>? SectionPatches=null)
{
    public static ObservationExport Apply(string json,ObservationExport baseline,bool savedBaseline=false)
    {
        var delta=System.Text.Json.JsonSerializer.Deserialize<VisualContextDelta>(json,Protocol.Json)
            ??throw new ProtocolException("Invalid visual delta.");
        var questChange=delta.SchemaVersion==5 && delta.Type=="quest-change";
        var sectionChange=delta.SchemaVersion==6 && delta.Type=="section-change";
        var savedChange=delta.SchemaVersion is 7 or 8 && delta.Type=="saved-delta" && savedBaseline;
        if(!(delta.SchemaVersion==3 && delta.Type=="delta" || questChange || sectionChange || savedChange) || delta.BaseExportId!=baseline.ExportId
            || delta.CharacterId!=baseline.CharacterId || delta.SessionId!=baseline.SessionId || delta.ObservedAt<baseline.ObservedAt
            || delta.Sections is null || delta.Sections.Count>100 || delta.RemovedSections is null || delta.RemovedSections.Count>100
            || delta.Events is null || delta.Events.Count>10000 || delta.Events.Any(e=>e is null)
            || delta.Events.Any(e=>e.Sequence<=(baseline.Events.Count==0?0:baseline.Events.Max(b=>b.Sequence)))
            || delta.Events.Select(e=>e.Sequence).Distinct().Count()!=delta.Events.Count)
            throw new ProtocolException("Visual delta does not match its complete baseline.");
        if(questChange && (delta.CollectorRevision<=baseline.CollectorRevision || delta.CollectorRevision<=0
            || delta.Sections.Count!=1 || !delta.Sections.ContainsKey("quests") || delta.RemovedSections.Count!=0
            || delta.ReplaceMap || delta.Map is not null || delta.ReplaceDiagnostics || delta.Diagnostics is not null
            || delta.Events.Count==0 || delta.Events.Any(e=>!PriorityScheduling.IsQuestChange(e.Kind))))
            throw new ProtocolException("Invalid compact quest delta.");
        if(sectionChange && (delta.CollectorRevision<=baseline.CollectorRevision || delta.CollectorRevision<=0
            || delta.Sections.Count==0 || delta.RemovedSections.Count!=0 || delta.ReplaceMap || delta.Map is not null
            || delta.ReplaceDiagnostics || delta.Diagnostics is not null))
            throw new ProtocolException("Invalid compact section delta.");
        if(savedChange && (delta.CollectorRevision<=baseline.CollectorRevision || delta.CollectorRevision<=0))
            throw new ProtocolException("Invalid SavedVariables change revision.");
        if(delta.SectionPatches is not null && (delta.SchemaVersion!=8 || !savedChange
            || delta.SectionPatches.Count>100 || delta.SectionPatches.Values.Any(p=>p is null)
            || delta.SectionPatches.Values.Sum(p=>p.Count)>4096))
            throw new ProtocolException("Invalid SavedVariables section patches.");
        var sections=new Dictionary<string,ObservedSection>(baseline.Sections);
        if(savedChange && !sections.ContainsKey("zone") && baseline.Telemetry?.Data is {} zone)
            sections["zone"]=new(baseline.Telemetry.Status,baseline.Telemetry.ObservedAt,
                new(){["zone"]=zone["zone"]?.DeepClone(),["subzone"]=zone["subzone"]?.DeepClone(),
                    ["mapId"]=zone["mapId"]?.DeepClone(),["minimapMapId"]=zone["minimapMapId"]?.DeepClone(),["hearthstone"]=zone["hearthstone"]?.DeepClone()});
        foreach(var name in delta.RemovedSections) {if(string.IsNullOrWhiteSpace(name)) throw new ProtocolException("Invalid removed section."); sections.Remove(name);}
        foreach(var pair in delta.Sections) sections[pair.Key]=pair.Value;
        foreach(var pair in delta.SectionPatches ?? [])
        {
            if(string.IsNullOrWhiteSpace(pair.Key) || delta.Sections.ContainsKey(pair.Key)
                || delta.RemovedSections.Contains(pair.Key) || !sections.TryGetValue(pair.Key,out var original))
                throw new ProtocolException("Section patch does not match the saved section.");
            sections[pair.Key]=VisualContextPatch.Apply(original,pair.Value);
        }
        var export=new ObservationExport(2,delta.CharacterId,delta.SessionId,delta.ExportId,delta.ObservedAt,sections,
            baseline.Events.Concat(delta.Events).OrderBy(e=>e.Sequence).TakeLast(10000).ToList(),null,delta.Blocked,
            delta.ReplaceMap?delta.Map:baseline.Map,delta.ReplaceDiagnostics?delta.Diagnostics:baseline.Diagnostics,delta.CollectorRevision);
        var validated=ObservationProtocol.Read(System.Text.Json.JsonSerializer.Serialize(export,Protocol.Json));
        return questChange ? validated with { Events=delta.Events, IsQuestChange=true }
            : sectionChange ? validated with { Events=delta.Events, ChangedSections=delta.Sections.Keys.ToArray() } : validated;
    }
}

/// <summary>Bounded value replacements/removals against one exact SavedVariables section.</summary>
public sealed record VisualContextPatch(string[] Path,bool Remove=false,System.Text.Json.Nodes.JsonNode? Value=null)
{
    public static ObservedSection Apply(ObservedSection original,List<VisualContextPatch> changes)
    {
        if(changes.Count is 0 or >1024) throw new ProtocolException("Invalid section patch size.");
        var section=System.Text.Json.JsonSerializer.SerializeToNode(original,Protocol.Json)!;
        var paths=new HashSet<string>(StringComparer.Ordinal);
        foreach(var change in changes)
        {
            if(change is null || change.Path is null || change.Path.Length is 0 or >32
                || change.Path.Any(p=>p is null || p.Length>200)
                || change.Path[0] is not ("status" or "observedAt" or "data" or "diagnostic")
                || change.Remove && change.Value is not null
                || !paths.Add(System.Text.Json.JsonSerializer.Serialize(change.Path)))
                throw new ProtocolException("Invalid section patch path.");
            var parent=section;
            for(var index=0;index<change.Path.Length-1;index++)
                parent=Child(parent,change.Path[index]) ?? throw new ProtocolException("Missing section patch parent.");
            var key=change.Path[^1];
            if(parent is System.Text.Json.Nodes.JsonObject obj)
            {
                if(change.Remove)
                {
                    if(!obj.Remove(key)) throw new ProtocolException("Missing section patch property.");
                }
                else obj[key]=change.Value?.DeepClone();
            }
            else if(parent is System.Text.Json.Nodes.JsonArray array && Index(key,array.Count) is int item && !change.Remove)
                array[item]=change.Value?.DeepClone();
            else throw new ProtocolException("Invalid section patch target.");
        }
        return section.Deserialize<ObservedSection>(Protocol.Json) ?? throw new ProtocolException("Invalid patched section.");
    }
    private static System.Text.Json.Nodes.JsonNode? Child(System.Text.Json.Nodes.JsonNode parent,string key) => parent switch
    {
        System.Text.Json.Nodes.JsonObject obj => obj[key],
        System.Text.Json.Nodes.JsonArray array when Index(key,array.Count) is int item => array[item],
        _ => throw new ProtocolException("Invalid section patch parent.")
    };
    private static int? Index(string key,int count) => int.TryParse(key,System.Globalization.NumberStyles.None,
        System.Globalization.CultureInfo.InvariantCulture,out var item) && item>=0 && item<count
        && item.ToString(System.Globalization.CultureInfo.InvariantCulture)==key ? item : null;
}
