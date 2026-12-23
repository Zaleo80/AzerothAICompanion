using SkiaSharp;

namespace AzerothAICompanion.Bridge;

/// <summary>Bundled raster decoder only. No browser, script engine, external runtime or helper process.</summary>
internal static class PublicMapImageCodec
{
    internal static byte[] Convert(byte[] bytes,Rectangle? crop=null,bool world=false)
    {
        if(bytes.Length is 0 or >16*1024*1024)throw new InvalidDataException("Invalid public image size.");
        using var data=SKData.CreateCopy(bytes);using var codec=SKCodec.Create(data)??throw new InvalidDataException("Unsupported public raster image.");
        if(codec.EncodedFormat is not (SKEncodedImageFormat.Webp or SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png)
            ||codec.Info.Width<=0||codec.Info.Height<=0||codec.Info.Width>4096||codec.Info.Height>20000
            ||(long)codec.Info.Width*codec.Info.Height>24_000_000||codec.FrameCount>1)throw new InvalidDataException("Public image dimensions or format are unsupported.");
        if(world&&(codec.Info.Width!=1002||codec.Info.Height!=668))throw new InvalidDataException("World artwork no longer matches its coordinate frame.");
        var area=crop??new Rectangle(0,0,codec.Info.Width,codec.Info.Height);
        if(area.X<0||area.Y<0||area.Width<=0||area.Height<=0||area.Right>codec.Info.Width||area.Bottom>codec.Info.Height)throw new InvalidDataException("Invalid published floor crop.");
        using var bitmap=SKBitmap.Decode(codec)??throw new InvalidDataException("Public image decoding failed.");
        using var image=SKImage.FromBitmap(bitmap);using var surface=SKSurface.Create(new SKImageInfo(1002,668))??throw new InvalidDataException("Image allocation failed.");
        surface.Canvas.Clear(SKColors.Black);
        surface.Canvas.DrawImage(image,new SKRect(area.Left,area.Top,area.Right,area.Bottom),new SKRect(0,0,1002,668),new SKSamplingOptions(SKFilterMode.Linear));
        using var output=surface.Snapshot();using var encoded=output.Encode(SKEncodedImageFormat.Jpeg,94);return encoded.ToArray();
    }
    // Retail community images represent the entire normalized frame, with slight
    // rounding differences between zones. Keep receipt bytes untouched.
    internal static byte[]? RetailFrame(byte[] bytes)
    {
        if (bytes.Length is 0 or > 2097152) return null;
        try
        {
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            if (codec is null || codec.EncodedFormat != SKEncodedImageFormat.Jpeg) return null;
            return (codec.Info.Width, codec.Info.Height) switch
            {
                (1002, 668) => Valid(bytes) ? bytes : null,
                // This community frame includes artwork all the way to both edges.
                (1022, 668) => Convert(bytes),
                (>= 1000 and <= 1024, var height) when Math.Abs(codec.Info.Width * 2 - height * 3) <= 8 => Convert(bytes),
                _ => null
            };
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or InvalidOperationException)
        { return null; }
    }

    internal static bool Valid(byte[] bytes)
    {
        try
        {
            using var data=SKData.CreateCopy(bytes);using var codec=SKCodec.Create(data);
            if(codec is null||codec.EncodedFormat!=SKEncodedImageFormat.Jpeg||codec.Info.Width!=1002||codec.Info.Height!=668)return false;
            using var bitmap=SKBitmap.Decode(codec);return bitmap is not null;
        }
        catch(Exception error) when(error is ArgumentException or InvalidOperationException){return false;}
    }
    internal static bool Smoke()
    {
        using var bitmap=new SKBitmap(8,8);bitmap.Erase(SKColors.DarkRed);using var image=SKImage.FromBitmap(bitmap);
        using var webp=image.Encode(SKEncodedImageFormat.Webp,90);return Valid(Convert(webp.ToArray()));
    }
}
