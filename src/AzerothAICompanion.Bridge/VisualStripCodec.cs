using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal static class VisualStripCodec
{
    private static readonly Color[] Header = [Color.FromArgb(51, 221, 153), Color.FromArgb(221, 68, 204), Color.FromArgb(238, 204, 34)];
    internal static Bitmap RenderBinaryFixture(VisualLocationPacket packet,double cell=2) =>
        VisualBinaryStrip.Render(packet.Encode(),packet.Corpse is null ? VisualBinaryStrip.LocationColumns : VisualBinaryStrip.CorpseColumns,1,cell,VisualBinaryStrip.Header(0));
    internal static Bitmap RenderFixture(VisualLocationPacket packet, double cell = VisualLocationPacket.DefaultCellSize)
    {
        var image = new Bitmap((int)Math.Ceiling(VisualLocationPacket.DataCells * cell) + 4, (int)Math.Ceiling(cell * 2) + 4);
        using var graphics = Graphics.FromImage(image); graphics.Clear(Color.Black);
        for (var i = 0; i < Header.Length; i++)
        { using var brush = new SolidBrush(Header[i]); graphics.FillRectangle(brush, (float)(2 + i * cell), 2, (float)cell, (float)cell); }
        var nibbles = packet.Encode().SelectMany(b => new[] { b / 16, b % 16 }).ToArray();
        for (var i = 0; i < VisualLocationPacket.DataCells; i++)
        {
            using var brush = new SolidBrush(Color.FromArgb(nibbles[i * 3] * 17, nibbles[i * 3 + 1] * 17, nibbles[i * 3 + 2] * 17));
            graphics.FillRectangle(brush, (float)(2 + i * cell), (float)(2 + cell), (float)cell, (float)cell);
        }
        return image;
    }
    internal static VisualLocationPacket? Find(Bitmap image) => Find(new VisualPixels(image));
    internal static VisualLocationPacket? Find(VisualPixels image)
    {
        VisualGrid? grid=null; return Find(image,ref grid);
    }
    internal static VisualLocationPacket? Find(VisualPixels image,ref VisualGrid? hint)
    {
        if(hint is { Binary:false } legacy && VisualStripSampling.Matches(image,legacy,Header,VisualLocationPacket.DataCells,2)
            && At(image,legacy.Left,legacy.Top,legacy.Cell) is {} legacyCached)return legacyCached;
        var binaryHeader=VisualBinaryStrip.Header(0);
        VisualLocationPacket? ReadLocation(VisualGrid grid)
        {
            var bytes=VisualBinaryStrip.Read(image,grid,VisualBinaryStrip.LocationColumns,VisualLocationPacket.ByteCount,binaryHeader);
            if (bytes is null) return null;
            if (bytes[3]==2 && (bytes[4]&4)!=0)
                bytes=VisualBinaryStrip.Read(image,grid,VisualBinaryStrip.CorpseColumns,VisualLocationPacket.CorpseByteCount,binaryHeader);
            return VisualLocationPacket.Decode(bytes);
        }
        if(hint is { Binary:true } binaryKnown && VisualStripSampling.Matches(image,binaryKnown,binaryHeader,VisualBinaryStrip.LocationColumns,2,true)
            && ReadLocation(binaryKnown) is {} binaryCached)return binaryCached;
        for(var y=0;y<=image.Height-2;y++)for(var x=0;x<=image.Width-VisualBinaryStrip.LocationColumns;x++)
        {
            if(!VisualStripSampling.Near(image.GetPixel(x,y),binaryHeader[0],true))continue;
            foreach(var candidate in VisualStripSampling.Grids(image,x,y,binaryHeader,VisualBinaryStrip.LocationColumns,2,32,true))
            {
                var grid=new VisualGrid(candidate.Left,candidate.Top,candidate.Cell,true);
                if(ReadLocation(grid) is {} packet){hint=grid;return packet;}
            }
        }
        if (hint is { Binary:false } known && VisualStripSampling.Matches(image,known,Header,VisualLocationPacket.DataCells,2)
            && At(image,known.Left,known.Top,known.Cell) is { } cached) return cached;
        hint=null;
        for (var y = 0; y <= image.Height - 2; y++)
            for (var x = 0; x <= image.Width - VisualLocationPacket.DataCells; x++)
            {
                if (!VisualStripSampling.Near(image.GetPixel(x, y), Header[0])) continue;
                foreach (var grid in VisualStripSampling.Grids(image, x, y, Header, VisualLocationPacket.DataCells, 2, 32))
                {
                    var packet = At(image, grid.Left, grid.Top, grid.Cell);
                    if (packet is not null) { hint=new(grid.Left,grid.Top,grid.Cell); return packet; }
                }
            }
        return null;
    }
    private static VisualLocationPacket? At(VisualPixels image, double x, double y, double cell)
    {
        var nibbles = new List<byte>(72);
        for (var index = 0; index < VisualLocationPacket.DataCells; index++)
        {
            var center = image.GetPixel((int)(x + (index + .5) * cell), (int)(y + 1.5 * cell));
            foreach (var value in new[] { center.R, center.G, center.B })
            {
                var nibble = (byte)Math.Clamp((value + 8) / 17, 0, 15);
                if (Math.Abs(value - nibble * 17) > 5) return null;
                nibbles.Add(nibble);
            }
        }
        var bytes = new byte[VisualLocationPacket.ByteCount];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)(nibbles[i * 2] * 16 + nibbles[i * 2 + 1]);
        return VisualLocationPacket.Decode(bytes);
    }
}
