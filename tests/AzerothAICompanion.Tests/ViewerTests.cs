using System.Drawing;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ViewerTests
{
    [Fact]
    public void WindowsFormsRenderWithoutStartingAProxyOrProviderRequest()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var receipt = new Receipt(1, "Example character (test fixture)", "session-1", "batch-1", 42,
                    1795950000, "Test fixture — this is not live AI advice.\n\nYour latest character assessment appears here automatically.\n\nRecommendations include their context version and sources.",
                    [new("Example source", "https://example.com/source")]);
                using var form = new AdviceForm(() => (receipt, "Test fixture — no provider request was sent."));
                form.Opacity = 0; form.ShowInTaskbar = false;
                form.ShowRecommendation(receipt);
                form.Show();
                form.PerformLayout();
                using var bitmap = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                using var settings = new SettingsDialog(new BridgeSettings { CodexExecutable = "" });
                settings.Opacity = 0; settings.ShowInTaskbar = false;
                settings.Show(); settings.PerformLayout();
                using var settingsBitmap = new Bitmap(settings.Width, settings.Height);
                settings.DrawToBitmap(settingsBitmap, new Rectangle(Point.Empty, settings.Size));
                var output = Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_UI_PREVIEW");
                if (output is not null)
                {
                    Directory.CreateDirectory(output);
                    bitmap.Save(Path.Combine(output, "advice-window.png"));
                    settingsBitmap.Save(Path.Combine(output, "bridge-settings.png"));
                }
            }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start(); thread.Join();
        Assert.Null(failure);
    }
}
