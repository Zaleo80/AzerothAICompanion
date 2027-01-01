using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record GameDataProvenance(string Evidence, string? SourceClientKey = null,
    string? SourceRevision = null, long? ObservedAt = null, long? RetrievedAt = null,
    long? ExpiresAt = null, IReadOnlyList<PublicPoiSource>? Sources = null)
{
    // Product identity is independent of whether the publisher supplied a build number.
    public string? Edition { get; init; }
    internal string? SourceEdition => Edition ?? SourceClientKey?.Split('/')[0];
}
public sealed record GameDataRecord(string Dataset, string Id, string Name, object Data,
    GameDataProvenance Provenance, int? MapId = null, string? Instance = null, string? Category = null)
{
    internal int? HistoricalQuestId { get; init; }
}

/// <summary>Frozen, request-owned data. Tool arguments never select a file, URL, database or character.</summary>
public sealed class GameDataSnapshot
{
    internal sealed record Row(string Dataset, string Id, string Name, int? MapId, string? Instance,
        string? Category, string Json, string Search, ZoneLevelRange? Range, int? HistoricalQuestId);
    internal IReadOnlyList<Row> Rows { get; }
    public string? ClientKey { get; }
    public long CapturedAt { get; }
    public static readonly string[] Datasets = ["maps", "zoneLevels", "pois", "instances", "bosses", "fishing", "flights",
        "transport", "terrain", "mapHierarchy", "resources", "sources", "assets", "items", "research", "observations", "events", "navigation", "knowledge", "questPlanning", "questLeads"];

    public GameDataSnapshot(IEnumerable<GameDataRecord> records, string? clientKey, long capturedAt)
    {
        ClientKey = clientKey; CapturedAt = capturedAt;
        // Last check before freezing data for the provider. A stale producer must not
        // supply a different edition, even if numerical map/item IDs happen to agree.
        bool Applicable(GameDataRecord record)
        {
            if (clientKey is null) return false;
            if (record.Dataset == "questLeads" && !QuestLeadSources.Accepts(clientKey, record)) return false;
            if (record.Dataset == "questPlanning" && (record.Provenance.SourceClientKey != clientKey
                || record.Provenance.ExpiresAt is not long expiry || expiry <= capturedAt
                || record.Provenance.ObservedAt is not long researched || researched > capturedAt)) return false;
            var retail = GameProduct.RetailKey(clientKey);
            if (!retail && !clientKey.StartsWith("Forever/", StringComparison.Ordinal)) return false;
            var product = retail ? "Retail" : "Forever";
            if (record.Provenance.SourceEdition != product) return false;
            if (record.Provenance.SourceClientKey is { } source && !source.StartsWith(product + "/", StringComparison.Ordinal))
                return false;
            return record.Provenance.Sources?.Any(s => Uri.TryCreate(s.Url, UriKind.Absolute, out var url)
                && GameProduct.ConflictingSource(url, retail)) != true;
        }
        var ordered = records.Where(Applicable).Select(record =>
        {
            var retainedFlightAccess=record.Category=="FlightAccess"
                &&record.Data is FlightObservation{Undiscovered:false,Evidence:"TaxiWindow" or "TaxiQuote"}
                &&record.Provenance.SourceClientKey is {} accessClient&&clientKey is {} currentClient
                &&TravelEvidence.CompatibleClients(accessClient,currentClient);
            var verify = record.Provenance.SourceClientKey is null
                || record.Provenance.SourceClientKey != clientKey&&!retainedFlightAccess
                || record.Dataset == "flights" && record.Provenance.ObservedAt is { } reviewed && capturedAt - reviewed > 7 * 86400;
            var expired = record.Provenance.ExpiresAt is { } expiry && expiry <= capturedAt;
            var json = JsonSerializer.Serialize(new { record.Dataset, record.Id, record.Name, record.MapId,
                record.Instance, record.Category, record.Data, provenance = new { record.Provenance.Evidence, record.Provenance.SourceEdition,
                    record.Provenance.SourceClientKey, record.Provenance.SourceRevision, record.Provenance.ObservedAt,
                    record.Provenance.RetrievedAt, record.Provenance.ExpiresAt, record.Provenance.Sources,
                    observedClientKey = clientKey,
                    requiresCurrentBuildVerification = verify, expired } }, Protocol.Json);
            var row = new Row(record.Dataset, record.Id, record.Name, record.MapId, record.Instance, record.Category,
                json, json.ToUpperInvariant(), record.Data as ZoneLevelRange, record.HistoricalQuestId);
            var observed = record.Provenance.ObservedAt is long at && at>0 && at<=capturedAt ? at : 0L;
            return (row,expired,verify,observed);
        }).OrderBy(x => x.row.Dataset, StringComparer.Ordinal).ThenBy(x => x.row.Id, StringComparer.Ordinal).ToArray();
        // Compare sources for the same subject without moving unrelated results.
        // A recent download alone cannot date the underlying observation.
        var rows=ordered.Select(x=>x.row).ToArray();
        foreach (var group in Enumerable.Range(0,rows.Length).GroupBy(i=>
            (rows[i].Dataset,rows[i].Name,rows[i].MapId,rows[i].Instance,rows[i].Category)))
        {
            if (group.Count()<2) continue;
            var ranked=group.Select(i=>ordered[i]).OrderBy(x=>x.expired).ThenBy(x=>x.verify)
                .ThenByDescending(x=>x.observed).ToArray();
            int index=0;
            foreach (var i in group) rows[i]=ranked[index++].row;
        }
        Rows=rows;
    }

    public object Index => new { capturedAt = CapturedAt, observedClientKey = ClientKey,
        datasets = Datasets.Select(name => new { name, records = Rows.Count(row => row.Dataset == name) }),
        policy = "Request snapshot; partial catalogues. Missing records do not establish absence. Use supplied local evidence first. Query missing details from nonempty datasets before web research. Public facts never establish character access, ownership, arrival or completion." };

    public static IEnumerable<GameDataRecord> CharacterRecords(CharacterState state, long now)
    {
        var client = SqliteKnowledgeStore.ClientKey(state);
        var gameplayIndex = 0;
        foreach (var fact in GameplayProbes.Capture(state, now))
            yield return new("observations", $"activities/gameplay/{fact.ElementId}/{gameplayIndex++}", fact.ElementId, fact,
                new(fact.Evidence, client, ObservedAt: fact.ObservedAt), Category: "Gameplay");
        foreach (var group in state.MarketHistory.Where(a => a.ClientKey == client).GroupBy(a => a.ItemId))
            foreach (var (ask, index) in group.Select((ask, index) => (ask, index)))
                yield return new("observations", $"market/{ask.ItemId}/{index}", $"Auction asks for item {ask.ItemId}",
                    new { ask.ItemId, ask.Quantity, ask.Copper, ask.ItemLink, basis = ask.Commodity ? "per unit" : "total buyout" },
                    new("Manual search listing only. No transaction or realized income.", client, ObservedAt: ask.ObservedAt),
                    Category: "MarketAsk");
        foreach (var visit in WorldProgress.Visits(state))
            yield return new("observations", $"visit/{visit.MapId}/" + NavigationNetworks.Fingerprint(visit.Zone + "\n" + visit.Subzone)[..16],
                visit.Name + " " + visit.Zone + " " + visit.Subzone,
                new { visit.MapId, visit.Name, visit.Zone, visit.Subzone, visit.OverlayFiles },
                new("Observed visit, no global exploration or completion claim", visit.ClientKey, ObservedAt: visit.ObservedAt),
                visit.MapId, Category:"Visit");
        foreach(var flight in TravelEvidence.Merge(state).Flights)
            yield return new("observations","flightAccess/"+flight.Id,flight.Name,flight,
                new(flight.Evidence,flight.SourceClientKey,ObservedAt:flight.ObservedAt),Category:"FlightAccess");
        foreach (var (section, value) in TravelNavigation.ProviderSections(state))
        {
            if (section == "recipes")
            {
                foreach (var row in CraftPlanning.RecipeRows(state))
                {
                    var path = $"recipes/professions/{row.Book}/knownById/{row.Recipe["recipeId"]}";
                    var recipe = row.Recipe.DeepClone();
                    RemoveLocation(recipe);
                    var source = new GameDataProvenance("Positive learned recipe; book status=" + value.Status,
                        client, ObservedAt: row.At);
                    if (recipe.ToJsonString(Protocol.Json).Length <= 8000)
                        yield return new("observations", path, row.Name ?? path, recipe, source);
                    else
                        foreach (var leaf in Leaves(recipe, path))
                            yield return new("observations", leaf.Path, row.Name ?? leaf.Path,
                                new { path = leaf.Path, value = leaf.Value }, source);
                }
                continue;
            }
            var provenance = new GameDataProvenance("Supported character observation; status=" + value.Status,
                client, ObservedAt: value.ObservedAt);
            // Split collections and objects into addressable leaves instead of returning a whole large bank/recipe section.
            const string history="completedQuests/historicalCompletedIds/";
            const string activeQuest = "quests/active/";
            var historyProof=provenance with { Evidence="Historical quest flag only. Personal turn-in and current progress unknown. Status="+value.Status };
            foreach (var row in Leaves(value.Data, section))
            {
                int? questId=null;
                if (section=="completedQuests" && value.Status is "available" or "partial"
                    && value.Data?["historicalCompletedIds"] is JsonArray && row.Path.StartsWith(history,StringComparison.Ordinal)
                    && int.TryParse(row.Path.AsSpan(history.Length),out _) && row.Value is JsonValue flag
                    && flag.TryGetValue<int>(out var number) && number>0) questId=number;
                var proof=questId!=null ? historyProof : provenance;
                var questObservation = section == "quests" && value.Status is "available" or "partial"
                    && row.Path.StartsWith(activeQuest, StringComparison.Ordinal)
                    && row.Path.Length > activeQuest.Length && char.IsAsciiDigit(row.Path[activeQuest.Length]);
                yield return new("observations", row.Path, section + " " + row.Path,
                    new { section, path = row.Path, value.Status, value.Diagnostic, value = row.Value },
                    row.ExpiresAt is {} until ? proof with { ExpiresAt=until } : proof,
                    Category:questId!=null ? "QuestHistory" : questObservation ? "Quest" :
                        value.Status is ("available" or "partial") && IsGearInstance(section, row.Path, row.Value) ? "Gear" : null)
                    { HistoricalQuestId=questId };
            }
        }
        foreach (var item in state.ItemReferences)
            if (item.ClientKey == client && item.ExpiresAt > now && item.ResearchedAt <= now
                && ItemReferences.TryId(item.SourceUrl, out var itemId, GameProduct.Retail(state)) && itemId == item.ItemId)
                yield return new("items", item.ItemId.ToString(), item.Name, item,
                    new(item.Evidence, item.ClientKey, ObservedAt: item.ResearchedAt, ExpiresAt: item.ExpiresAt,
                        Sources: [new(item.SourceUrl, "", item.ResearchedAt)]));
        foreach (var entry in state.History)
        {
            var data = JsonSerializer.SerializeToNode(entry, Protocol.Json);
            RemoveLocation(data);
            yield return new("events", entry.SessionId + "/" + entry.Event.Sequence, entry.Event.Kind, data!,
                new("Historical supported gameplay event; not evidence of present state", ObservedAt: entry.Event.ObservedAt)
                    { Edition = GameProduct.Retail(state) ? "Retail" : "Forever" });
        }
        foreach (var point in PlayerMapSnapshot.From(state,now).Points)
            yield return new("pois", "observed:" + point.Id, point.Name, point,
                new("Supported exported map POI; not player location or a current spawn guarantee", client,
                    ObservedAt: state.MapObservation?.ObservedAt,ExpiresAt:point.MarkerExpiry), point.MapId, Category: point.Category);
        foreach (var entry in CharacterResearch.Read(state).Concat(ChatMapAnnotations.Read(state, now)
            .Select(entry => entry with { OwnerCharacterId = state.CharacterId })))
            if (entry.OwnerCharacterId == state.CharacterId && entry.ClientKey == client
                && entry.ExpiresAt > now && entry.ResearchedAt <= now)
                yield return new("research", entry.Location.Id, entry.Location.Name, entry.Location,
                    new(entry.Evidence, entry.ClientKey, ObservedAt: entry.ResearchedAt, ExpiresAt: entry.ExpiresAt,
                        Sources: entry.Location.SourceUrl is { } url ? [new(url, "", entry.ResearchedAt)] : []),
                    entry.Location.MapId, Category: entry.Location.Category);
        if (NavigationReferences.ProviderContext(state, now) is { } graph)
        {
            var provenance = new GameDataProvenance("Retained sourced navigation; not character position or completion",
                graph.ClientKey, ObservedAt: graph.ResearchedAt, ExpiresAt: graph.ExpiresAt,
                Sources: graph.Sources.Select(source => new PublicPoiSource(source.Url, "", graph.ResearchedAt)).ToList());
            foreach (var node in graph.Nodes)
                yield return new("navigation", "node:" + node.Id, node.Name, node, provenance, node.MapId, Category: "Node");
            foreach (var edge in graph.Edges)
                yield return new("navigation", "edge:" + edge.Id, edge.From + " → " + edge.To, edge, provenance, Category: edge.Mode);
            yield return new("navigation", "itinerary", "Selected itinerary", new { graph.Stops, graph.ReservedCopper,
                graph.NonTravelAdviceSteps, graph.AdviceFingerprint, graph.GoalFingerprint }, provenance, Category: "Itinerary");
        }
    }

    private static bool IsGearInstance(string section, string path, JsonNode? value)
    {
        var prefix = section switch { "equipment" => "equipment/slots/", "inventory" => "inventory/items/", _ => null };
        return prefix is not null && path.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(path.AsSpan(prefix.Length), out _)
            && value is JsonObject item && item["itemId"] is JsonValue identity
            && identity.TryGetValue<int>(out var itemId) && itemId > 0
            && item["equipLocation"] is JsonValue location && location.TryGetValue<string>(out var slot)
            && slot.StartsWith("INVTYPE_", StringComparison.Ordinal) && slot is not "INVTYPE_NON_EQUIP_IGNORE";
    }

    private static IEnumerable<(string Path, JsonNode? Value,long? ExpiresAt)> Leaves(
        JsonNode? node, string path, long? expiry=null)
    {
        // A nested offer can shorten its parent window, never extend it.
        static long? Window(JsonNode? item,long? parent)
        {
            if (item is not JsonObject obj || obj["expiresAt"] is not JsonValue end) return parent;
            if (!end.TryGetValue<long>(out var at))
            {
                if (!end.TryGetValue<int>(out var seconds)) return parent;
                at=seconds;
            }
            return at>0 ? Math.Min(parent??long.MaxValue,at) : parent;
        }
        expiry=Window(node,expiry);
        // These are player-location fields, never public reference coordinates. Explicit Chat already has its authorized location field.
        if (node is JsonObject obj)
        {
            if (obj.Count == 0) yield return (path, new JsonObject(),expiry);
            foreach (var (key, value) in obj)
            {
                if (key.Equals("x", StringComparison.OrdinalIgnoreCase) || key.Equals("y", StringComparison.OrdinalIgnoreCase)
                    || key.Equals("facing", StringComparison.OrdinalIgnoreCase) || key.Contains("position", StringComparison.OrdinalIgnoreCase)
                    || key.Contains("coordinate", StringComparison.OrdinalIgnoreCase)) continue;
                if (value is JsonArray or JsonObject)
                    foreach (var leaf in Leaves(value, path + "/" + key,expiry)) yield return leaf;
                else yield return (path + "/" + key, value,expiry);
            }
        }
        else if (node is JsonArray array)
        {
            if (array.Count == 0) yield return (path, new JsonArray(),expiry);
            for (var i = 0; i < array.Count; i++)
            {
                // Keep one coherent row (an item, recipe or quest) with its identity and requirements.
                var value = array[i]?.DeepClone();
                RemoveLocation(value);
                if (value is JsonObject && value.ToJsonString(Protocol.Json).Length > 8000)
                {
                    // Large nested trees/recipe books must remain addressable with the smaller reply
                    // budget; omitting them from the initial prompt must not make their detail unreadable.
                    foreach (var leaf in Leaves(value, path + "/" + i,expiry)) yield return leaf;
                }
                else yield return (path + "/" + i, value,Window(value,expiry));
            }
        }
        else yield return (path, node,expiry);
    }

    private static void RemoveLocation(JsonNode? node)
    {
        if (node is JsonArray array) { foreach (var child in array) RemoveLocation(child); }
        if (node is not JsonObject obj) return;
        foreach (var key in obj.Select(pair => pair.Key).ToList())
            if (key.Equals("x", StringComparison.OrdinalIgnoreCase) || key.Equals("y", StringComparison.OrdinalIgnoreCase)
                || key.Equals("facing", StringComparison.OrdinalIgnoreCase) || key.Contains("position", StringComparison.OrdinalIgnoreCase)
                || key.Contains("coordinate", StringComparison.OrdinalIgnoreCase)) obj.Remove(key);
            else RemoveLocation(obj[key]);
    }
}

/// <summary>Allowlisted local reads, with per-call and cumulative UTF-8 limits. Never inference or HTTP.</summary>
public sealed class GameDataToolSession(GameDataSnapshot snapshot, Action<string, object>? trace = null, StrategicToolSession? strategy = null, bool compactItems = false)
{
    public const int MaximumResultBytes = 16 * 1024;
    public const int MaximumSessionBytes = 128 * 1024;
    public const int MaximumCalls = 64;
    internal const int AdviceSessionBytes = 256 * 1024;
    internal bool Advice { get; init; }
    internal AdviceTravelLookup? Travel { get; init; }
    internal ResearchCheck? SearchReceipts { get; init; }
    internal Func<string, IReadOnlySet<string>, bool>? SupportsCachedAdviceSource { get; init; }
    private int calls, bytes, sourceBytes;
    private int SessionLimit => Advice ? AdviceSessionBytes : MaximumSessionBytes;
    private int LookupLimit => !Advice || SearchReceipts is null ? SessionLimit : SessionLimit - MaximumResultBytes;
    // Serialized pages belong to this immutable request only. Replays still count against both limits.
    private readonly Dictionary<string, string> pages = new(StringComparer.Ordinal);
    internal int ReusedPages { get; private set; }
    internal int ResultBytes { get { lock (gate) return bytes; } }
    private readonly HashSet<string> retrieved = new(StringComparer.Ordinal);
    internal IReadOnlySet<string> RetrievedFacts { get { lock(gate) return new HashSet<string>(retrieved); } }
    private readonly object gate = new();
    public static JsonArray Definitions() => JsonNode.Parse("""
        [{"type":"function","name":"game_data_catalog","description":"List queryable local game-data datasets and record counts for this immutable request snapshot. Read-only; no downloads.","inputSchema":{"type":"object","properties":{},"required":[],"additionalProperties":false}},
         {"type":"function","name":"game_data_query","description":"Search imported game facts and selected-character observations with provenance. Use gameData.datasets directly. Only request the catalog if missing. Use textAny instead of text for the union of up to eight related literal filters. Reuse results across steps. For bosses filter instance by slug or name. For observations filter text by section/path or item/quest name. With category Quest, use a quest observationId as a text filter. Query other observation categories separately. With category QuestHistory use text or textAny for exact numeric historical quest IDs. Missing flags are unknown. Artwork is metadata, not binary pixels. Read-only; no arbitrary filesystem, SQL, HTTP or game access.","inputSchema":{"type":"object","properties":{"dataset":{"type":"string"},"text":{"type":"string","maxLength":200},"textAny":{"type":"array","minItems":1,"maxItems":8,"items":{"type":"string","minLength":1,"maxLength":200}},"id":{"type":"string","maxLength":300},"mapId":{"type":"integer","minimum":1},"instance":{"type":"string","maxLength":200},"category":{"type":"string","maxLength":80},"offset":{"type":"integer","minimum":0},"limit":{"type":"integer","minimum":1,"maximum":50}},"required":["dataset"],"additionalProperties":false}}]
        """)!.AsArray();

    public JsonObject Invoke(string tool, JsonObject arguments) => InvokeScoped(tool, arguments, CancellationToken.None);

    internal JsonObject InvokeScoped(string tool, JsonObject arguments, CancellationToken token)
    {
        lock (gate)
        {
            if (++calls > MaximumCalls || bytes >= SessionLimit) return Error("Local lookup budget exhausted for this request. Narrow or finish the answer using existing evidence.");
            var checkingSources = tool == "check_search_sources" && SearchReceipts is not null;
            // Keep one full page available for provenance, regardless of lookup order.
            const string reserved = "Narrow the lookup or use existing data. Space is reserved for check_search_sources.";
            if (!checkingSources && bytes - sourceBytes >= LookupLimit) return Error(reserved);
            try
            {
                if (Encoding.UTF8.GetByteCount(arguments.ToJsonString()) > 4096) return Error("Tool arguments exceed the 4 KiB limit.");
                object result;
                var reused = false;
                string? pageKey = null;
                if (tool == "game_data_catalog" && arguments.Count == 0) result = snapshot.Index;
                else if (tool == "game_data_query") result = Query(arguments, out pageKey, out reused);
                else if (tool == AdviceTravelLookup.Name && Advice && Travel is not null)
                {
                    pageKey = tool + ":" + arguments.ToJsonString();
                    reused = pages.TryGetValue(pageKey, out var cached);
                    result = reused ? cached! : Travel.Compare(arguments, token);
                }
                else if (tool == "check_search_sources" && SearchReceipts is not null)
                    result = SearchReceipts.CheckUrls(arguments, snapshot.ClientKey,
                        SupportsCachedAdviceSource is { } supports ? url => supports(url, retrieved) : null,
                        issueReferences: Advice);
                else if (strategy is not null && tool.StartsWith("strategy_", StringComparison.Ordinal)) result = strategy.Invoke(tool, arguments);
                else return Error("Unknown tool or unsupported arguments.");
                var json = result is string raw ? raw : JsonSerializer.Serialize(result, Protocol.Json);
                var size = Encoding.UTF8.GetByteCount(json);
                if (size > MaximumResultBytes || bytes + size > SessionLimit) return Error("Result exceeds the local lookup budget. Narrow the query.");
                if (!checkingSources && bytes - sourceBytes + size > LookupLimit) return Error(reserved);
                bytes += size;
                if (checkingSources) sourceBytes += size;
                var parsed=JsonNode.Parse(json);
                if(tool=="game_data_query" && parsed?["dataset"]?.ToString()=="knowledge" && parsed["records"] is JsonArray page)
                    foreach(var row in page) retrieved.Add(row!["id"]!.ToString());
                if (pageKey is not null && parsed?["error"] is null)
                {
                    if (reused) ReusedPages++;
                    else pages.Add(pageKey, json);
                }
                trace?.Invoke("Local data lookup", new { tool, arguments, result = parsed, reused });
                return Output(parsed?["error"] is null, json);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or FormatException or OverflowException or JsonException or ProtocolException)
            { return Error(tool == AdviceTravelLookup.Name
                ? "Use distinct travelId values from this assessment only, in the intended order."
                : tool.StartsWith("strategy_", StringComparison.Ordinal)
                ? "Strategic proposal rejected: " + error.Message
                : "Invalid lookup arguments. Use a known dataset, short literal filters, offset >= 0 and limit 1–50."); }
        }
    }

    private string Query(JsonObject args, out string key, out bool reused)
    {
        string[] allowed = ["dataset", "text", "textAny", "id", "mapId", "instance", "category", "offset", "limit"];
        if (args.Any(pair => !allowed.Contains(pair.Key))) throw new ArgumentException();
        string? Text(string key, int max)
        {
            if (!args.ContainsKey(key)) return null;
            var value = args[key]?.GetValue<string>() ?? throw new ArgumentException();
            if (value.Length > max || value.Any(char.IsControl)) throw new ArgumentException();
            return value;
        }
        var dataset = Text("dataset", 40);
        if (!GameDataSnapshot.Datasets.Contains(dataset)) throw new ArgumentException();
        var text = Text("text", 200); var id = Text("id", 300); var instance = Text("instance", 200); var category = Text("category", 80);
        int? map = args.ContainsKey("mapId") ? args["mapId"]?.GetValue<int>() ?? throw new ArgumentException() : null;
        var offset = args["offset"]?.GetValue<int>() ?? 0; var limit = args["limit"]?.GetValue<int>() ?? 20;
        if (offset is < 0 or > 1_000_000 || limit is < 1 or > 50 || map is <= 0) throw new ArgumentException();
        string[] terms = text is null ? [] : [text];
        if (args.ContainsKey("textAny"))
        {
            if (text is not null || args["textAny"] is not JsonArray { Count: >= 1 and <= 8 } filters)
                throw new ArgumentException();
            terms = filters.Select(node => node?.GetValue<string>() ?? throw new ArgumentException()).ToArray();
            if (terms.Any(term => string.IsNullOrWhiteSpace(term) || term.Length > 200 || term.Any(char.IsControl)))
                throw new ArgumentException();
        }
        terms = terms.Select(term => term.ToUpperInvariant()).Distinct().Order(StringComparer.Ordinal).ToArray();
        key = JsonSerializer.Serialize(new { dataset, terms, id, map, instance, category, offset, limit });
        reused = pages.TryGetValue(key, out var cached);
        if (reused) return cached!;
        var historyIds=new HashSet<int>();
        var history=dataset=="observations" && string.Equals(category,"QuestHistory",StringComparison.OrdinalIgnoreCase);
        var quests = new HashSet<string>();
        var levels = new List<int>();
        var literals = new List<string>();
        foreach (var term in terms)
        {
            if (history)
            {
                if (!int.TryParse(term,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,
                        out var flag) || flag<=0) throw new ArgumentException();
                historyIds.Add(flag);
            }
            else if (dataset == "research" && int.TryParse(term, out var number) && number > 0) quests.Add(number.ToString());
            else if (dataset == "zoneLevels" && int.TryParse(term, out var level)) levels.Add(level);
            else literals.Add(term);
        }
        var rows = snapshot.Rows.Where(row => row.Dataset == dataset
            && (map is null || row.MapId == map) && (id is null || row.Id.Equals(id, StringComparison.OrdinalIgnoreCase))
            && (category is null || string.Equals(row.Category, category, StringComparison.OrdinalIgnoreCase))
            && (instance is null || (dataset == "questPlanning"
                ? string.Equals(row.Instance, instance, StringComparison.OrdinalIgnoreCase)
                : (row.Instance ?? "").Contains(instance, StringComparison.OrdinalIgnoreCase)))
            && (terms.Length == 0 || row.HistoricalQuestId is {} flag && historyIds.Contains(flag)
                || literals.Any(term => row.Search.Contains(term, StringComparison.Ordinal))
                || levels.Any(level => row.Range?.Includes(level) == true)
                || quests.Count > 0 && JsonNode.Parse(row.Json)?["data"]?["questId"] is { } quest
                    && quests.Contains(quest.ToString()))).ToList();
        // Interleave distinct observation sections before paging. A long first section
        // must not crowd every other requested subject off the first page.
        if (dataset == "observations" && literals.Count > 1)
        {
            var groups = literals.Select(term => new Queue<GameDataSnapshot.Row>(
                rows.Where(row => row.Search.Contains(term, StringComparison.Ordinal)))).ToArray();
            var seen = new HashSet<GameDataSnapshot.Row>(ReferenceEqualityComparer.Instance);
            rows.Clear();
            while (groups.Any(group => group.Count > 0))
                foreach (var group in groups)
                    while (group.TryDequeue(out var row))
                        if (seen.Add(row)) { rows.Add(row); break; }
        }
        // Account for escaped Unicode in the final wire JSON, not just unescaped record JSON.
        var selected = new List<JsonNode>(); var used = 1024;
        var sources = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var row in rows.Skip(offset).Take(limit))
        {
            var record = JsonNode.Parse(row.Json)!.AsObject();
            if (compactItems && dataset=="observations" && id is null && row.Category=="FlightAccess"
                && record["data"] is JsonObject flight && record["provenance"] is JsonObject proof)
            {
                // Preserve tri-state access and the complete original evidence on the page.
                // Exact-id lookups still return the original unchanged record.
                foreach (var field in new[]{"observedAt","sourceClientKey","evidence"})
                    if (JsonNode.DeepEquals(flight[field],proof[field])) flight.Remove(field);
                if (JsonNode.DeepEquals(flight["name"],record["name"])) flight.Remove("name");
            }
            if (compactItems && dataset=="observations" && id is null
                && (row.Id.StartsWith("inventory/items/",StringComparison.Ordinal)
                    || row.Id.StartsWith("equipment/slots/",StringComparison.Ordinal))
                && record["data"] is JsonObject observation && observation["value"] is JsonObject item
                && item["itemId"] is JsonValue)
            {
                // Filter against the complete original record. Exact id queries still
                // return the complete item instance with its link and metadata.
                record.Remove("name");
                observation.Remove("path");
                if (observation["diagnostic"] is null) observation.Remove("diagnostic");
                observation["detailsById"]=true;
                // A gear comparison page needs instance stats and location rather than full tooltip prose.
                // Exact-id lookups retain procs, requirements, restrictions and the complete item link.
                var fields = row.Category == "Gear" && string.Equals(category, "Gear", StringComparison.OrdinalIgnoreCase)
                    ? new[] { "link", "tooltip", "texture", "iconFileId" }
                    : new[] { "link", "classId", "subclassId", "itemType", "subType", "texture", "iconFileId" };
                foreach (var field in fields) item.Remove(field);
            }
            record.Remove("dataset"); // Common to the whole page.
            foreach (var field in new[] { "mapId", "instance", "category" })
                if (record[field] is null) record.Remove(field);
            var provenance = record["provenance"]!.AsObject();
            foreach (var field in provenance.Where(pair => pair.Value is null).Select(pair => pair.Key).ToList())
                provenance.Remove(field);
            var identity = provenance.ToJsonString(Protocol.Json);
            if (!sources.TryAdd(identity, selected.Count))
            {
                record.Remove("provenance");
                record["provenanceFrom"] = sources[identity];
            }
            var size = Encoding.UTF8.GetByteCount(record.ToJsonString(Protocol.Json)) + 1;
            if (used + size > MaximumResultBytes) break;
            selected.Add(record); used += size;
        }
        if (selected.Count == 0 && offset < rows.Count)
            return JsonSerializer.Serialize(new { dataset, error = "Record exceeds the response limit; it is unavailable in this bounded view.", total = rows.Count }, Protocol.Json);
        return JsonSerializer.Serialize(new { dataset, snapshot.CapturedAt, observedClientKey = snapshot.ClientKey,
            total = rows.Count, offset, nextOffset = offset + selected.Count < rows.Count ? (int?)(offset + selected.Count) : null,
            records = selected }, Protocol.Json);
    }
    internal static JsonObject Output(bool success, string text) => new() { ["success"] = success,
        ["contentItems"] = new JsonArray(new JsonObject { ["type"] = "inputText", ["text"] = text }) };
    internal static JsonObject Error(string error) => Output(false, JsonSerializer.Serialize(new { error }, Protocol.Json));
}
