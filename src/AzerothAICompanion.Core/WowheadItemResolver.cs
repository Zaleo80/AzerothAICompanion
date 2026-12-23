using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

/// <summary>Bounded public edition-specific item metadata lookup. Never invoked by hover or a provider request.</summary>
public sealed class WowheadItemResolver(SqliteKnowledgeStore cache, TimeProvider clock, HttpClient? client = null) : IDisposable
{
    private readonly HttpClient http = client ?? new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
    private readonly Dictionary<string, long> retryAt = [];
    public static Uri LookupUrl(int id, bool retail = false) => id > 0 ? new($"https://nether.wowhead.com/tooltip/item/{id}?dataEnv={(retail ? 1 : 16)}&locale=0")
        : throw new ArgumentOutOfRangeException(nameof(id));

    public async Task<bool> ResolveAsync(CharacterState state, CancellationToken token)
    {
        var key = SqliteKnowledgeStore.ClientKey(state); if (key is null) return false;
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var known = cache.ReadItems(state, now).ToDictionary(i => i.ItemId);
        var changed = false;
        var requested = 0;
        foreach (var id in ReferencedIds(state).Distinct().Take(4096))
        {
            if (known.TryGetValue(id, out var existing) && existing.Quality is not null) continue;
            var attemptKey = key + "/" + id;
            if (retryAt.GetValueOrDefault(attemptKey) > now) continue;
            if (requested++ == 8) break;
            retryAt[attemptKey] = now + 600;
            try
            {
                using var response = await http.GetAsync(LookupUrl(id, GameProduct.Retail(state)), HttpCompletionOption.ResponseHeadersRead, token);
                // Do not follow redirects, challenges, account prompts or another game's dataset.
                if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > 128 * 1024) continue;
                await using var source = await response.Content.ReadAsStreamAsync(token);
                using var data = new MemoryStream(); var buffer = new byte[8192]; int read;
                while ((read = await source.ReadAsync(buffer, token)) > 0)
                {
                    if (data.Length + read > 128 * 1024) throw new InvalidDataException("Item reference exceeds its limit.");
                    data.Write(buffer, 0, read);
                }
                var json = JsonNode.Parse(data.ToArray(), documentOptions: new() { MaxDepth = 16 });
                var name = WebUtility.HtmlDecode(json?["name"]?.GetValue<string>());
                if (string.IsNullOrWhiteSpace(name) || name.Length > 250 || name.Contains('<')
                    || name.Contains("unknown", StringComparison.OrdinalIgnoreCase) || json?["error"] is not null) continue;
                var quality = json?["quality"]?.GetValue<int>();
                if (quality is < 0 or > 7) quality = null;
                var details = TooltipLines(json?["tooltip"]?.GetValue<string>() ?? "", name);
                cache.RecordItems(state, [new(key, id, name, ItemReferences.Url(id, GameProduct.Retail(state)).AbsoluteUri,
                    now, now + 7 * 86400, details, quality, GameProduct.Retail(state) ? "Observed public Retail tooltip metadata response" : "Observed public Forever tooltip metadata response", LookupUrl(id, GameProduct.Retail(state)).AbsoluteUri)], now);
                changed = true;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            catch (Exception error) when (error is HttpRequestException or System.Text.Json.JsonException or InvalidDataException or InvalidOperationException or FormatException) { }
        }
        if (retryAt.Count > 4096)
            foreach (var expired in retryAt.OrderBy(p => p.Value).Take(retryAt.Count - 4096).Select(p => p.Key).ToArray()) retryAt.Remove(expired);
        return changed;
    }
    public static IEnumerable<int> ReferencedIds(CharacterState state)
    {
        var text = string.Join("\n", RequestedSteps.Text(state), state.Advice.Quests, state.Advice.Professions, state.Advice.Gear, state.Advice.Inventory, state.Advice.Navigation,
            string.Join("\n", ConversationHistory.Manual(state).TakeLast(4).Concat(ConversationHistory.Background(state).TakeLast(4)).Select(t => t.Answer)));
        var ids = ItemCatalog.NumericIds(text).ToList();
        ids.AddRange(ItemCatalog.From(state).Mentions(AdviceFormat.DisplayText(text)).Select(m => m.Item.ItemId));
        foreach (Match link in Regex.Matches(text, @"https://(?:www\.)?wowhead\.com/(?:forever/)?item(?:=|%3[Dd])\d+[^\s)]*"))
            if (ItemReferences.TryId(link.Value, out var id, GameProduct.Retail(state))) ids.Add(id);
        // A mentioned learned recipe establishes its output/reagent IDs, not guessed output names.
        void Recipes(JsonNode? node, int depth)
        {
            if (depth > 24) return;
            if (node is JsonObject row)
            {
                if (row["recipeId"] is not null && row["name"] is JsonValue title && title.TryGetValue<string>(out var name)
                    && text.Contains(name, StringComparison.OrdinalIgnoreCase))
                {
                    void ItemIds(JsonNode? part)
                    {
                        if (part is JsonObject item)
                            foreach (var pair in item)
                            {
                                if (pair.Key is "itemID" or "itemId" or "outputItemId" && pair.Value is JsonValue value
                                    && value.TryGetValue<int>(out var found) && found > 0) ids.Add(found);
                                else ItemIds(pair.Value);
                            }
                        else if (part is JsonArray array) foreach (var child in array) ItemIds(child);
                    }
                    ItemIds(row);
                }
                foreach (var pair in row) Recipes(pair.Value, depth + 1);
            }
            else if (node is JsonArray array) foreach (var child in array) Recipes(child, depth + 1);
        }
        Recipes(state.Sections.GetValueOrDefault("recipes")?.Data, 0);
        return ids;
    }
    public static List<ItemDetailLine> TooltipLines(string html, string name)
    {
        if (html.Length > 100000) return [];
        html = Regex.Replace(html, @"<(script|style)\b[^>]*>.*?</\1>", "", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        html = Regex.Replace(html, @"<!--.*?-->", "", RegexOptions.Singleline);
        foreach (var (kind, unit) in new[] { ("gold", "g"), ("silver", "s"), ("copper", "c") })
            html = Regex.Replace(html, "<span[^>]*class=[\"']money" + kind + "[\"'][^>]*>(\\d+)</span>", "$1" + unit, RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"<(?:br\b[^>]*|/(?:tr|div|table|li))>", "\n", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, @"</(?:td|th)>", "    ", RegexOptions.IgnoreCase);
        html = WebUtility.HtmlDecode(Regex.Replace(html, @"<[^>]*>", ""));
        return html.Split('\n').Select(s => Regex.Replace(s, @"[\t ]+", " ").Trim())
            .Where(s => s.Length > 0 && !s.Equals(name, StringComparison.OrdinalIgnoreCase)).Take(60)
            .Select(s => new ItemDetailLine(s.Length > 800 ? s[..800] : s,
                s.StartsWith("Equip:", StringComparison.OrdinalIgnoreCase) || s.StartsWith("Use:", StringComparison.OrdinalIgnoreCase) ? "#1EFF00" : null)).ToList();
    }
    public void Dispose() { if (client is null) http.Dispose(); }
}
