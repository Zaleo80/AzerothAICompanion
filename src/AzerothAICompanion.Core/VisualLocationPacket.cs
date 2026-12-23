using System.Buffers.Binary;
using System.Text;

namespace AzerothAICompanion.Core;

public sealed record CorpseLocation(int MapId, MapPoint Position);

/// <summary>Experimental visible-display protocol. Checksum detects damaged frames; it is not authentication.</summary>
public sealed record VisualLocationPacket(uint CharacterHash, int MapId, double X, double Y, double? Facing,
    long ObservedAt, ushort Sequence, int UpdatesPerSecond=1, bool? Dead=null, CorpseLocation? Corpse=null)
{
    public const int ByteCount = 36, CorpseByteCount = 48;
    public const int DataCells = 24;
    public const int DefaultCellSize = 6;
    public const double CoordinateScale = 1_000_000;
    public bool Valid => UpdatesPerSecond is >=1 and <=5 && MapId > 0 && new MapPoint(X, Y).Valid && ObservedAt is > 0 and <= uint.MaxValue
        && (Corpse is null || Dead == true && Corpse is { MapId: > 0, Position.Valid: true } && Corpse.Position != new MapPoint(0,0))
        && (Facing is null || double.IsFinite(Facing.Value) && Facing >= 0 && Facing < Math.PI * 2);

    public bool Fresh(long now) => Valid && now - ObservedAt is >= -2 and <= 3;
    public static uint HashCharacter(string id)
    {
        uint hash = 5381;
        foreach (var b in Encoding.UTF8.GetBytes(id)) hash = unchecked(hash * 33 + b);
        return hash;
    }
    public byte[] Encode()
    {
        if (!Valid) throw new ArgumentException("Invalid visual location packet.");
        var bytes = new byte[Corpse is null ? ByteCount : CorpseByteCount];
        bytes[0] = 65; bytes[1] = 73; bytes[2] = 76; bytes[3] = Dead is null ? (byte)1 : (byte)2;
        bytes[4] = (byte)((Facing is null ? 0 : 1) | (Dead == true ? 2 : 0) | (Corpse is null ? 0 : 4));
        void Put(int offset, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset), value);
        Put(5, (uint)MapId); Put(9, (uint)Math.Floor(X * CoordinateScale + .5)); Put(13, (uint)Math.Floor(Y * CoordinateScale + .5));
        Put(17, (uint)Math.Floor((Facing ?? 0) * CoordinateScale + .5)); Put(21, (uint)ObservedAt); Put(25, CharacterHash);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(29), Sequence);
        bytes[31]=UpdatesPerSecond==1?(byte)0:(byte)UpdatesPerSecond;
        if (Corpse is { } body)
        {
            Put(32, (uint)body.MapId);
            Put(36, (uint)Math.Floor(body.Position.X * CoordinateScale + .5));
            Put(40, (uint)Math.Floor(body.Position.Y * CoordinateScale + .5));
        }
        Put(bytes.Length-4, Checksum(bytes.AsSpan(0, bytes.Length-4)));
        return bytes;
    }
    public static VisualLocationPacket? Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length is not (ByteCount or CorpseByteCount) || bytes[0] != 65 || bytes[1] != 73 || bytes[2] != 76
            || bytes[3] is not (1 or 2) || bytes[4] > (bytes[3] == 1 ? 1 : 7) || bytes[31] > 5
            || ((bytes[4] & 4) != 0) != (bytes.Length == CorpseByteCount)
            || BinaryPrimitives.ReadUInt32LittleEndian(bytes[^4..]) != Checksum(bytes[..^4])) return null;
        CorpseLocation? corpse = bytes.Length == ByteCount ? null : new(BinaryPrimitives.ReadInt32LittleEndian(bytes[32..]),
            new(BinaryPrimitives.ReadUInt32LittleEndian(bytes[36..]) / CoordinateScale,
                BinaryPrimitives.ReadUInt32LittleEndian(bytes[40..]) / CoordinateScale));
        var map = BinaryPrimitives.ReadUInt32LittleEndian(bytes[5..]);
        if (map > int.MaxValue || (bytes[4] & 1) == 0 && BinaryPrimitives.ReadUInt32LittleEndian(bytes[17..]) != 0) return null;
        var packet = new VisualLocationPacket(BinaryPrimitives.ReadUInt32LittleEndian(bytes[25..]), (int)map,
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[9..]) / CoordinateScale,
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[13..]) / CoordinateScale,
            (bytes[4] & 1) == 0 ? null : BinaryPrimitives.ReadUInt32LittleEndian(bytes[17..]) / CoordinateScale,
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[21..]), BinaryPrimitives.ReadUInt16LittleEndian(bytes[29..]),bytes[31]==0?1:bytes[31],
            bytes[3] == 1 ? null : (bytes[4] & 2) != 0, corpse);
        return packet.Valid ? packet : null;
    }
    public static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint a = 1, b = 0;
        foreach (var value in data) { a = (a + value) % 65521; b = (b + a) % 65521; }
        return b * 65536 + a;
    }
}

/// <summary>In-memory location cache. It never triggers AI; an explicit Chat request may capture one fresh position.</summary>
public sealed class VisualLocationCache(TimeProvider clock)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, VisualLocationPacket> positions = new();
    public bool Accept(VisualLocationPacket packet, IReadOnlyCollection<string> characterIds)
    {
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        if (!packet.Fresh(now)) return false;
        var matches = characterIds.Where(id => VisualLocationPacket.HashCharacter(id) == packet.CharacterHash).Take(2).ToArray();
        if (matches.Length != 1) return false;
        var id = matches[0];
        if (positions.TryGetValue(id, out var previous) && previous.Fresh(now))
        {
            var advance = unchecked((ushort)(packet.Sequence - previous.Sequence));
            if (packet.ObservedAt < previous.ObservedAt || advance is 0 or >= 32768) return false;
        }
        positions[id] = packet; return true;
    }
    public VisualLocationPacket? Read(string characterId) => positions.TryGetValue(characterId, out var packet)
        && packet.Fresh(clock.GetUtcNow().ToUnixTimeSeconds()) ? packet : null;
    public void Clear() => positions.Clear();
}
