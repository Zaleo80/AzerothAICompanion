using System.Text;
using System.Text.Json;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed record ModelComparison(string Model, string Edition, List<ModelComparison.Sample> Turns)
{
    internal sealed record Sample(string Activity, TurnMetrics Metrics, string Status);
    internal int Applied => Turns.Count(t => t.Status == "Applied");
    internal int Rejected => Turns.Count(t => t.Status == "Rejected");
    internal int Restored => Turns.Count(t => t.Status == "Applied" && t.Metrics.Restored.Count > 0);
    internal int Failed => Turns.Count(t => t.Status is "Failed" or "Interrupted");
    internal string Window => Turns.Select(t => t.Metrics.Window).FirstOrDefault(w => w > 0) is > 0 and var size
        ? size.ToString("N0") : "Unknown";

    // Match final host decisions to the actual model, even when Settings says Automatic.
    internal static List<ModelComparison> Read(IEnumerable<LlmCommunication> entries)
    {
        var decisions = new Dictionary<(string, string), string>();
        var samples = new List<(string Model, Sample Turn)>();
        foreach (var e in entries.OrderByDescending(e => e.Id))
        {
            var key = (e.CharacterId, e.RequestId);
            if (e.Stage is "Applied" or "Rejected" or "Superseded")
                decisions.TryAdd(key, e.Stage);
            if (e.Stage != "Model metrics") continue;
            try
            {
                if (JsonSerializer.Deserialize<TurnMetrics>(e.Detail, Protocol.Json) is not
                    { Edition: not null, Restored: not null } m) continue;
                var status = decisions.Remove(key, out var decision) && m.Outcome == "Parsed" ? decision : m.Outcome;
                samples.Add((e.Model, new(e.Activity, m, status)));
            }
            catch (JsonException) { /* Ignore incomplete retained samples. */ }
        }
        return samples.GroupBy(t => (t.Model, t.Turn.Metrics.Edition))
            .Select(g => new ModelComparison(g.Key.Model, g.Key.Edition, g.Select(t => t.Turn).ToList())).ToList();
    }

    internal string Report()
    {
        var text = new StringBuilder();
        var applied = Turns.Where(t => t.Status == "Applied" && t.Metrics.Links is not null).ToList();
        var links = applied.Select(t => t.Metrics.Links!).ToList();
        var usage = Turns.Select(t => t.Metrics.Usage).OfType<TokenUsage>().ToList();
        string Average(Func<TokenUsage, long> field) => usage.Count == 0 ? "—" : usage.Average(field).ToString("N0");
        var completed = Applied + Rejected;
        var rate = completed == 0 ? "—" : ((double)Rejected / completed).ToString("P1");
        text.AppendLine($"{Model}  /  {Edition}     {Turns.Count} recent turns     Rejected among applied + rejected: {rate}");
        text.AppendLine($"Mean reported tokens ({usage.Count}/{Turns.Count} turns)   In {Average(t => t.InputTokens)}   Out {Average(t => t.OutputTokens)}   Total {Average(t => t.TotalTokens)}");
        var latest = Turns[0].Metrics;
        var pressure = latest.LastInput > 0 && latest.Window > 0 ? $" ({(double)latest.LastInput / latest.Window:P1})" : "";
        text.AppendLine($"Context window {Window}    Latest input {(latest.LastInput > 0 ? latest.LastInput.ToString("N0") : "unknown")}{pressure}    Latest soft input target {latest.Target:N0}");
        text.AppendLine($"Searches {Turns.Sum(t => t.Metrics.Searches)}    Local lookups {Turns.Sum(t => t.Metrics.Lookups)}    Weight proposals {links.Count(l => l.HasProposal)}");
        text.AppendLine($"Exact repeats among visible web actions {Turns.Sum(t => t.Metrics.RepeatedSearches)}/{Turns.Sum(t => t.Metrics.IdentifiedSearches)}    Reused local pages {Turns.Sum(t => t.Metrics.ReusedPages)}");
        text.AppendLine();
        text.AppendLine("Activity          Effort     Turns   Applied  Rejected  Failed  Other   Fixed   Avg sec");
        foreach (var group in Turns.GroupBy(t => (t.Activity, Effort: t.Metrics.Effort ?? "Unknown"))
            .OrderBy(g => g.Key.Activity).ThenBy(g => g.Key.Effort))
        {
            var row = new ModelComparison(Model, Edition, group.ToList());
            text.AppendLine($"{group.Key.Activity,-17} {group.Key.Effort,-10}{row.Turns.Count,6}{row.Applied,10}{row.Rejected,10}{row.Failed,8}{row.Turns.Count-row.Applied-row.Rejected-row.Failed,7}{row.Restored,8}{group.Average(t => t.Metrics.DurationMs) / 1000,10:F1}");
        }
        text.AppendLine("Failed includes interruptions. Other includes superseded turns and replies without a final decision.");
        text.AppendLine("Fixed counts applied turns with a field restored locally from the same reply.");
        foreach (var field in applied.SelectMany(t => t.Metrics.Restored).GroupBy(name => name))
            text.AppendLine($"  {field.Key}  × {field.Count()}");
        text.AppendLine();
        text.AppendLine("Applied replies only   ·   Each domain counts at most once per turn");
        foreach (var group in applied.Where(t => t.Metrics.Links!.ConcreteResult.HasValue).GroupBy(t => t.Activity))
            text.AppendLine($"{group.Key} with concrete output {group.Count(t => t.Metrics.Links!.ConcreteResult == true)}/{group.Count()} measured");
        text.AppendLine("Concrete output means steps without unresolved bindings, sourced stops, parsed pins or staged goals. Chat correctness needs review.");
        foreach (var group in Turns.Where(t => t.Metrics.LocationResult != null).GroupBy(t => (t.Status, t.Metrics.LocationResult)))
            text.AppendLine($"Map search ({group.Key.Status})  {group.Key.LocationResult}  × {group.Count()}");
        var advice = applied.Where(t => t.Activity == "Advice").Select(t => t.Metrics.Links!).ToList();
        var current = advice.Where(a => a.Reviewed.ToHashSet(StringComparer.Ordinal).SetEquals(GameplayCatalog.ReviewKeys)).ToList();
        var earlier = advice.Count(a => a.Reviewed.ToHashSet(StringComparer.Ordinal).SetEquals(GameplayCatalog.LegacyKeys));
        text.AppendLine($"Complete gameplay reviews   Current ({GameplayCatalog.ReviewKeys.Count} checks) {current.Count}    Earlier ({GameplayCatalog.LegacyKeys.Count} checks) {earlier}    Other {advice.Count - current.Count - earlier}");
        foreach (var domain in GameplayCatalog.Domains)
        {
            var selected = current.Count(turn => turn.Selected.Any(key => GameplayCatalog.DomainFor(key) == domain.Id));
            text.AppendLine($"{domain.Name,-40} selected in {selected}/{current.Count} current reviews");
        }
        text.AppendLine($"Steps combining domains {advice.Sum(l => l.CombinedSteps ?? 0)}/{advice.Where(l => l.CombinedSteps.HasValue).Sum(l => l.Steps)} measured");
        text.AppendLine($"Advice with steps {advice.Count(l => l.Steps > 0)}/{advice.Count}    Multiple domains selected {advice.Count(l => l.Selected.Count > 1)}    Explicitly linked {advice.Count(l => l.Shared.Count > 0)}");
        text.AppendLine($"Advice with observed search and citations {advice.Count(l => l.ResearchedWithSources == true)}/{advice.Count(l => l.ResearchedWithSources.HasValue)} measured");
        text.AppendLine($"Accounted steps {links.Sum(l => l.Accounted)}/{links.Sum(l => l.Steps)}    Navigation stops matched {links.Sum(l => l.Routed)}/{links.Sum(l => l.TravelSteps)} travel steps    Chat routes {links.Count(l => l.HasChatRoute)}");
        text.AppendLine($"Map searches with pins {applied.Count(t => t.Activity == "Map search" && t.Metrics.Links!.HasPins)}/{applied.Count(t => t.Activity == "Map search")}    Unresolved bindings or route evidence {links.Count(l => l.Unresolved)}");
        text.AppendLine("Independent checks across all retained formats");
        text.AppendLine("Domain                  Review   Feasible   Goal   Plan   Shared   Nav   Asked   Match");
        foreach (var d in StrategicOpportunities.Domains)
        {
            int Count(Func<TurnLinks, List<string>> column) => links.Count(l => column(l).Contains(d));
            text.AppendLine($"{d,-23}{Count(l => l.Reviewed),7}{Count(l => l.Feasible),11}{Count(l => l.GoalLinked),7}{Count(l => l.Selected),7}{Count(l => l.Shared),9}{Count(l => l.Navigation),6}{Count(l => l.ChatStep),8}{Count(l => l.ChatMatch),8}");
        }
        text.AppendLine();
        text.AppendLine("Review = assessed. Feasible = available. Goal = linked to a weighted goal. Plan = selected.");
        text.AppendLine("Shared = selected domains share a step, objective or weighted goal. Nav = matching plan stop.");
        text.AppendLine("Asked = Chat about a current step. Match = Chat pin or route shares its quest and phase with the plan.");
        text.AppendLine("Secondary benefits by domain (advice / linked Chat / linked navigation). These do not count as extra tasks.");
        foreach (var d in StrategicOpportunities.Domains)
        {
            var counts = (Advice: links.Count(l => l.Secondary.Contains(d)), Chat: links.Count(l => l.ChatBenefits.Contains(d)),
                Nav: links.Count(l => l.NavigationBenefits.Contains(d)));
            if (counts != (0, 0, 0)) text.AppendLine($"{d,-23}{counts.Advice,7}{counts.Chat,8}{counts.Nav,8}");
        }
        text.AppendLine("Counts show explicit links only. They cannot assess prose quality, route safety or correctness.");
        return text.ToString();
    }
}
