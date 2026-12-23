using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

/// <summary>Brightness-independent display encoding. Payload validation still belongs to the packet codecs.</summary>
internal static class VisualBinaryStrip
{
    internal const int LocationColumns=96, CorpseColumns=VisualLocationPacket.CorpseByteCount*8/3, ContextColumns=192, ContextRows=16;
    internal static Color[] Header(int channel) => channel switch
    {
        1 => [Color.Blue,Color.Red,Color.Lime,Color.Cyan,Color.Magenta,Color.Yellow],
        2 => [Color.Lime,Color.Blue,Color.Red,Color.Cyan,Color.Magenta,Color.Yellow],
        3 => [Color.Lime,Color.Red,Color.Blue,Color.Cyan,Color.Magenta,Color.Yellow],
        _ => [Color.Red,Color.Lime,Color.Blue,Color.Cyan,Color.Magenta,Color.Yellow]
    };

    internal static Color[] CompactHeader(int channel)
    {
        var header=Header(channel);
        return [header[0],header[1],header[2],Color.Magenta,Color.Yellow,Color.Cyan];
    }
    internal static byte[] Compact(byte[] bytes)
    {
        var length=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(29));
        return [..bytes.AsSpan(0,VisualContextPacket.HeaderBytes+length),..bytes.AsSpan(bytes.Length-4)];
    }

    internal static byte[]? ReadCompact(VisualPixels image,VisualGrid grid,Color[] header)
    {
        var prefix=Read(image,grid,ContextColumns,VisualContextPacket.HeaderBytes,header);
        if(prefix is null)return null;
        var length=System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(prefix.AsSpan(29));
        if(length is 0 or >VisualContextPacket.PayloadBytes)return null;
        var compact=Read(image,grid,ContextColumns,VisualContextPacket.HeaderBytes+length+4,header);
        if(compact is null)return null;
        var bytes=new byte[VisualContextPacket.ByteCount];
        compact.AsSpan(0,compact.Length-4).CopyTo(bytes);
        compact.AsSpan(compact.Length-4).CopyTo(bytes.AsSpan(bytes.Length-4));
        return bytes;
    }

    internal static Bitmap Render(byte[] bytes,int columns,int rows,double cell,Color[] header)
    {
        var image=new Bitmap((int)Math.Ceiling(columns*cell)+4,(int)Math.Ceiling((rows+1)*cell)+4);
        using var graphics=Graphics.FromImage(image);graphics.Clear(Color.Black);
        void Fill(Color color,int column,int row)
        {using var brush=new SolidBrush(color);graphics.FillRectangle(brush,(float)(2+column*cell),(float)(2+row*cell),(float)cell,(float)cell);}
        for(var i=0;i<header.Length;i++)Fill(header[i],i,0);
        int Bit(int index)=>index<bytes.Length*8 && (bytes[index/8]&(1<<(7-index%8)))!=0?255:0;
        for(var i=0;i<columns*rows;i++)Fill(Color.FromArgb(Bit(i*3),Bit(i*3+1),Bit(i*3+2)),i%columns,1+i/columns);
        return image;
    }

    internal static byte[]? Read(VisualPixels image,VisualGrid grid,int columns,int count,Color[] header)
    {
        var rows=1+(count*8+columns*3-1)/(columns*3);
        if(!VisualStripSampling.Matches(image,grid,header,columns,rows,true))return null;
        Color At(int column,int row)=>image.GetPixel((int)(grid.Left+(column+.5)*grid.Cell),(int)(grid.Top+(row+.5)*grid.Cell));
        var samples=Enumerable.Range(0,3).Select(i=>At(i,0)).ToArray();
        int[] low=[samples.Min(c=>c.R),samples.Min(c=>c.G),samples.Min(c=>c.B)],
            high=[samples.Max(c=>c.R),samples.Max(c=>c.G),samples.Max(c=>c.B)];
        if(Enumerable.Range(0,3).Any(i=>high[i]-low[i]<24))return null;
        bool Decode(Color color,int channel,out int bit)
        {
            var value=channel==0?color.R:channel==1?color.G:color.B;
            bit=value>(low[channel]+high[channel])/2?1:0;
            return Math.Abs(value-(bit==0?low[channel]:high[channel]))<=Math.Max(5,(high[channel]-low[channel])/8);
        }
        for(var i=0;i<header.Length;i++)for(var c=0;c<3;c++)
            if(!Decode(At(i,0),c,out var bit) || bit!=(c==0?header[i].R:c==1?header[i].G:header[i].B)/255)return null;
        var bytes=new byte[count];
        for(var index=0;index<count*8;index++)
        {
            var cell=index/3;
            if(!Decode(At(cell%columns,1+cell/columns),index%3,out var bit))return null;
            bytes[index/8]|=(byte)(bit<<(7-index%8));
        }
        return bytes;
    }
}
