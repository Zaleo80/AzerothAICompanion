using System;
using System.IO;

// Offline conversion of the opaque BC1 base layer in the pinned Retail map tables.
// Only the largest mip level is used. Never pass a source file to the game.
public static class RetailMapTile
{
    static int Channel(int v, int maximum) => (v * 255 + maximum / 2) / maximum;

    static int Rgb(int color) => (Channel(color >> 11, 31) << 16)
        | (Channel((color >> 5) & 63, 63) << 8) | Channel(color & 31, 31);

    static int Mix(int a, int b, int weight)
    {
        int result = 0;
        for (int shift = 0; shift <= 16; shift += 8)
            result |= ((((a >> shift) & 255) * weight + ((b >> shift) & 255)) / (weight + 1)) << shift;
        return result;
    }

    public static int[] Decode(byte[] data)
    {
        if (data.Length < 1172 || data.Length > 2097152 || BitConverter.ToUInt32(data,0) != 0x32504C42
            || BitConverter.ToInt32(data,4) != 1 || data[8] != 2 || data[9] > 1 || data[10] != 0
            || BitConverter.ToInt32(data,12) != 256 || BitConverter.ToInt32(data,16) != 256
            || BitConverter.ToInt32(data,84) != 32768)
            throw new InvalidDataException("Unexpected Retail base tile encoding.");
        int offset = BitConverter.ToInt32(data,20);
        if (offset < 1172 || offset > data.Length-32768) throw new InvalidDataException("Invalid mip level.");
        var pixels = new int[256*256];
        var colors = new int[4];
        for (int y = 0; y < 256; y += 4)
        for (int x = 0; x < 256; x += 4, offset += 8)
        {
            int a = BitConverter.ToUInt16(data,offset), b = BitConverter.ToUInt16(data,offset+2);
            colors[0] = Rgb(a);
            colors[1] = Rgb(b);
            colors[2] = Mix(colors[0],colors[1],a > b ? 2 : 1);
            colors[3] = a > b ? Mix(colors[1],colors[0],2) : 0;
            uint indices = BitConverter.ToUInt32(data,offset+4);
            for (int i = 0; i < 16; i++, indices >>= 2)
                pixels[(y+i/4)*256+x+i%4] = colors[indices & 3] | unchecked((int)0xff000000);
        }
        return pixels;
    }
}
