using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

// One scope per host request. Only the final applied result is a positive sample.
internal sealed class SelectionFeedback : IDisposable
{
    private static readonly AsyncLocal<SelectionFeedback?> Slot = new();
    private readonly SelectionFeedback? previous = Slot.Value;
    internal static SelectionFeedback? Current => Slot.Value;
    internal SubscriptionModels.Choice? Choice;
    internal TurnMetrics? Metrics;
    internal SelectionFeedback() => Slot.Value = this;
    public void Dispose() => Slot.Value = previous;
    internal void Complete(bool applied, bool rejected = false)
    {
        if (rejected) Choice?.Rejected();
        else if (applied && Metrics is { Outcome: "Parsed" } metrics) Choice?.Applied(metrics);
        Choice = null;
    }
}

internal sealed class SelectionHistory
{
    private static readonly ConditionalWeakTable<ICodexRpc, SelectionHistory> Sessions = new();
    internal static SelectionHistory For(ICodexRpc rpc) => Sessions.GetOrCreateValue(rpc);
    internal static void Reset(ICodexRpc rpc) => Sessions.Remove(rpc);

    private readonly object gate = new();
    private JsonObject? limits;
    private long observed;
    internal void Observe(JsonObject? response, long now)
    {
        lock (gate) (limits, observed) = (response, now);
    }

    internal readonly record struct TaskKind(string Activity, bool Images, bool Objective, bool Setup);
    private readonly record struct Key(string Client, TaskKind Task, string Model);
    private sealed record Sample(long Milliseconds, long? Tokens, bool Complete, int[] Quality);
    private readonly Dictionary<Key, Queue<Sample>> history = [];
    private readonly HashSet<Key> failed = [];

    internal SubscriptionModels.Choice Select(string client, TaskKind task, string? manual,
        string top, string routine, string efficient, IReadOnlyList<string> compatible, long now)
    {
        Key Id(string name) => new(client, task, name);
        double? Usage(string name) => limits is null || now - observed is < 0 or > 120 ? null :
            PlanUsage.Read(limits, name).Windows.Where(w => w.ResetsAt is null || w.ResetsAt > now)
                .Select(w => (double?)w.UsedPercent).Max();

        lock (gate)
        {
            var pressure = Usage(routine) >= 80;
            var baseline = pressure && Usage(efficient) is not >= 100 &&
                !history.ContainsKey(Id(routine)) ? efficient : routine;
            var reason = baseline != routine ? "Quota efficiency" :
                baseline == top ? "Planning or highest compatible" : "Routine task";
            if (failed.Contains(Id(baseline)) || failed.Contains(Id(routine)))
                (baseline, reason) = (top, "Previous validation rejection");
            var selected = baseline;
            var best = 1.0;
            var quota = pressure || Usage(baseline) >= 80;
            // Do not probe a weaker model. Compare only observed, compatible alternatives
            // against the catalog choice, never against a chain of successive downgrades.
            if (manual is null && !failed.Contains(Id(routine)) && history.TryGetValue(Id(baseline), out var reference) && reference.Count >= 3)
            {
                foreach (var name in compatible)
                {
                    if (name == baseline || failed.Contains(Id(name)) || Usage(name) >= 100 ||
                        !history.TryGetValue(Id(name), out var samples) || samples.Count < 3 || samples.Any(s => !s.Complete)) continue;
                    if (Enumerable.Range(0, reference.Peek().Quality.Length).Any(i =>
                        samples.Average(s => s.Quality[i]) < reference.Average(s => s.Quality[i]))) continue;
                    var speed = samples.Average(s => s.Milliseconds) / reference.Average(s => s.Milliseconds);
                    var metered = samples.All(s => s.Tokens > 0) && reference.All(s => s.Tokens > 0);
                    var volume = metered ? samples.Average(s => (double)s.Tokens!.Value) /
                        reference.Average(s => (double)s.Tokens!.Value) : 1;
                    var conserve = quota || Usage(name) >= 80;
                    if (conserve && (!metered || volume > 1)) continue;
                    var score = conserve ? 0.25 * speed + 0.75 * volume : 0.7 * speed + 0.3 * volume;
                    if (score <= 0.9 && score < best)
                        (selected, best, reason) = (name, score, "Comparable validated quality");
                }
            }
            if (manual is not null) (selected, reason) = (manual, "Manual");
            var key = Id(selected);
            var used = Usage(selected);
            var count = history.GetValueOrDefault(key)?.Count ?? 0;
            var usageLabel = used is double percent ? FormattableString.Invariant($"{percent:0.#}%") : "unknown";
            var detail = FormattableString.Invariant(
                $"{reason}, samples={count}, usage={usageLabel}, baseline={baseline}, relative score={best:F2}");
            return new(selected, detail, () => { lock (gate) failed.Add(key); }, metrics =>
            {
                if (metrics.DurationMs <= 0 || metrics.Links is not { } links) return;
                // A valid deferral remains valid, but cannot qualify a different model
                // for a planning task on the strength of a fast empty response.
                var complete = links.ConcreteResult != false && !links.Unresolved &&
                    (task.Activity != "Advice" || (links.Reviewed.Count == StrategicOpportunities.Domains.Length &&
                        links.Steps > 0 && links.Steps == links.Accounted)) &&
                    (task.Activity != "Navigation" || links.Routed == links.TravelSteps);
                int[] quality = [links.ConcreteResult == false || links.Unresolved ? 0 : 1,
                    links.ResearchedWithSources == true ? 1 : 0, links.Reviewed.Count,
                    links.Steps, links.Accounted, links.Secondary.Count, links.CombinedSteps ?? 0,
                    links.Shared.Count, links.GoalLinked.Count, links.Selected.Count, links.Navigation.Count, links.NavigationBenefits.Count,
                    links.ChatBenefits.Count, links.ChatStep.Count, links.ChatMatch.Count, links.Routed,
                    links.HasChatRoute ? 1 : 0, links.HasPins ? 1 : 0];
                lock (gate)
                {
                    if (!history.TryGetValue(key, out var queue)) history.Add(key, queue = new());
                    if (queue.Count >= 8) queue.Dequeue();
                    queue.Enqueue(new(metrics.DurationMs, metrics.Usage?.TotalTokens, complete, quality));
                }
            });
        }
    }
}
