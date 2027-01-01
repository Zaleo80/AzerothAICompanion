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
    private int attempts;
    private SubscriptionModels.Choice? initialChoice;
    private TurnMetrics? initialMetrics;
    private TurnMetrics? repairedAdvice;
    internal SelectionFeedback() => Slot.Value = this;
    public void Dispose() => Slot.Value = previous;

    internal void Begin(SubscriptionModels.Choice choice)
    {
        if (attempts == 1)
            (initialChoice, initialMetrics) = (Choice, Metrics);
        attempts++;
        Choice = choice;
        Metrics = null;
    }

    internal void ResolveAdviceRepair(bool retainedOriginal)
    {
        if (attempts != 2 || initialChoice is null || Choice?.Name != initialChoice.Name ||
            initialMetrics is not { Outcome: "Parsed", Effort: { Length: > 0 } effort } first ||
            Metrics is not { Outcome: "Parsed" } second || second.Effort != effort || second.Edition != first.Edition ||
            first.DurationMs <= 0 || second.DurationMs <= 0 || first.DurationMs > long.MaxValue - second.DurationMs)
            return;

        // Attribute quality to the published draft and charge both turns to the same pair.
        repairedAdvice = (retainedOriginal ? first : second) with
        {
            DurationMs = first.DurationMs + second.DurationMs,
            Usage = CombinedUsage(first.Usage, second.Usage)
        };
    }

    internal void ConfirmPublishedAdvice(CharacterState state, Recommendation answer, long now, CharacterState capturedIntent)
    {
        TurnMetrics? Confirm(TurnMetrics? metrics)
        {
            if (metrics is not { Links: { } links }) return metrics;
            try { return metrics with { Links = links.ConfirmPublishedAdvice(state, answer, now, capturedIntent) }; }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or ProtocolException)
            {
                // Optional learning cannot invalidate a published result.
                return null;
            }
        }
        if (attempts == 1) Metrics = Confirm(Metrics);
        else repairedAdvice = Confirm(repairedAdvice);
    }

    internal void Complete(bool applied, bool rejected = false)
    {
        if (attempts <= 1)
        {
            if (rejected) Choice?.Rejected();
            else if (applied && Metrics is { Outcome: "Parsed" } metrics) Choice?.Applied(metrics);
        }
        else if (attempts == 2 && applied && repairedAdvice is { } sample) initialChoice?.Applied(sample);

        Choice = null;
        initialChoice = null;
        repairedAdvice = null;
    }

    private static TokenUsage? CombinedUsage(TokenUsage? first, TokenUsage? second)
    {
        if (first is not { TotalTokens: > 0 } || second is not { TotalTokens: > 0 }) return null;
        try
        {
            return checked(new TokenUsage(first.InputTokens + second.InputTokens,
                first.OutputTokens + second.OutputTokens, first.TotalTokens + second.TotalTokens,
                first.CachedInputTokens + second.CachedInputTokens,
                first.ReasoningOutputTokens + second.ReasoningOutputTokens));
        }
        catch (OverflowException) { return null; }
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

    internal readonly record struct TaskKind(string Activity, bool Images, bool Objective, bool Setup,
        string? AdviceProfile = null, bool RoutineAdvice = false);
    private readonly record struct Key(string Client, TaskKind Task, string Model, string? Effort);
    private sealed record Sample(long Milliseconds, long? Tokens, bool Complete, int[] Quality);
    private readonly Dictionary<Key, Queue<Sample>> history = [];
    private readonly Dictionary<Key, string> plannedEfforts = [];
    private readonly HashSet<Key> failed = [];

    internal SubscriptionModels.Choice Select(string client, TaskKind task, string? manual,
        string top, string routine, string efficient, IReadOnlyList<string> compatible,
        string effort, IReadOnlyDictionary<string, string[]> efforts, long now)
    {
        string[] Supported(string name) => efforts.GetValueOrDefault(name) ?? [];
        string? Requested(string name) => Supported(name).Contains(effort) ? effort : null;
        Key Id(string name, string? chosen = null) => new(client, task, name, chosen);
        Key Policy(string name) => Id(name, Requested(name));
        Key Measurement(Key option) => option.Effort is null &&
            plannedEfforts.TryGetValue(option, out var observedEffort) && Supported(option.Model).Contains(observedEffort)
                ? option with { Effort = observedEffort } : option;
        double? Usage(string name) => limits is null || now - observed is < 0 or > 120 ? null :
            PlanUsage.Read(limits, name).Windows.Where(w => w.ResetsAt is null || w.ResetsAt > now)
                .Select(w => (double?)w.UsedPercent).Max();

        lock (gate)
        {
            var pressure = Usage(routine) >= 80;
            var baseline = Policy(manual ?? (pressure && Usage(efficient) is not >= 100 &&
                !history.ContainsKey(Measurement(Policy(routine))) ? efficient : routine));
            var reason = manual is not null ? "Manual model" : baseline.Model != routine ? "Quota efficiency" :
                baseline.Model == top ? "Planning or highest compatible" : "Routine task";
            if (manual is null && (failed.Contains(Measurement(baseline)) || failed.Contains(Measurement(Policy(routine)))))
                (baseline, reason) = (Policy(top), "Previous validation rejection");
            var referenceKey = Measurement(baseline);
            var selected = baseline;
            var best = 1.0;
            var quota = pressure || Usage(baseline.Model) >= 80;
            // Compare measured pairs against the policy baseline. Never run extra turns
            // for exploration or relax quality requirements under quota pressure.
            if (!failed.Contains(referenceKey) && history.TryGetValue(referenceKey, out var reference) && reference.Count >= 3)
            {
                var candidates = compatible.Where(name => manual is null || name == manual)
                    .SelectMany(name => effort == SubscriptionModels.Automatic
                        ? Supported(name).Select(level => Id(name, level)).Prepend(Policy(name))
                        : [Policy(name)]);
                foreach (var candidate in candidates)
                {
                    var key = Measurement(candidate);
                    if (key == referenceKey || failed.Contains(key) || Usage(candidate.Model) >= 100 ||
                        !history.TryGetValue(key, out var samples) || samples.Count < 3 || samples.Any(s => !s.Complete)) continue;
                    if (Enumerable.Range(0, reference.Peek().Quality.Length).Any(i =>
                        samples.Average(s => s.Quality[i]) < reference.Average(s => s.Quality[i]))) continue;
                    var speed = samples.Average(s => s.Milliseconds) / reference.Average(s => s.Milliseconds);
                    var metered = samples.All(s => s.Tokens > 0) && reference.All(s => s.Tokens > 0);
                    var volume = metered ? samples.Average(s => (double)s.Tokens!.Value) /
                        reference.Average(s => (double)s.Tokens!.Value) : 1;
                    var conserve = quota || Usage(candidate.Model) >= 80;
                    if (conserve && (!metered || volume > 1)) continue;
                    var score = conserve ? 0.25 * speed + 0.75 * volume : 0.7 * speed + 0.3 * volume;
                    if (score <= 0.9 && score < best)
                        (selected, best, reason) = (candidate, score, "Comparable validated quality");
                }
            }
            var selectedKey = Measurement(selected);
            var used = Usage(selected.Model);
            var count = history.GetValueOrDefault(selectedKey)?.Count ?? 0;
            var usageLabel = used is double percent ? FormattableString.Invariant($"{percent:0.#}%") : "unknown";
            var detail = FormattableString.Invariant(
                $"{reason}, samples={count}, usage={usageLabel}, baseline={baseline.Model}/{referenceKey.Effort ?? "policy"}, relative score={best:F2}");
            return new(selected.Model, selected.Effort, detail, () => { lock (gate) failed.Add(selectedKey); }, metrics =>
            {
                if (metrics.DurationMs <= 0 || metrics.Links is not { } links) return;
                // A valid deferral remains valid, but cannot qualify a different model
                // for a planning task on the strength of a fast empty response.
                var complete = links.ConcreteResult != false && !links.Unresolved &&
                    (task.Activity != "Advice" || (links.Reviewed.Count == StrategicOpportunities.Domains.Length &&
                        links.Reviewed.ToHashSet(StringComparer.Ordinal).SetEquals(GameplayCatalog.ReviewKeys) &&
                        links.Steps > 0 && links.Steps == links.Accounted)) &&
                    (task.Activity != "Navigation" || links.Routed == links.TravelSteps);
                var advice = task.Activity == "Advice";
                int[] quality = [links.ConcreteResult == false || links.Unresolved ? 0 : 1,
                    links.ResearchedWithSources == true ? 1 : 0, links.Reviewed.Count,
                    advice ? links.PublishedQuestPhases : links.Steps,
                    advice ? links.PublishedGoals : links.Accounted,
                    advice ? links.PublishedGoalWeight : 0, advice ? links.PublishedPriorityGoals : 0,
                    advice && links.PublishedQuestAdvice ? 1 : 0, advice && links.PublishedProfessionAdvice ? 1 : 0,
                    advice && links.PublishedGearAdvice ? 1 : 0, advice && links.PublishedInventoryAdvice ? 1 : 0,
                    links.Secondary.Count, links.CombinedSteps ?? 0,
                    links.Shared.Count, links.GoalLinked.Count, links.Selected.Count, links.Navigation.Count, links.NavigationBenefits.Count,
                    links.ChatBenefits.Count, links.ChatStep.Count, links.ChatMatch.Count, links.Routed,
                    links.HasChatRoute ? 1 : 0, !advice && links.HasPins ? 1 : 0,
                    advice ? links.PublishedLocations ?? links.GroundedDestinations : links.GroundedDestinations];
                lock (gate)
                {
                    var actual = metrics.Effort is { } level && Supported(selected.Model).Contains(level) ? level : selected.Effort;
                    if (selected.Effort is null && actual is not null) plannedEfforts[selected] = actual;
                    var key = selected with { Effort = actual };
                    if (!history.TryGetValue(key, out var queue)) history.Add(key, queue = new());
                    if (queue.Count >= 8) queue.Dequeue();
                    queue.Enqueue(new(metrics.DurationMs, metrics.Usage?.TotalTokens, complete, quality));
                }
            });
        }
    }
}
