using System.Text.Json;
using System.Text.RegularExpressions;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed record InstanceGuideEntry(string Slug, List<string> EntranceNames, Citation Guide);
internal sealed record InstanceGuideManifest(string ClientKey, string ObservedOn, List<InstanceGuideEntry> Entries);

/// <summary>Reviewed public links and names; displaying or selecting them never performs research.</summary>
internal static class InstanceGuideLinks
{
    private static readonly Lazy<InstanceGuideManifest> manifest = new(() =>
    {
        using var stream = GameFiles.Open("Maps.instance-guides.json")
            ?? throw new InvalidDataException("Instance guide references are missing.");
        var result = JsonSerializer.Deserialize<InstanceGuideManifest>(stream, Protocol.Json)
            ?? throw new InvalidDataException("Instance guide references are invalid.");
        if (result.Entries.Any(e => e.EntranceNames.Count == 0 || !Uri.TryCreate(e.Guide.Url, UriKind.Absolute, out var url)
            || url.Scheme != "https")) throw new InvalidDataException("Invalid instance reference URL or identity.");
        return result;
    });
    private static InstanceGuideEntry? Entry(MapDefinition map)
    {
        if(!GameFiles.Forever || map.Instance is not {} instance || GameProduct.RetailKey(instance.ClientKey))return null;
        return manifest.Value.Entries.FirstOrDefault(entry=>entry.Slug==instance.Slug)
            ??manifest.Value.Entries.FirstOrDefault(entry=>entry.EntranceNames.Any(alias=>Key(alias)==Key(instance.Name)));
    }
    internal static Citation? For(MapDefinition map) => Entry(map)?.Guide;
    internal static IReadOnlyList<MapDefinition> ForPoi(MapPoi pin, CharacterState? state = null)
    {
        if (pin.JournalInstanceId is {} id)
        {
            if (!GameProduct.Retail(state)) return [];
            var atlas=RetailAtlas.For(state);
            if (atlas.SourceClient!=SqliteKnowledgeStore.ClientKey(state!) || atlas.Entrance(id) is not {} entry
                || entry.Kind!=pin.Category) return [];
            return atlas.Floors.Where(m=>m.Instance?.GameMapId==entry.GameMap && m.Instance.Kind==entry.Kind)
                .OrderBy(m=>m.Instance!.Floor).ThenBy(m=>m.Id).Take(1).ToList();
        }
        if (GameProduct.Retail(state))
            return RetailAtlas.For(state).Floors.Where(m=>pin.Category=="Boss" ? m.Id==pin.MapId :
                pin.Category is "Dungeon" or "Raid" && m.Instance?.Kind==pin.Category && m.Instance.Name==pin.Name && m.Instance.ParentMapId==pin.MapId)
                .GroupBy(m=>m.Instance!.Slug).Select(g=>g.OrderBy(m=>m.Instance!.Floor).First()).ToList();
        if (!GameFiles.Forever) return [];
        if (pin.Category == "Boss") return InstanceMapCatalog.Maps.Where(m => m.Id == pin.MapId).ToList();
        if (pin.Category is not ("Dungeon" or "Raid" or "Portal")) return [];
        var name = Regex.Replace(pin.Name, @"^(?:entrance to|enter)\s+|\s+(?:entrance|portal)$", "", RegexOptions.IgnoreCase).Trim();
        var key = Key(name);
        var matches = manifest.Value.Entries.Where(e => e.EntranceNames.Any(alias => Key(alias) == key)).ToHashSet();
        return InstanceMapCatalog.Maps.Where(m => Entry(m) is {} entry&&matches.Contains(entry)).GroupBy(m => m.Instance!.Slug)
            .Select(g => g.OrderBy(m => m.Instance!.Floor).First()).OrderBy(m => m.Instance!.Name).ToList();
    }
    private static string Key(string value) => Regex.Replace(Regex.Replace(value.Trim(), @"^the\s+", "", RegexOptions.IgnoreCase)
        .ToLowerInvariant(), "[^a-z0-9]", "");
}
