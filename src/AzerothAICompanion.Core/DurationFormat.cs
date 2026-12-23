namespace AzerothAICompanion.Core;

/// <summary>Compact player-facing durations, with seconds for spans shorter than a minute.</summary>
public static class DurationFormat
{
    public static string FromSeconds(long seconds) => seconds < 60
        ? $"{Math.Max(0, seconds)}s"
        : FromMinutes(seconds / 60);

    public static string FromMinutes(long minutes)
    {
        minutes = Math.Max(0, minutes);
        var parts = new List<string>();
        if (minutes >= 1440) parts.Add($"{minutes / 1440}d");
        if (minutes % 1440 >= 60) parts.Add($"{minutes % 1440 / 60}h");
        if (minutes % 60 > 0 || parts.Count == 0) parts.Add($"{minutes % 60}m");
        return string.Join(" ", parts);
    }
}
