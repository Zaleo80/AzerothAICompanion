using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AIAssistant.Core;

public static class GameProduct
{
    public const int RetailInterface = 120107;
    public const string RetailVersion = "12.1.7";
    public const string RetailPrefix = "Retail:";
    public static bool RetailId(string? id) => id?.StartsWith(RetailPrefix, StringComparison.Ordinal) == true;
    public static bool IsPlayer(string id) => id.StartsWith("Player-", StringComparison.Ordinal)
        || id.StartsWith("Retail:Player-", StringComparison.Ordinal);
    public static bool Retail(CharacterState? state) => RetailId(state?.CharacterId);
    public static bool RetailKey(string? key) => key?.StartsWith("Retail/", StringComparison.Ordinal) == true;
    public static string Wowhead(bool retail) => retail ? "https://www.wowhead.com/" : "https://www.wowhead.com/forever/";

    // Forever keeps its existing primary keys. Retail prefixes the wire ID before any visual hashing.
    public static bool Valid(string id, JsonObject? client, JsonObject? character)
    {
        if (!RetailId(id)) return client?["flavor"]?.ToString() == "Forever";
        return client?["flavor"]?.ToString() == "Retail"
            && client["version"]?.ToString() == RetailVersion
            && client["interface"]?.ToString() == RetailInterface.ToString()
            && int.TryParse(client["build"]?.ToString(), out var build) && build > 0
            && Regex.IsMatch(id, @"\ARetail:Player-[0-9]+-[0-9A-Fa-f]+\z", RegexOptions.CultureInvariant)
            && character?["guid"]?.ToString() == id[RetailPrefix.Length..];
    }
}
