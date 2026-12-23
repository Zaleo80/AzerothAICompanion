using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>Provider-reported counts; cached input and reasoning are already included in the total.</summary>
public sealed record TokenUsage(long InputTokens, long OutputTokens, long TotalTokens,
    long CachedInputTokens = 0, long ReasoningOutputTokens = 0)
{
    internal static TokenUsage? Difference(TokenUsage? current,TokenUsage? previous)
    {
        if(current is null || previous is null || current.TotalTokens<previous.TotalTokens
            || current.InputTokens<previous.InputTokens || current.OutputTokens<previous.OutputTokens
            || current.CachedInputTokens<previous.CachedInputTokens || current.ReasoningOutputTokens<previous.ReasoningOutputTokens)
            return null;
        return new(current.InputTokens-previous.InputTokens,current.OutputTokens-previous.OutputTokens,
            current.TotalTokens-previous.TotalTokens,current.CachedInputTokens-previous.CachedInputTokens,
            current.ReasoningOutputTokens-previous.ReasoningOutputTokens);
    }

    public static TokenUsage? Read(JsonNode? data)
    {
        if (data is not JsonObject usage) return null;
        long? Count(string name) => ReadCount(usage[name]);
        var total = Count("totalTokens");
        var input = Count("inputTokens");
        var output = Count("outputTokens");
        if (total is null || input is null || output is null) return null;
        var cached = Count("cachedInputTokens") ?? 0;
        var reasoning = Count("reasoningOutputTokens") ?? 0;
        return new(input.Value, output.Value, total.Value, cached, reasoning);
    }

    private static long? ReadCount(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (value.TryGetValue<long>(out var count) && count >= 0) return count;
        return value.TryGetValue<int>(out var small) && small >= 0 ? small : null;
    }
}

/// <summary>A cumulative Codex thread scope replaces its previous count.</summary>
public sealed record TokenUsageReport(string Provider, string Scope, TokenUsage? Usage, string? ResolvesScope = null);
public sealed record TokenUsageSnapshot(TokenUsage Usage, long UnreportedRequests, long? Since);
