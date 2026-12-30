using System.Drawing;
using System.Runtime.ExceptionServices;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MapPlaceholderTests
{
    [Fact]
    public void EmptyMapRendersUntilArtworkIsAvailable()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var canvas = new MapCanvas { Size = new(1110, 780) };
                using var preview = new Bitmap(canvas.Width, canvas.Height);
                Assert.Equal("No map open", canvas.AccessibleName);
                canvas.DrawToBitmap(preview, canvas.ClientRectangle);
                Assert.NotEqual(preview.GetPixel(0, 0), preview.GetPixel(canvas.Width / 2, canvas.Height / 2));
                if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW") is { } output)
                {
                    Directory.CreateDirectory(output);
                    preview.Save(Path.Combine(output, "empty-map.png"));
                }

                canvas.Size = new(260, 200);
                using var frame = new Bitmap(canvas.Width, canvas.Height);
                foreach (var retail in new[] { false, true })
                {
                    canvas.RetailTargets = retail;
                    canvas.Tag = 42;
                    canvas.SetArt(null);
                    Assert.Equal("Map artwork unavailable", canvas.AccessibleName);
                    canvas.DrawToBitmap(frame, canvas.ClientRectangle);
                    var unavailable = frame.GetPixel(130, 100);

                    var art = new Bitmap(120, 80);
                    using (var graphics = Graphics.FromImage(art)) graphics.Clear(Color.DarkCyan);
                    canvas.SetArt(art);
                    canvas.DrawToBitmap(frame, canvas.ClientRectangle);
                    Assert.Equal("World map", canvas.AccessibleName);
                    Assert.Equal(Color.DarkCyan.ToArgb(), frame.GetPixel(130, 100).ToArgb());

                    var pin = new MapPoi("fixture", 42, "Fixture", "Boss", .5, .5, "Fixture", "", "");
                    canvas.Points = [pin];
                    Assert.Equal(pin, canvas.HitTest(new(130, 100)));
                    canvas.SetArt(new Bitmap(art), modelDetailsOnly: true);
                    canvas.DrawToBitmap(frame, canvas.ClientRectangle);
                    Assert.Equal("Minimap details", canvas.AccessibleName);
                    var fitted = canvas.View.Rectangle(canvas.Width, canvas.Height);
                    Assert.Equal((0d, (200d - 260d / 1.5) / 2, 260d, 260d / 1.5), fitted);
                    Assert.Equal(Color.DarkCyan.ToArgb(), frame.GetPixel(130, 100).ToArgb());
                    Assert.Null(canvas.HitTest(new(130, 100)));
                    canvas.Points = [];

                    canvas.SetArt(null);
                    canvas.DrawToBitmap(frame, canvas.ClientRectangle);
                    Assert.Equal(unavailable, frame.GetPixel(130, 100));
                }
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) ExceptionDispatchInfo.Throw(failure);
    }
}
