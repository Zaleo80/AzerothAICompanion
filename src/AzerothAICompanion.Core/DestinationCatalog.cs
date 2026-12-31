using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed record DisplayDestination(string Name, Uri Url, List<ItemDetailLine> Details,
    string Provenance, long ResearchedAt, long ExpiresAt, string? LocationKey = null);
public sealed record DestinationMention(int Start, int Length, DisplayDestination Destination);

/// <summary>Local named-reference presentation from retained research; never discovers locations or routes.</summary>
public sealed class DestinationCatalog
{
    private const long Lifetime = 7 * 86400;
    private static readonly Regex MarkdownLink = new(@"\[(?<name>[^\]\r\n]{1,300})\]\((?<url>https?://[^\s)]{1,2048})\)", RegexOptions.IgnoreCase);
    private static readonly Regex Literals = new(@"```[\s\S]*?(?:```|\z)|`[^`\r\n]*`");
    public static DestinationCatalog Empty { get; } = new([]);
    public IReadOnlyList<DisplayDestination> Destinations { get; }
    public string Fingerprint { get; }

    private DestinationCatalog(List<DisplayDestination> references)
    {
        // Current findings supersede older alternatives. Equally current conflicting identities are never guessed.
        Destinations = references.GroupBy(r => Normalize(r.Name), StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var latest = g.Max(candidate => candidate.ResearchedAt);
                return g.Where(r => r.ResearchedAt == latest).ToList();
            })
            .Where(g => g.Select(r => r.Url.AbsoluteUri).Distinct(StringComparer.Ordinal).Count() == 1
                && g.Where(r => r.LocationKey is not null).Select(r => r.LocationKey).Distinct().Count() <= 1)
            .Select(g => g.OrderByDescending(r => r.LocationKey is not null).ThenByDescending(r => r.ResearchedAt).First())
            .OrderBy(r => r.Name, StringComparer.Ordinal).ToList();
        Fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(Destinations, Protocol.Json)));
    }

    public static DestinationCatalog From(CharacterState? state, long? now = null, bool includeStepReferences = false,
        Func<int, string?>? mapName = null)
    {
        if (state is null || SqliteKnowledgeStore.ClientKey(state) is not { } key) return Empty;
        var time = now ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        bool Fresh(long researched, long expires) => researched > 0 && researched <= time
            && time - researched < Lifetime && expires > time && expires <= researched + Lifetime;
        var references = new List<DisplayDestination>();
        void Add(string name, string? url, string provenance, long researched, long expires,
            int? map = null, double x = 0, double y = 0, string kind = "Named destination")
        {
            name = AdviceFormat.DisplayText(name).Trim('[', ']', '*', '_', ' ');
            if (name.Length is 0 or > 300 || name.Any(char.IsControl) || !WebUri(url, out var uri)
                || GameProduct.ConflictingSource(uri!, GameProduct.Retail(state))) return;
            var details = new List<ItemDetailLine> { new(kind) };
            string? location = null;
            if (map is > 0)
            {
                location = string.Join("/", map.Value.ToString(CultureInfo.InvariantCulture), x.ToString("R", CultureInfo.InvariantCulture), y.ToString("R", CultureInfo.InvariantCulture));
                var area = mapName?.Invoke(map.Value) ?? "Unknown area";
                details.Add(new($"{area} · {x * 100:F1}, {y * 100:F1}"));
            }
            else if (kind != "Reference page") details.Add(new("Location not established."));
            references.Add(new(name, uri!, details, provenance + " · " + uri!.Host, researched, expires, location));
        }
        foreach (var entry in state.Research.Concat(ChatMapAnnotations.Read(state, time)).Take(2176).Where(r => r.ClientKey == key
            && Fresh(r.ResearchedAt, r.ExpiresAt) && !string.IsNullOrWhiteSpace(r.Evidence) && r.Location.Valid && !r.Location.Personal))
        {
            var pin = entry.Location;
            Add(pin.Name, pin.SourceUrl, entry.Evidence, entry.ResearchedAt, entry.ExpiresAt, pin.MapId, pin.X, pin.Y, pin.Category);
        }
        void AddNetwork(NavigationNetwork? network, bool current)
        {
            if (network is null || network.ClientKey != key || !Fresh(network.ResearchedAt, network.ExpiresAt)
                || !NavigationNetworks.Valid(network)) return;
            var stops = current ? network.Stops.Select(stop => stop.NodeId).ToHashSet(StringComparer.Ordinal) : [];
            foreach (var node in network.Nodes)
            {
                // A refreshed stop is current evidence; retained road/access nodes keep their original research date.
                var researched = stops.Contains(node.Id) && network.UpdatedAt > network.ResearchedAt && network.UpdatedAt <= time
                    ? network.UpdatedAt : network.ResearchedAt;
                if (Fresh(researched, network.ExpiresAt))
                    Add(node.Name, node.SourceUrl, current ? "Observed route research and matching citation" : "Dated reference and source citation",
                        researched, network.ExpiresAt, node.MapId, node.X, node.Y);
            }
        }
        AddNetwork(NavigationReferences.For(state, time), false);
        AddNetwork(state.NavigationNetwork, true);

        // Receipts lack a build field. Only the assessed snapshot can establish their current client applicability.
        var assessedKey = SqliteKnowledgeStore.ClientKey(state with { Sections = state.AssessedSections });
        if (assessedKey == key)
            foreach (var receipt in state.Receipts.Values.Select(r => r.Receipt).TakeLast(64)
                .Where(r => r.WebResearchPerformed && r.SnapshotVersion == state.AssessedVersion
                    && Fresh(r.GeneratedAt, r.GeneratedAt + Lifetime)))
            {
                var cited = receipt.Sources.Select(s => s.Url).ToHashSet(StringComparer.Ordinal);
                foreach (var pin in (receipt.MapPins ?? []).Take(128).Where(p => p.Valid && !p.Personal
                    && cited.Contains(p.SourceUrl ?? "") && state.AdviceMapPins.Any(current => current.Valid && !current.Personal
                        && current.Id == p.Id && current.Name == p.Name && current.SourceUrl == p.SourceUrl
                        && current.MapId == p.MapId && current.X == p.X && current.Y == p.Y)))
                    Add(pin.Name, pin.SourceUrl, "Observed web research and matching citation", receipt.GeneratedAt,
                        receipt.GeneratedAt + Lifetime, pin.MapId, pin.X, pin.Y, pin.Category);
                var advice = receipt.Advice;
                var markdown = string.Join("\n", receipt.Text, advice?.NextSteps, advice?.Quests, advice?.Professions, advice?.Gear, advice?.Inventory, advice?.Navigation);
                foreach (Match match in MarkdownLink.Matches(Literals.Replace(markdown, "")))
                {
                    var url = match.Groups["url"].Value;
                    if (cited.Contains(url) && IsNpcUrl(url, GameProduct.Retail(state)))
                        Add(match.Groups["name"].Value, url, "Observed NPC research and matching citation",
                            receipt.GeneratedAt, receipt.GeneratedAt + Lifetime, kind: "NPC reference");
                }
                if (includeStepReferences && receipt.Applied && advice?.NextSteps == state.Advice.NextSteps)
                    foreach (Match match in MarkdownLink.Matches(Literals.Replace(advice?.NextSteps ?? "", "")))
                    {
                        var url = match.Groups["url"].Value;
                        if (cited.Contains(url) && StepReferenceUrl(url, GameProduct.Retail(state)) && !IsNpcUrl(url, GameProduct.Retail(state)))
                            Add(match.Groups["name"].Value, url, "Observed step research and matching citation",
                                receipt.GeneratedAt, receipt.GeneratedAt + Lifetime, kind: "Reference page");
                    }
            }
        return new(references);
    }

    private static bool WebUri(string? value, out Uri? uri) => Uri.TryCreate(value, UriKind.Absolute, out uri)
        && value!.Length <= 2048 && uri.Scheme is "https" or "http" && uri.UserInfo.Length == 0;

    private static bool IsNpcUrl(string value, bool retail)
    {
        if (!WebUri(value, out var uri)) return false;
        var path = uri!.AbsolutePath;
        var wowhead = uri.Host.Equals("wowhead.com", StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith(".wowhead.com", StringComparison.OrdinalIgnoreCase);
        if (wowhead)
        {
            var entity = Regex.Match(path, (retail ? "^/" : "^/forever/") + @"npc(?:=|%3d)(?<id>\d+)(?:/[^\s]*)?$", RegexOptions.IgnoreCase);
            return entity.Success && int.TryParse(entity.Groups["id"].Value, out var id) && id > 0;
        }
        return Regex.IsMatch(path, @"/(?:npcs?|creatures?)/(?:[a-z][a-z0-9_-]*|[1-9]\d*(?:[/-][a-z0-9_-]+)*)/?$", RegexOptions.IgnoreCase)
            || Regex.IsMatch(path, @"/(?:npcs?|creatures?)=[1-9]\d*$", RegexOptions.IgnoreCase);
    }

    private static bool StepReferenceUrl(string value, bool retail)
    {
        if (!WebUri(value, out var uri)) return false;
        var wowhead = uri!.Host.Equals("wowhead.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".wowhead.com", StringComparison.OrdinalIgnoreCase);
        if (!wowhead) return true;
        // Entity-looking URLs still need a valid Forever ID; other versions do not become current step references.
        var path = uri.AbsolutePath;
        if (retail) return Regex.IsMatch(path, @"^/(?:npc|quest|item|zone)(?:=|%3d)[1-9]\d*(?:/[^\s]*)?$", RegexOptions.IgnoreCase);
        if (!path.StartsWith("/forever/", StringComparison.OrdinalIgnoreCase)) return false;
        var entity = Regex.Match(path, @"^/forever/(?:npc|quest|item|zone)(?:=|%3d)(?<id>\d+)(?:/[^\s]*)?$", RegexOptions.IgnoreCase);
        return entity.Success ? int.TryParse(entity.Groups["id"].Value, out var id) && id > 0
            : !Regex.IsMatch(path, @"^/forever/(?:npc|quest|item|zone)(?:=|%3d)", RegexOptions.IgnoreCase);
    }

    private static string Normalize(string name) => name.Replace('’', '\'');

    public List<DestinationMention> Mentions(string text, bool bracketedOnly = false)
    {
        var found = new List<DestinationMention>(); var occupied = new bool[text.Length];
        var literal = Literals.Matches(text).Select(m => (m.Index, End: m.Index + m.Length)).ToList();
        foreach (var destination in Destinations.OrderByDescending(r => r.Name.Length))
        {
            var pattern = @"(?<![\p{L}\p{N}])" + Regex.Escape(Normalize(destination.Name)).Replace("'", "['’]") + @"(?![\p{L}\p{N}])";
            foreach (Match match in Regex.Matches(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                var start = match.Index; var length = match.Length;
                if (literal.Any(r => start < r.End && start + length > r.Index)) continue;
                var bracketed = start > 0 && start + length < text.Length && text[start - 1] == '[' && text[start + length] == ']';
                if (bracketedOnly && !bracketed) continue;
                if (bracketed) { start--; length += 2; }
                if (Enumerable.Range(start, length).Any(i => occupied[i])) continue;
                Array.Fill(occupied, true, start, length); found.Add(new(start, length, destination));
            }
        }
        return found.OrderBy(m => m.Start).ToList();
    }
}
