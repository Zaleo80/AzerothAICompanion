using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.CompilerServices;
using System.Collections.Concurrent;

namespace AzerothAICompanion.Core;

// Keep reports scoped to the signed-in connection. A late notification from a
// previous account can update only its detached instance.
internal sealed class ModelWindows
{
    private static readonly ConditionalWeakTable<ICodexRpc, ModelWindows> Sessions = new();
    private readonly ConcurrentDictionary<string, long> values = new(StringComparer.Ordinal);
    internal static ModelWindows For(ICodexRpc rpc) => Sessions.GetOrCreateValue(rpc);
    internal static void Reset(ICodexRpc rpc) => Sessions.Remove(rpc);
    internal long Read(string model) => values.GetValueOrDefault(model);
    internal void Observe(string model, JsonNode? value, bool catalog = false)
    {
        if (!long.TryParse(value?.ToString(), out var tokens) || tokens is <= 0 or > int.MaxValue) return;
        if (catalog) values.TryAdd(model, tokens);
        else values[model] = tokens;
    }
}

// Soft targets apply to the variable text input. Static contracts are measured separately.
// No truncation of player text, decisions, evidence or required response fields.
internal readonly record struct RequestContextBudget(int TargetTokens, long Window = 0, long History = 0, long Overhead = 0)
{
    private const int EstimatedBytesPerToken = 3;

    internal static RequestContextBudget For(string task) => new(task switch
    {
        "chat" or "bankChat" or "setup" => 4000,
        "navigation" => 6000,
        _ => 10000
    });

    internal RequestContextBudget Fit(long window, long history, long contractBytes)
    {
        if (window <= 0) return this;
        var overhead = (contractBytes + EstimatedBytesPerToken - 1) / EstimatedBytesPerToken;
        // A soft allocation for optional detail. Leave room for output, tools, images and research.
        var remaining = Math.Max(0, window - Math.Min(window, history) - overhead);
        return new((int)(remaining / 4), window, history, overhead);
    }

    internal string Project(string input, CharacterState state,
        IReadOnlyDictionary<string, ObservedSection>? changed, Plan plan)
    {
        if (plan.Task is "navigation" or "setup") return input;
        var root = JsonNode.Parse(input)!.AsObject();
        // In a reused thread a null can explicitly clear a prior value.
        if (changed is null)
            foreach (var key in root.Where(pair => pair.Value is null).Select(pair => pair.Key).ToArray())
                root.Remove(key);

        if (root["strategicContext"] is JsonObject strategy)
        {
            if (strategy["resources"] is JsonObject resources && root["carriedBags"]?["items"] is JsonArray items)
                ShareCounts(resources, items);
            if (root["characterPreferences"]?["goalPreferences"] is JsonObject profile &&
                strategy["preferences"] is JsonObject effective)
            {
                foreach (var name in new[] { "version", "scope", "hardConstraints", "companion", "adaptation", "focus" })
                    if (effective.ContainsKey(name) && JsonNode.DeepEquals(profile[name], effective[name]))
                        profile.Remove(name);
                profile["sharedFieldsFrom"] = "strategicContext.preferences";
            }
        }

        if (plan.Task == "advice" && Encoding.UTF8.GetByteCount(input) > For("advice").TargetTokens * EstimatedBytesPerToken)
        {
            // Apply after the coverage and destination checks have consumed the named fields.
            // The raw observations and paths used to validate gameplayCheck never change.
            Pack(root, changed is null ? "observedEvents" : "events");
            Pack(root["questPlanning"] as JsonObject, "quests");
            foreach (var name in new[] { "allocated", "choices", "skills" })
                Pack(root["development"] as JsonObject, name);
            if (root["sections"]?["equipmentSets"]?["data"]?["sets"] is JsonArray sets)
                foreach (var set in sets.OfType<JsonObject>()) Pack(set, "slots");
        }

        var result = root.ToJsonString(Protocol.Json);
        if (Encoding.UTF8.GetByteCount(result) <= TargetTokens * EstimatedBytesPerToken) return result;
        // Only move optional observation detail to the existing immutable lookup snapshot.
        // Never expand a section or replace an earlier, more restrictive engine limit.
        var smaller = CompactAdviceContext.Sections(state, changed, Math.Min(plan.SectionLimit, 256),
            Math.Min(plan.ScalarLimit, 120));
        if (root["sections"] is JsonObject sections)
            foreach (var (key, value) in smaller)
            {
                if (value.Data?["detailAvailable"] is not JsonValue flag || !flag.TryGetValue<bool>(out var lookup)
                    || !lookup || sections[key] is not JsonObject previous) continue;
                var candidate = JsonSerializer.SerializeToNode(value, Protocol.Json)!;
                if (Size(candidate) < Size(previous)) sections[key] = candidate;
            }
        return root.ToJsonString(Protocol.Json);
    }

    // Send repeated keys once. Require identical fields so missing and explicit null stay distinct.
    private static void Pack(JsonObject? parent, string name)
    {
        if (parent?[name] is not JsonArray { Count: >= 8 } rows || rows[0] is not JsonObject first ||
            first.Count == 0 || Size(rows) < 1024) return;
        var columns = first.Select(pair => pair.Key).ToArray();
        var values = new JsonArray();
        foreach (var item in rows)
        {
            if (item is not JsonObject row || row.Count != columns.Length || !columns.All(row.ContainsKey)) return;
            values.Add(new JsonArray(columns.Select(key => row[key]?.DeepClone()).ToArray()));
        }
        var table = new JsonObject { ["columns"] = JsonSerializer.SerializeToNode(columns), ["rows"] = values };
        if (Size(table) < Size(rows)) parent[name] = table;
    }

    private static void ShareCounts(JsonObject resources, JsonArray items)
    {
        if (resources["carriedItems"] is not JsonObject carried || carried.Count == 0 ||
            resources["availableItems"] is not JsonObject available) return;
        // Legacy bags, missing counts and incomplete scans can disagree. Only alias exact matches.
        var counts = new JsonObject();
        foreach (var item in items)
        {
            if (item?["itemId"] is not JsonValue id || item["count"] is not JsonValue count) return;
            counts[id.ToString()] = count.DeepClone();
        }
        if (!JsonNode.DeepEquals(carried, counts)) return;
        if (JsonNode.DeepEquals(available, carried))
        {
            resources.Remove("availableItems");
            resources["availableItemsFrom"] = "carriedBags.items (itemId, count)";
        }
        resources.Remove("carriedItems");
        resources["carriedItemsFrom"] = "carriedBags.items (itemId, count)";
    }

    private static int Size(JsonNode? node) => JsonSerializer.SerializeToUtf8Bytes(node, Protocol.Json).Length;

    internal object Measure(string input, Plan plan, JsonObject schema, int toolBytes, int instructionBytes)
    {
        var root = JsonNode.Parse(input)!.AsObject();
        static int Estimate(int bytes) => (bytes + EstimatedBytesPerToken - 1) / EstimatedBytesPerToken;
        var inputBytes = Encoding.UTF8.GetByteCount(input);
        var schemaBytes = Size(schema);
        return new
        {
            plan.Task, targetInputTokens = TargetTokens, inputBytes, overSoftTarget = inputBytes > TargetTokens * EstimatedBytesPerToken,
            modelContextWindow = Window > 0 ? Window : (long?)null, estimatedHistoryTokens = History, estimatedContractTokens = Overhead,
            estimateBytesPerToken = EstimatedBytesPerToken, instructionBytes,
            estimatedInputTokens = Estimate(inputBytes),
            estimatedTextTokens = Estimate(inputBytes + instructionBytes + toolBytes + schemaBytes),
            toolDefinitionBytes = toolBytes, schemaBytes,
            fieldBytes = root.ToDictionary(field => field.Key, field => Size(field.Value))
        };
    }
}
