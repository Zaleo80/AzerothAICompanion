using System.Buffers.Binary;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed record VisualRow(VisualLocationPacket? Location, VisualContextPacket? Recovery,
    VisualContextPacket? Changes, VisualContextPacket? Event)
{
    internal const int MarkerWidth = 6;
    private static readonly Color[] Marker = [Color.Magenta, Color.Cyan, Color.Yellow, Color.Blue, Color.Red, Color.Lime];

    internal static bool Matches(VisualPixels pixels, int y)
    {
        if (pixels.Width < MarkerWidth) return false;
        // Primaries may have different gains. Compare lit components with
        // unlit ones, without requiring the two lit components to be equal.
        for (int i = 0; i < MarkerWidth; i++)
        {
            var actual = pixels.GetPixel(i,y);
            var expected = Marker[i];
            int low = Math.Max(expected.R == 0 ? actual.R : 0,
                Math.Max(expected.G == 0 ? actual.G : 0, expected.B == 0 ? actual.B : 0));
            int high = Math.Min(expected.R != 0 ? actual.R : 255,
                Math.Min(expected.G != 0 ? actual.G : 255, expected.B != 0 ? actual.B : 255));
            if (high - low < 24) return false;
        }
        return true;
    }

    // Match PackRow's worst-case budget, independently of which channels are active.
    internal static int Depth(int width)
    {
        const int bytes = VisualLocationPacket.CorpseByteCount + 3 * VisualContextPacket.ByteCount + 12;
        for (int bits = 1; bits <= 5; bits++)
            if ((width - MarkerWidth - (1 << bits)) * 3 * bits >= bytes * 8) return bits;
        return 0;
    }

    internal static VisualRow? Decode(VisualPixels image)
    {
        int bits = Depth(image.Width);
        if (bits == 0 || image.Height != 1 || !Matches(image, 0)) return null;
        int levels = 1 << bits;
        // Fit each component independently. Reject clipped or ambiguous calibration.
        var lookup = new int[3,256];
        for (int c = 0; c < 3; c++)
        {
            int start = 0, previous = -256;
            for (int i = 0; i < levels; i++)
            {
                var grey = image.GetPixel(MarkerWidth + i, 0);
                int value = c == 0 ? grey.R : c == 1 ? grey.G : grey.B;
                if (value - previous < 2) return null;
                if (i > 0)
                    while (start <= (previous + value) / 2) lookup[c,start++] = i - 1;
                previous = value;
            }
            while (start < 256) lookup[c,start++] = levels - 1;
        }

        var data = new byte[12 + VisualLocationPacket.CorpseByteCount + 3 * VisualContextPacket.ByteCount];
        int buffer = 0, count = 0, at = 0, needed = 12;
        for (int x = MarkerWidth + levels; at < needed; x++)
        {
            var pixel = image.GetPixel(x, 0);
            int rgb = lookup[0,pixel.R] | (lookup[1,pixel.G] << bits) | (lookup[2,pixel.B] << (2 * bits));
            buffer |= rgb << count;
            count += bits * 3;
            while (count >= 8 && at < needed)
            {
                data[at++] = (byte)(buffer & 255);
                buffer >>= 8;
                count -= 8;
                if (at == 12)
                {
                    if (VisualLocationPacket.Checksum(data.AsSpan(0,8)) != BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8))
                        || Length(0) is not (0 or VisualLocationPacket.ByteCount or VisualLocationPacket.CorpseByteCount)) return null;
                    needed += Length(0);
                    for (int i = 1; i <= 3; i++)
                    {
                        int length = Length(i);
                        if (length != 0 && (length < 41 || length > VisualContextPacket.ByteCount)) return null;
                        needed += length;
                    }
                }
            }
        }

        int Length(int channel) => BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(channel * 2));
        int offset = 12 + Length(0);
        VisualContextPacket? Page(int channel)
        {
            int length = Length(channel);
            if (length == 0) return null;
            var compact = data.AsSpan(offset, length);
            offset += length;
            if (BinaryPrimitives.ReadUInt16LittleEndian(compact[29..]) + 40 != length) return null;
            var full = new byte[VisualContextPacket.ByteCount];
            compact[..^4].CopyTo(full);
            compact[^4..].CopyTo(full.AsSpan(full.Length - 4));
            return VisualContextPacket.Decode(full);
        }
        var result = new VisualRow(Length(0) == 0 ? null : VisualLocationPacket.Decode(data.AsSpan(12, Length(0))),
            Page(1), Page(2), Page(3));
        if ((Length(0) > 0 && result.Location is null) || (Length(1) > 0 && result.Recovery is null)
            || (Length(2) > 0 && result.Changes is null) || (Length(3) > 0 && result.Event is null)
            || needed == 12) return null;
        return result;
    }
}
