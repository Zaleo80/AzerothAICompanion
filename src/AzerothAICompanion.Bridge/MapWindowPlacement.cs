using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal static class MapWindowPlacement
{
    // Saved monitor-relative coordinates survive monitor rearrangement and negative desktop origins.
    internal static Rectangle RestoreBounds(MapViewSettings saved, Rectangle workingArea, Size minimumSize)
    {
        var width = Math.Clamp(saved.Width, Math.Min(minimumSize.Width, workingArea.Width), workingArea.Width);
        var height = Math.Clamp(saved.Height, Math.Min(minimumSize.Height, workingArea.Height), workingArea.Height);
        var left = Math.Clamp((long)workingArea.Left + saved.Left - saved.MonitorLeft,
            workingArea.Left, (long)workingArea.Right - width);
        var top = Math.Clamp((long)workingArea.Top + saved.Top - saved.MonitorTop,
            workingArea.Top, (long)workingArea.Bottom - height);
        return new((int)left, (int)top, width, height);
    }
}
