using System;
using System.IO;

// Offline conversion of opaque BC1 and BC3 base-layer colours in Retail map tables.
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

    public static int[] Decode(byte[] data, int size = 256, bool bottomEdge = false)
    {
        if (data.Length < 1172 || data.Length > 2097152 || BitConverter.ToUInt32(data,0) != 0x32504C42
            || BitConverter.ToInt32(data,4) != 1 || data[8] != 2 || (size != 256 && size != 512)
            || BitConverter.ToInt32(data,12) != size)
            throw new InvalidDataException("Unexpected Retail base tile encoding.");
        int height = BitConverter.ToInt32(data,16);
        if (height != size && !(bottomEdge && size == 256 && height == 128))
            throw new InvalidDataException("Unexpected tile height.");
        bool bc3 = data[9] == 8 && data[10] == 7;
        int length = bc3 ? size * height : size * height / 2;
        if ((!bc3 && (data[9] > 1 || data[10] != 0)) || BitConverter.ToInt32(data,84) != length)
            throw new InvalidDataException("Unexpected block format.");
        int offset = BitConverter.ToInt32(data,20);
        if (offset < 1172 || offset > data.Length-length) throw new InvalidDataException("Invalid mip level.");
        var pixels = new int[size*height];
        var colors = new int[4];
        for (int y = 0; y < height; y += 4)
        for (int x = 0; x < size; x += 4, offset += 8)
        {
            if (bc3) offset += 8; // Base images are flattened to opaque JPEG.
            int a = BitConverter.ToUInt16(data,offset), b = BitConverter.ToUInt16(data,offset+2);
            colors[0] = Rgb(a);
            colors[1] = Rgb(b);
            colors[2] = Mix(colors[0],colors[1],bc3 || a > b ? 2 : 1);
            colors[3] = bc3 || a > b ? Mix(colors[1],colors[0],2) : 0;
            uint indices = BitConverter.ToUInt32(data,offset+4);
            for (int i = 0; i < 16; i++, indices >>= 2)
                pixels[(y+i/4)*size+x+i%4] = colors[indices & 3] | unchecked((int)0xff000000);
        }
        return pixels;
    }
}
