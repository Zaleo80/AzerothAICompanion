using System.Text;
using System.Text.Json.Nodes;
using static AzerothAICompanion.Core.CraftPlanning;

namespace AzerothAICompanion.Core;

public sealed record SpendingForecast(long OneTimeCopper, decimal Recurring30DaysCopper, long? SpendableCopper,
    decimal? RemainingAfter30Days);

public static class CompletionReview
{
    private static IEnumerable<PlayerObjective> Active(CharacterState state, long now) =>
        state.Objectives.Items.Where(o => o.Status == ObjectiveStatus.Active && GameplayProgression.Applicable(state, o)
            && PlayerObjectives.InScope(o, state, now));

    public static SpendingForecast Forecast(CharacterState state, long now)
    {
        var active = Active(state, now).Select(o => o.Definition).ToList();
        var once = active.Where(d => d.CostEveryDays == 0).Sum(d => d.ExpectedCopper);
        var recurring = active.Where(d => d.CostEveryDays > 0).Sum(d => 30m * d.ExpectedCopper / d.CostEveryDays);
        var spendable = StrategicResources.Capture(state, now).SpendableCopper;
        return new(once, recurring, spendable, spendable - once - recurring);
    }

    private static JsonObject? Data(CharacterState state, string key) =>
        state.Sections.GetValueOrDefault(key) is { Status: "available" or "partial", Data: { } data } ? data : null;

    private static IEnumerable<ProductionPlan> Plans(CharacterState state, long now) =>
        Active(state, now).Where(o => o.CriteriaClientKey == SqliteKnowledgeStore.ClientKey(state))
            .SelectMany(o => o.Definition.Criteria ?? []).Where(c => c.Kind == "CraftStock")
            .Select(c => Plan(state, int.Parse(c.Target), c.Minimum, now));

    public static object Summary(CharacterState state)
    {
        var now = state.ImportedAt > 0 ? state.ImportedAt : state.ExportedAt;
        var client = SqliteKnowledgeStore.ClientKey(state);
        return new
        {
            expenses = Forecast(state, now),
            production = Plans(state, now).Take(4).Select(p => new { p.ItemId, p.Desired, p.Uncertainty,
                p.InputAskCopper, p.GrossSpreadCopper, lines = p.Materials.Take(8), lineCount = p.Materials.Count }),
            marketSamples = state.MarketHistory.Count(a => a.ClientKey == client),
            confirmed = Active(state, now).Where(o => o.Evidence.Count > 0).Take(16)
                .Select(o => new { o.Id, criteria = o.Evidence.Select(e => e.CriterionId) }),
            policy = """
                Respect independent ambitions. Check confirmed professions and specializations. maximumRank is a training limit.
                Research next training and applicable final cap. Stop skill advice at verified mastery or the player's target.
                Never infer recipe completion. Pursue only desired collecting, personal or commercial production, supplying,
                gathering, self-sufficiency or upkeep. Verify recipe sources, prerequisites, reputation, effort and alternatives.
                Check recipes, facilities, cooldowns, inventory, reserved inputs, farming suitability and buying vs gathering.
                Each stock scenario is independent. Reconcile shared stock and costs once. Expenses are player estimates,
                not commitments. Distinguish development spending from upkeep. Query observations market/<itemId>/ for
                dated asking prices. Verify quantities and freshness. Gross spreads exclude fees and never prove sales.
                For completion goals verify applicable regional, optional, class, profession and instance chains,
                prerequisites, choices, repeatability and remaining non-XP benefits even at cap. Check faction methods,
                remaining effort, discounts and unlocks separately from standing. Compare Legacy perks, point costs,
                dependencies and unfinished challenge criteria against current activities. Account credit cannot prove personal credit. AccountLegacy uses the completion flag. LegacyChallenge requires earnedByMe.
                Journey labels express intent only. Never assume other characters, pooled funds, trade access or inherited achievements.
                Assess alternate classes, factions, stories and complementary professions only for explicit ambitions.
                PartialCatalogue keeps even fully observed lists open pending scope review. Use explicit collection scope only. Research applicability and catalogue completeness before claiming all.
                Omission is unknown. Keep unsupported entries manual and propose additions separately.
                """
        };
    }

    public static string Production(CharacterState state, long now)
    {
        var text = new StringBuilder("Observed skill lines and training limits\r\n");
        foreach (var row in Rows(Data(state, "professions")?["observedSkillLines"]))
            text.AppendLine($"[{row["skillId"]}] {row["name"]}   {row["rank"]} / {row["maximumRank"]}");
        text.AppendLine("A training limit can change. Set ProfessionMastery only with a verified final rank.");
        var forecast = Forecast(state, now);
        text.AppendLine().AppendLine("Expense estimates in copper for active objectives")
            .AppendLine($"One-time {forecast.OneTimeCopper} · recurring per 30 days {forecast.Recurring30DaysCopper:0.##}")
            .AppendLine($"After reservations {forecast.SpendableCopper?.ToString() ?? "unknown"} · after estimated costs {forecast.RemainingAfter30Days?.ToString("0.##") ?? "unknown"}")
            .AppendLine("Exclude already reserved costs from estimates. No future income assumed.")
            .AppendLine().AppendLine("Production scenarios · add a CraftStock output item and quantity in Objectives")
            .AppendLine("Each scenario uses the same available stock independently. Prices are historical asks, before fees.");
        foreach (var plan in Plans(state, now))
        {
            text.AppendLine($"Target {plan.Desired} × item {plan.ItemId}");
            foreach (var line in plan.Materials)
                text.AppendLine($"  Item {line.ItemId} · need {line.Required}, observed {line.Carried}, reserved {line.Reserved}, using {line.Used}, short {line.Shortfall}"
                    + (line.Recipe is null ? "" : $" · {line.Crafts} × recipe {line.Recipe}"));
            if (plan.Uncertainty is not null) text.AppendLine(plan.Uncertainty);
            text.AppendLine($"Input top-up {plan.InputAskCopper?.ToString() ?? "unknown"} · gross spread {plan.GrossSpreadCopper?.ToString() ?? "unknown"}");
        }
        text.AppendLine().AppendLine("Learned recipes observed on this build");
        foreach (var recipe in Recipes(state))
            text.AppendLine($"[{recipe["recipeId"]}] {recipe["name"]}  ·  output {recipe["outputItemId"]}");
        text.AppendLine().AppendLine("Observed auction asks in copper · sales unconfirmed");
        var client = SqliteKnowledgeStore.ClientKey(state);
        foreach (var ask in state.MarketHistory.Where(a => a.ClientKey == client))
            text.AppendLine($"{DateTimeOffset.FromUnixTimeSeconds(ask.ObservedAt).ToLocalTime():g} · item {ask.ItemId} × {ask.Quantity} · {ask.Copper} " +
                (ask.Commodity ? "per unit" : "total buyout"));
        return text.ToString();
    }

    public static string Collections(CharacterState state)
    {
        var text = new StringBuilder("Your objective lists · completion covers only the entries you chose.\r\n");
        foreach (var objective in state.Objectives.Items.Where(o => o.Status != ObjectiveStatus.Abandoned))
        {
            var criteria = objective.Definition.Criteria;
            if (criteria is not { Count: > 0 }) continue;
            text.AppendLine().AppendLine($"{objective.Definition.Title} · {GameplayProgression.ObjectiveState(state, objective)} · {objective.Evidence.Count}/{criteria.Count} confirmed");
            foreach (var c in criteria)
            {
                var proof = objective.Evidence.Find(e => e.CriterionId == c.Id);
                var status = proof is not null ? $"Confirmed {DateTimeOffset.FromUnixTimeSeconds(proof.ObservedAt).ToLocalTime():d}" :
                    c.Kind == "Manual" ? "Manual" : "Unconfirmed";
                text.AppendLine($"  {status} · {c.Description} · {c.Kind} {c.Target} × {c.Minimum}");
            }
        }
        text.AppendLine().AppendLine("Visible factions");
        foreach (var row in Rows(Data(state, "reputation")?["observedFactions"]))
        {
            var gap = long.TryParse(row["nextThreshold"]?.ToString(), out var next)
                && long.TryParse(row["reputation"]?.ToString(), out var current) && next > current
                ? $" · {next - current} to next threshold" : "";
            text.AppendLine($"[{row["factionId"]}] {row["name"]} · standing {row["standing"]} · points {row["reputation"]}{gap}");
        }
        if (!GameProduct.Retail(state)) text.AppendLine().AppendLine("Legacy challenges · partial coverage");
        foreach (var row in Rows(Data(state, "legacy")?["challenges"]))
        {
            var own = row["earnedByMe"]?.ToString() == "true";
            text.AppendLine($"[{row["id"]}] {row["name"]} · {row["rewardPoints"]} points · " +
                (own ? "Earned by this character" : row["completed"]?.ToString() == "true" ? "Account credit only" : "Unconfirmed"));
            if (!own)
                foreach (var part in Rows(row["criteria"]).Where(c => c["completed"]?.ToString() != "true"))
                    text.AppendLine($"  {part["text"]}  {part["quantity"]}/{part["requiredQuantity"]}");
        }
        text.AppendLine().AppendLine("Observed companion species in the journal");
        foreach (var row in Rows(Data(state, "companions")?["known"])) text.AppendLine($"[{row["id"]}] {row["name"]}");
        if (!GameProduct.Retail(state)) text.AppendLine().AppendLine("Legacy perks · purchased ranks");
        foreach (var tree in Rows(Data(state, "legacy")?["trees"]))
            if (tree["data"] is JsonObject traits && traits["hasStagedChanges"]?.ToString() == "false")
                foreach (var node in Rows(traits["allocatedNodes"]))
                    text.AppendLine($"[{node["nodeId"]}] {node["nameOverride"] ?? node["spellId"]} · {node["ranksPurchased"]}/{node["maximumRanks"]}");
        text.AppendLine().AppendLine("Known titles");
        foreach (var row in Rows(Data(state, "titles")?["known"])) text.AppendLine($"[{row["id"]}] {row["name"]}");
        return text.ToString();
    }
}
