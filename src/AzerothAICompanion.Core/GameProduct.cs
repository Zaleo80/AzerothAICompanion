using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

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

    internal static void ValidateSectionSources(string characterId, IEnumerable<ObservedSection> sections)
    {
        var prefix = RetailId(characterId) ? "Retail/" : "Forever/";
        void Check(JsonObject? row)
        {
            if (row?["clientKey"] is { } key && !key.ToString().StartsWith(prefix, StringComparison.Ordinal)
                || row?["sourceClientKey"] is { } source && !source.ToString().StartsWith(prefix, StringComparison.Ordinal))
                throw new ProtocolException("Observation source does not match the character edition.");
        }
        foreach (var section in sections)
        {
            if (section.Data is not { } data) continue;
            Check(data);
            if (data["flights"] is JsonArray flights)
                foreach (var row in flights.OfType<JsonObject>()) Check(row);
            if (data["fares"] is JsonArray fares)
                foreach (var row in fares.OfType<JsonObject>()) Check(row);
        }
    }

    internal static object ResearchContext(CharacterState state)
    {
        if (state.CharacterId == ObservationEngine.GeneralChat) return new { edition = "Unknown" };
        ValidateSectionSources(state.CharacterId, state.Sections.Values);
        var client = state.Sections.GetValueOrDefault("client")?.Data;
        var key = SqliteKnowledgeStore.ClientKey(state);
        if (key is null) throw new ProtocolException("A verified game edition, version and build are required for advice.");
        return new
        {
            edition = Retail(state) ? "Retail" : "Forever",
            version = client!["version"]!.ToString(), build = client["build"]!.ToString(),
            @interface = client["interface"]?.DeepClone(), observedClientKey = key,
            wowhead = Wowhead(Retail(state))
        };
    }

    private static readonly string[] ForeverHosts =
    [
        "foreverwowmap.com", "classicwowforever.com", "foreverjournal.pro", "everlookdb.com", "undying.app",
        "bindonforever.com", "foreverquestlog.com", "thottbot-forever.com"
    ];

    // Detect explicit edition conflicts. A matching path alone cannot verify a patch or build.
    internal static bool ConflictingSource(Uri uri, bool retail)
    {
        var host = uri.IdnHost.TrimEnd('.');
        var route = Uri.UnescapeDataString(uri.AbsolutePath).ToLowerInvariant();
        if (uri.UserInfo.Length != 0) return true;
        if (host is "github.com" or "raw.githubusercontent.com" && route.StartsWith("/tr0tsky0/mapzeroth/", StringComparison.Ordinal))
            return route.Contains(retail ? "/data/forever" : "/data/modern", StringComparison.Ordinal);
        if (host is "thesaltybobber.com" or "www.thesaltybobber.com")
            return retail != (route.StartsWith("/retail/", StringComparison.Ordinal) || route.EndsWith("-retail.json", StringComparison.Ordinal));
        if (host == "wago.tools" && Regex.Match(uri.Query, @"(?:[?&])(?:build|version)=(\d+)\.", RegexOptions.IgnoreCase) is { Success: true } version)
            return version.Groups[1].Value != (retail ? "12" : "1");
        if (retail && (ForeverHosts.Any(domain => host == domain || host.EndsWith("." + domain, StringComparison.Ordinal))
            || Regex.IsMatch(route, @"/(?:wow-)?forever(?:/|$)"))) return true;
        if (!retail && (host == "www.curseforge.com" && route.StartsWith("/wow/addons/matfinder/", StringComparison.Ordinal)
            || Regex.IsMatch(route, @"/(?:wow-)?retail(?:/|$)"))) return true;
        if (host != "wowhead.com" && !host.EndsWith(".wowhead.com", StringComparison.Ordinal)) return false;
        if (Regex.Match(uri.Query, @"(?:[?&])dataEnv=(\d+)(?:&|$)", RegexOptions.IgnoreCase) is { Success: true } env
            && env.Groups[1].Value != (retail ? "1" : "16")) return true;
        var path = route.Trim('/');
        path = Regex.Replace(path, @"\A(?:de|es|fr|it|pt|ru|ko|cn|tw|en)/", "");
        if (Regex.IsMatch(path, @"\A(?:classic|wotlk|tbc|cata|mop-classic|(?:forever-|retail-)?(?:ptr|beta)[0-9-]*|sod)(?:/|$)")) return true;
        if (Regex.IsMatch(path, @"\Aforever(?:/|$)")) return retail;
        return !retail && Regex.IsMatch(path, @"\A(?:item|quest|npc|spell|object|zone|faction|skill|achievement|currency|instance|profession)=[0-9]");
    }

    // Forever keeps its existing primary keys. Retail prefixes the wire ID before any visual hashing.
    public static bool Valid(string id, JsonObject? client, JsonObject? character)
    {
        if (!RetailId(id)) return client?["flavor"]?.ToString() == "Forever"
            && client["interface"]?.ToString() != RetailInterface.ToString()
            && client["version"]?.ToString() != RetailVersion
            && (character?["guid"] is not { } guid || !id.StartsWith("Player-", StringComparison.Ordinal) || guid.ToString() == id);
        return client?["flavor"]?.ToString() == "Retail"
            && client["version"]?.ToString() == RetailVersion
            && client["interface"]?.ToString() == RetailInterface.ToString()
            && int.TryParse(client["build"]?.ToString(), out var build) && build > 0
            && Regex.IsMatch(id, @"\ARetail:Player-[0-9]+-[0-9A-Fa-f]+\z", RegexOptions.CultureInvariant)
            && character?["guid"]?.ToString() == id[RetailPrefix.Length..];
    }
}
