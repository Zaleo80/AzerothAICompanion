using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace AzerothAICompanion.Bridge;

// BLP2 textures with opaque BC1 blocks. Decode only the requested atlas rectangle.
internal static class BlpMapTexture
{
    internal static Bitmap Decode(ReadOnlySpan<byte> data, Rectangle region)
    {
        if (data.Length < 1172 || !data[..4].SequenceEqual("BLP2"u8) ||
            BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) != 1 ||
            data[8] != 2 || data[9] != 0 || data[10] != 0)
            throw new InvalidDataException("Expected opaque BC1 map artwork.");
        var width = BinaryPrimitives.ReadInt32LittleEndian(data[12..]);
        var height = BinaryPrimitives.ReadInt32LittleEndian(data[16..]);
        var offset = BinaryPrimitives.ReadInt32LittleEndian(data[20..]);
        var length = BinaryPrimitives.ReadInt32LittleEndian(data[84..]);
        if (width is < 4 or > 4096 || height is < 4 or > 4096 || width % 4 != 0 || height % 4 != 0 ||
            offset < 1172 || length != width * height / 2 || offset > data.Length - length ||
            region.Width <= 0 || region.Height <= 0 ||
            region.X < 0 || region.Y < 0 ||
            region.X > width - region.Width || region.Y > height - region.Height)
            throw new InvalidDataException("Invalid BC1 map artwork dimensions.");

        var pixels = new int[region.Width * region.Height];
        Span<int> palette = stackalloc int[4];
        for (var y = region.Top / 4 * 4; y < region.Bottom; y += 4)
        for (var x = region.Left / 4 * 4; x < region.Right; x += 4)
        {
            var block = data.Slice(offset + ((y / 4) * (width / 4) + x / 4) * 8, 8);
            var first = BinaryPrimitives.ReadUInt16LittleEndian(block);
            var second = BinaryPrimitives.ReadUInt16LittleEndian(block[2..]);
            palette[0] = Rgb565(first);
            palette[1] = Rgb565(second);
            if (first > second)
            {
                palette[2] = Blend(palette[0], palette[1], 2, 1);
                palette[3] = Blend(palette[0], palette[1], 1, 2);
            }
            else
            {
                palette[2] = Blend(palette[0], palette[1], 1, 1);
                palette[3] = Color.Black.ToArgb();
            }
            var indices = BinaryPrimitives.ReadUInt32LittleEndian(block[4..]);
            for (var row = Math.Max(y, region.Top); row < Math.Min(y + 4, region.Bottom); row++)
            for (var column = Math.Max(x, region.Left); column < Math.Min(x + 4, region.Right); column++)
            {
                var shift = 2 * ((row - y) * 4 + column - x);
                pixels[(row - region.Top) * region.Width + column - region.Left] =
                    palette[(int)((indices >> shift) & 3)];
            }
        }

        var image = new Bitmap(region.Width, region.Height, PixelFormat.Format32bppArgb);
        var target = image.LockBits(new Rectangle(0, 0, image.Width, image.Height), ImageLockMode.WriteOnly, image.PixelFormat);
        try
        {
            for (var row = 0; row < image.Height; row++)
                Marshal.Copy(pixels, row * image.Width, target.Scan0 + row * target.Stride, image.Width);
        }
        finally { image.UnlockBits(target); }
        return image;
    }

    private static int Rgb565(int color)
    {
        var red = (color >> 11) & 31;
        var green = (color >> 5) & 63;
        var blue = color & 31;
        return Color.FromArgb((red << 3) | (red >> 2), (green << 2) | (green >> 4), (blue << 3) | (blue >> 2)).ToArgb();
    }

    private static int Blend(int first, int second, int firstWeight, int secondWeight)
    {
        int Channel(int shift) =>
            (((first >> shift) & 255) * firstWeight + ((second >> shift) & 255) * secondWeight) /
            (firstWeight + secondWeight);
        return Color.FromArgb(Channel(16), Channel(8), Channel(0)).ToArgb();
    }
}
