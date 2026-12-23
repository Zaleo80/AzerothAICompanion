using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class VisualPixels
{
    private readonly byte[] bytes;
    private readonly int stride;
    internal int Width { get; }
    internal int Height { get; }
    internal VisualPixels(Bitmap image)
    {
        Width = image.Width; Height = image.Height;
        var data = image.LockBits(new Rectangle(0, 0, Width, Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            if (data.Stride <= 0) throw new ArgumentException("Unsupported capture stride.");
            stride = data.Stride; bytes = new byte[stride * Height]; Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        }
        finally { image.UnlockBits(data); }
    }
    internal Color GetPixel(int x, int y)
    { var at = y * stride + x * 4; return Color.FromArgb(bytes[at + 2], bytes[at + 1], bytes[at]); }
}

internal enum VisualContextChannel { Recovery, Changes, Event }

internal static class VisualContextStripCodec
{
    private static int BinaryChannel(VisualContextChannel channel)=>channel==VisualContextChannel.Changes?2:channel==VisualContextChannel.Event?3:1;
    internal static Bitmap RenderBinaryFixture(VisualContextPacket packet,double cell=1,VisualContextChannel channel=VisualContextChannel.Recovery)=>
        VisualBinaryStrip.Render(packet.Encode(),VisualBinaryStrip.ContextColumns,VisualBinaryStrip.ContextRows,cell,VisualBinaryStrip.Header(BinaryChannel(channel)));
    internal static Bitmap RenderCompactFixture(VisualContextPacket packet,double cell=1,VisualContextChannel channel=VisualContextChannel.Recovery)
    {
        var bytes=VisualBinaryStrip.Compact(packet.Encode());
        var rows=(bytes.Length*8+VisualBinaryStrip.ContextColumns*3-1)/(VisualBinaryStrip.ContextColumns*3);
        return VisualBinaryStrip.Render(bytes,VisualBinaryStrip.ContextColumns,rows,cell,VisualBinaryStrip.CompactHeader(BinaryChannel(channel)));
    }
    private static readonly Color[] Header = [Color.FromArgb(34, 170, 238), Color.FromArgb(238, 102, 51), Color.FromArgb(119, 238, 51)];
    private static Color[] HeaderFor(VisualContextChannel channel) => channel switch
    {
        VisualContextChannel.Changes => [Color.FromArgb(170,51,238),Color.FromArgb(51,238,170),Color.FromArgb(238,170,51)],
        VisualContextChannel.Event => [Color.FromArgb(238,51,119),Color.FromArgb(51,119,238),Color.FromArgb(170,238,51)],
        _ => Header
    };
    internal static Bitmap RenderFixture(VisualContextPacket packet, double cell = 2.5, VisualContextChannel channel = VisualContextChannel.Recovery)
    {
        var header = HeaderFor(channel);
        var image = new Bitmap((int)Math.Ceiling(VisualContextPacket.Columns * cell) + 4,
            (int)Math.Ceiling((VisualContextPacket.Rows + 1) * cell) + 4);
        using var graphics = Graphics.FromImage(image); graphics.Clear(Color.Black);
        void Fill(Color color, int column, int row)
        { using var brush = new SolidBrush(color); graphics.FillRectangle(brush, (float)(2 + column * cell), (float)(2 + row * cell), (float)cell, (float)cell); }
        for (var i = 0; i < header.Length; i++) Fill(header[i], i, 0);
        var nibbles = packet.Encode().SelectMany(b => new[] { b / 16, b % 16 }).ToArray();
        for (var index = 0; index < VisualContextPacket.Columns * VisualContextPacket.Rows; index++)
        {
            int Value(int at) => at < nibbles.Length ? nibbles[at] * 17 : 0;
            Fill(Color.FromArgb(Value(index * 3), Value(index * 3 + 1), Value(index * 3 + 2)), index % VisualContextPacket.Columns, 1 + index / VisualContextPacket.Columns);
        }
        return image;
    }
    internal static VisualContextPacket? Find(VisualPixels image, VisualContextChannel channel = VisualContextChannel.Recovery)
    {
        VisualGrid? grid=null; return Find(image,channel,ref grid);
    }
    internal static VisualContextPacket? Find(VisualPixels image,VisualContextChannel channel,ref VisualGrid? hint)
    {
        var compactHeader=VisualBinaryStrip.CompactHeader(BinaryChannel(channel));
        if(hint is { Binary:true,Compact:true } compactKnown
            && VisualBinaryStrip.ReadCompact(image,compactKnown,compactHeader) is {} compactBytes
            && VisualContextPacket.Decode(compactBytes) is {} compactCached)return compactCached;
        if(hint is { Binary:false } legacy && VisualStripSampling.Matches(image,legacy,HeaderFor(channel),VisualContextPacket.Columns,VisualContextPacket.Rows+1)
            && At(image,legacy.Left,legacy.Top,legacy.Cell) is {} legacyCached)return legacyCached;
        var binaryHeader=VisualBinaryStrip.Header(BinaryChannel(channel));
        if(hint is { Binary:true,Compact:false } binaryKnown && VisualStripSampling.Matches(image,binaryKnown,binaryHeader,VisualBinaryStrip.ContextColumns,VisualBinaryStrip.ContextRows+1,true)
            && VisualBinaryStrip.Read(image,binaryKnown,VisualBinaryStrip.ContextColumns,VisualContextPacket.ByteCount,binaryHeader) is {} binaryBytes
            && VisualContextPacket.Decode(binaryBytes) is {} binaryCached)return binaryCached;
        for(var y=0;y<=image.Height-2;y++)for(var x=0;x<=image.Width-VisualBinaryStrip.ContextColumns;x++)
        {
            if(!VisualStripSampling.Near(image.GetPixel(x,y),compactHeader[0],true))continue;
            foreach(var candidate in VisualStripSampling.Grids(image,x,y,compactHeader,VisualBinaryStrip.ContextColumns,2,12,true))
            {
                var grid=new VisualGrid(candidate.Left,candidate.Top,candidate.Cell,true,true);
                if(VisualBinaryStrip.ReadCompact(image,grid,compactHeader) is {} bytes
                    && VisualContextPacket.Decode(bytes) is {} packet){hint=grid;return packet;}
            }
        }
        for(var y=0;y<=image.Height-VisualBinaryStrip.ContextRows-1;y++)for(var x=0;x<=image.Width-VisualBinaryStrip.ContextColumns;x++)
        {
            if(!VisualStripSampling.Near(image.GetPixel(x,y),binaryHeader[0],true))continue;
            foreach(var candidate in VisualStripSampling.Grids(image,x,y,binaryHeader,VisualBinaryStrip.ContextColumns,VisualBinaryStrip.ContextRows+1,12,true))
            {
                var grid=new VisualGrid(candidate.Left,candidate.Top,candidate.Cell,true);
                if(VisualBinaryStrip.Read(image,grid,VisualBinaryStrip.ContextColumns,VisualContextPacket.ByteCount,binaryHeader) is {} bytes
                    && VisualContextPacket.Decode(bytes) is {} packet){hint=grid;return packet;}
            }
        }
        var header = HeaderFor(channel);
        if(hint is { Binary:false } known && VisualStripSampling.Matches(image,known,header,VisualContextPacket.Columns,VisualContextPacket.Rows+1)
            && At(image,known.Left,known.Top,known.Cell) is {} cached) return cached;
        hint=null;
        for (var y = 0; y <= image.Height - VisualContextPacket.Rows - 1; y++) for (var x = 0; x <= image.Width - VisualContextPacket.Columns; x++)
        {
            if (!VisualStripSampling.Near(image.GetPixel(x, y), header[0])) continue;
            foreach (var grid in VisualStripSampling.Grids(image, x, y, header,
                VisualContextPacket.Columns, VisualContextPacket.Rows + 1, 12))
            {
                if (At(image,grid.Left,grid.Top,grid.Cell) is { } packet)
                { hint=new(grid.Left,grid.Top,grid.Cell); return packet; }
            }
        }
        return null;
    }
    private static VisualContextPacket? At(VisualPixels image,double left,double top,double cell)
    {
        var bytes=new byte[VisualContextPacket.ByteCount];
        for(var nibble=0;nibble<bytes.Length*2;nibble++)
        {
            var index=nibble/3;
            var pixel=image.GetPixel((int)(left+(index%VisualContextPacket.Columns+.5)*cell),
                (int)(top+(1+index/VisualContextPacket.Columns+.5)*cell));
            var value=nibble%3==0?pixel.R:nibble%3==1?pixel.G:pixel.B;
            var quantized=Math.Clamp((value+8)/17,0,15);
            if(Math.Abs(value-quantized*17)>5)return null;
            if(nibble%2==0)bytes[nibble/2]=(byte)(quantized*16);else bytes[nibble/2]+=(byte)quantized;
        }
        return VisualContextPacket.Decode(bytes);
    }
}
