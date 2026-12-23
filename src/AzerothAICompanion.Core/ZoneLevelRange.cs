namespace AzerothAICompanion.Core;

/// <summary>Public Forever leveling references, reviewed 2026-12-17. Publisher builds unknown.</summary>
public sealed record ZoneLevelRange(int Minimum, int Maximum, string SourceUrl)
{
    public static ZoneLevelRange? For(int mapId) =>
        GameFiles.ZoneLevels ? ranges.Value.GetValueOrDefault(mapId) : null;

    public bool Includes(int level) => Minimum <= level && level <= Maximum;

    private static readonly Lazy<Dictionary<int, ZoneLevelRange>> ranges = new(() =>
    {
        using var stream = GameFiles.Open("Maps.zone-levels.json")!;
        return System.Text.Json.JsonSerializer.Deserialize<Dictionary<int, ZoneLevelRange>>(stream, Protocol.Json)
            ?? throw new InvalidDataException("Invalid Forever zone level ranges.");
    });
}
