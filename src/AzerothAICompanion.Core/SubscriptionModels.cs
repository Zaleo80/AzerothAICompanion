using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

internal sealed record SubscriptionModels(IReadOnlyList<string> Names)
{
    internal const string Automatic = "auto";
    private static readonly ConditionalWeakTable<ICodexRpc, HashSet<string>> rejected = new();

    internal static void Reject(ICodexRpc rpc, string model)
    {
        var set = rejected.GetOrCreateValue(rpc);
        lock (set) set.Add(model);
    }

    internal static void Reset(ICodexRpc rpc)
    {
        rejected.Remove(rpc);
        SelectionHistory.Reset(rpc);
        ModelWindows.Reset(rpc);
    }

    private Dictionary<string, string[]> Efforts { get; init; } = new();

    internal IEnumerable<string> EffortOptions(string model) =>
        (model == Automatic ? Names.SelectMany(name => Efforts[name]) : Efforts.GetValueOrDefault(model) ?? [])
        .Distinct().OrderBy(value => Array.IndexOf(EffortLevels, value));

    private static readonly string[] EffortLevels = ["none", "minimal", "low", "medium", "high", "xhigh"];

    internal string? EffortOverride(string model, string preference) =>
        EffortOptions(model).Contains(preference) ? preference : null;

    internal string Resolve(string preference) => Names.Contains(preference) ? preference : Names[0];

    internal string Routine { get; private init; } = Names[0];
    private string? Efficient { get; init; }
    private HashSet<string> TextOnly { get; init; } = [];

    // The catalog currently publishes descriptions rather than per-task rates.
    // Treat these as suitability hints only. An unknown description is neutral.
    private static int RoutineFit(JsonObject item)
    {
        var description = (item["description"]?.ToString() ?? "") + " " + item["modelSpecialty"];
        bool Has(string pattern) => Regex.IsMatch(description, pattern,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);
        if (Has(@"\b(legacy|previous generation|deprecated|retired)\b")) return 0;
        if (item["supportedReasoningEfforts"] is JsonArray { Count: > 0 } efforts &&
            !efforts.OfType<JsonObject>().Any(e => e["reasoningEffort"]?.ToString() == "low")) return 0;
        if (Has(@"\b(everyday|routine|general.purpose)\b")) return 3;
        if (Has(@"\b(efficient|affordable|economical|low.cost|cost.effective|lightweight)\b")) return 2;
        return Has(@"\b(fast|quick|simple|simpler|easier)\b") ? 1 : 0;
    }

    internal sealed record Choice(string Name, string Reason, Action Rejected, Action<TurnMetrics> Applied);

    internal Choice Choose(ICodexRpc rpc, string preference, string activity, string client, ContextUpdate request)
    {
        var manual = Names.Contains(preference) ? preference : null;
        var images = request.ChatImages is { Count: > 0 } || request.NavigationMapImages is { Count: > 0 };
        var top = images ? Names.FirstOrDefault(name => !TextOnly.Contains(name))
            ?? throw new ProviderRejectedException("No compatible ChatGPT model accepts these images.") : Names[0];
        var simple = activity is ("Chat" or "Map search" or "Bank chat") &&
            !images && request.ChatObjective is null &&
            request.CharacterSetup is null;
        var task = new SelectionHistory.TaskKind(activity, images, request.ChatObjective is not null, request.CharacterSetup is not null);
        return SelectionHistory.For(rpc).Select(client, task, manual, top, simple ? Routine : top,
            simple ? Efficient ?? Routine : top, Names.Where(n => !images || !TextOnly.Contains(n)).ToArray(),
            DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    internal static async Task<SubscriptionModels> ReadAsync(ICodexRpc rpc, CancellationToken token, bool signedIn = false)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            if (!signedIn && await SubscriptionAccount.AccountStatusAsync(rpc, timeout.Token) != "chatgpt")
                throw new ProviderRejectedException("Sign in with ChatGPT to load available models.");
            var capabilities = await rpc.RequestAsync("modelProvider/capabilities/read", new { }, timeout.Token);
            if (capabilities["webSearch"]?.GetValue<bool>() != true)
                throw new ProviderRejectedException("Web search is unavailable for this ChatGPT connection.");

            // The pinned helper advertises standalone search at provider level. A model listing
            // never counts as evidence that a specific turn actually searched the web.
            var windows = ModelWindows.For(rpc);
            var models = new List<(string Name, Version? Version, bool Default, int Fit, bool TextOnly)>();
            var efforts = new Dictionary<string, string[]>();
            var cursors = new HashSet<string>();
            string? cursor = null;
            do
            {
                var response = await rpc.RequestAsync("model/list", new { cursor, limit = 100, includeHidden = false }, timeout.Token);
                foreach (var item in response["data"]!.AsArray().OfType<JsonObject>())
                {
                    var name = item["model"]?.GetValue<string>();
                    if (string.IsNullOrWhiteSpace(name) || name == Automatic || item["hidden"]?.GetValue<bool>() == true
                        || item["inputModalities"] is JsonArray inputs && !inputs.Any(x => x?.ToString() == "text")
                        || item["supportsWebSearch"]?.GetValue<bool>() == false
                        || item["webSearch"]?.GetValue<bool>() == false) continue;
                    var match = Regex.Match(name, @"^[a-z][a-z_-]*?[-_]v?(\d+)(?:\.(\d+))?(?:[-_]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                    var minor = match.Groups[2].Success ? match.Groups[2].Value : "0";
                    Version.TryParse(match.Groups[1].Value + "." + minor, out var version);
                    models.Add((name, version, item["isDefault"]?.GetValue<bool>() == true, RoutineFit(item),
                        item["inputModalities"] is JsonArray modes && !modes.Any(x => x?.ToString() == "image")));
                    efforts[name] = item["supportedReasoningEfforts"] is JsonArray levels
                        ? levels.OfType<JsonObject>().Select(level => level["reasoningEffort"]?.ToString() ?? "")
                            .Intersect(EffortLevels).ToArray() : [];
                    windows.Observe(name, item["modelContextWindow"] ?? item["contextWindow"], catalog: true);
                }
                cursor = response["nextCursor"]?.GetValue<string>();
                if (cursor != null && (!cursors.Add(cursor) || cursors.Count > 100))
                    throw new InvalidOperationException();
            } while (cursor != null);

            var set = rejected.GetOrCreateValue(rpc);
            lock (set) models.RemoveAll(m => set.Contains(m.Name));
            var ranked = models.OrderByDescending(m => m.Default && m.Version is null)
                .ThenByDescending(m => m.Version).ThenByDescending(m => m.Default).DistinctBy(m => m.Name).ToList();
            var names = ranked.Select(m => m.Name).ToArray();
            if (names.Length == 0)
                throw new ProviderRejectedException("No compatible ChatGPT models found. Check your account in Settings.");
            return new(names)
            {
                Efforts = efforts,
                Routine = ranked.Where(m => m.Fit > 0).OrderByDescending(m => m.Fit)
                    .Select(m => m.Name).FirstOrDefault() ?? names[0],
                Efficient = ranked.FirstOrDefault(m => m.Fit == 2).Name,
                TextOnly = ranked.Where(m => m.TextOnly).Select(m => m.Name).ToHashSet(StringComparer.Ordinal)
            };
        }
        catch (ProviderRejectedException) { throw; }
        catch (Exception) when (!token.IsCancellationRequested)
        {
            throw new ProviderRejectedException("Could not load ChatGPT models. Use Check account in Settings.");
        }
    }
}
