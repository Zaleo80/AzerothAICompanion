using System.Drawing;
using AzerothAICompanion.Bridge;

namespace AzerothAICompanion.Tests;

public sealed class MapRouteAnimationTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void HighlightMovesForwardAcrossChunksAndClippedDots(int phase)
    {
        using var bitmap = new Bitmap(116, 24);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SetClip(new Rectangle(18, 0, bitmap.Width - 18, 24));
        var trail = new MapCanvas.RouteTrail(phase, new Rectangle(Point.Empty, bitmap.Size));
        MapCanvas.DrawRouteDots(graphics, [new(10, 12), new(30, 12)], 1, trail);
        MapCanvas.DrawRouteDots(graphics, [new(30, 12), new(110, 12)], 1, trail);

        Assert.Equal(0, bitmap.GetPixel(10, 12).A);
        for (var index = 1; index < 6; index++)
        {
            var x = 10 + index * 19;
            Assert.True(trail.Bounds.Contains(x, 12));
            var color = bitmap.GetPixel(x + 1, 12);
            Assert.Equal(255, color.A);
            Assert.True(color.G < 80 && color.B < 80);
            Assert.Equal(index % 3 == phase, color.R > 230);
            Assert.True(bitmap.GetPixel(x + 4, 12).A > 0);
            Assert.Equal(0, bitmap.GetPixel(x + 6, 12).A);
        }
    }
}
