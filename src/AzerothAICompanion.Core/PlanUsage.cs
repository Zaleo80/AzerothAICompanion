using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record PlanUsageWindow(string Bucket, double UsedPercent, long? DurationMinutes, long? ResetsAt)
{
    public string DurationLabel => DurationMinutes switch
    {
        10080 => "Weekly",
        1440 => "Daily",
        > 0 => DurationFormat.FromMinutes(DurationMinutes.Value),
        _ => "Window"
    };
}

/// <summary>Account quota reported by the pinned official helper, separate from local token counts.</summary>
public sealed record PlanUsage(List<PlanUsageWindow> Windows)
{
    public PlanUsageWindow? MostUsed => Windows.OrderByDescending(w => w.UsedPercent)
        .ThenBy(w => w.ResetsAt ?? long.MaxValue).FirstOrDefault();

    public static PlanUsage Read(JsonObject response, string model)
    {
        var windows = new List<PlanUsageWindow>();
        var buckets = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        if (response["rateLimits"] is JsonObject legacy)
            buckets[Text(legacy["limitId"]) ?? "codex"] = legacy;
        if (response["rateLimitsByLimitId"] is JsonObject multiple)
            foreach (var (id, value) in multiple)
                if (value is JsonObject bucket) buckets[id] = bucket;
        foreach (var (id, bucket) in buckets)
        {
            // Shared Codex allowance and an explicitly matching model bucket can both constrain this request.
            // Do not display unrelated model or review quotas as the active model's consumption.
            if (id != "codex" && id != model && Text(bucket["normalModelSlug"]) != model) continue;
            var name = Text(bucket["limitName"]) ?? id;
            foreach (var field in new[] { "primary", "secondary" })
            {
                if (bucket[field] is not JsonObject window || Number(window["usedPercent"]) is not { } used) continue;
                windows.Add(new(name, used, Integer(window["windowDurationMins"]), Integer(window["resetsAt"])));
            }
        }
        return new(windows);
    }

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
    private static double? Number(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (value.TryGetValue<double>(out var number) && double.IsFinite(number) && number >= 0) return number;
        if (value.TryGetValue<int>(out var integer) && integer >= 0) return integer;
        return value.TryGetValue<long>(out var large) && large >= 0 ? large : null;
    }
    private static long? Integer(JsonNode? node)
    {
        var number = Number(node);
        return number is > 0 and < long.MaxValue && number == Math.Truncate(number.Value) ? (long)number.Value : null;
    }
}
