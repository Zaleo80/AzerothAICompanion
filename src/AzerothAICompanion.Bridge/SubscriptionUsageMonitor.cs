using AzerothAICompanion.Core;
using Microsoft.Extensions.Hosting;

namespace AzerothAICompanion.Bridge;

internal sealed record SubscriptionUsageStatus(PlanUsage? Usage, string Model, long ObservedAt, string? Message = null, string? Preference = null);

/// <summary>Reads account metadata only; never starts an assessment or consumes the advice notification stream.</summary>
internal sealed class SubscriptionUsageMonitor(RuntimeSettings settings, ICodexRpc rpc, TimeProvider clock) : BackgroundService
{
    private SubscriptionUsageStatus current = new(null, "", 0, "Checking plan usage…");
    internal SubscriptionUsageStatus Current
    {
        get
        {
            var selected = settings.Current;
            var value = Volatile.Read(ref current);
            return (value.Preference ?? value.Model) == selected.Model ? value : new(null, selected.Model, 0, "Checking plan usage…");
        }
    }

    internal async Task RefreshAsync(CancellationToken token)
    {
        var selected = settings.Current;
        var history = SelectionHistory.For(rpc);
        SubscriptionUsageStatus next;
        string? resolved = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            if (await SubscriptionAccount.AccountStatusAsync(rpc, timeout.Token) != "chatgpt")
                next = new(null, selected.Model, 0, "Sign in to view plan usage");
            else
            {
                resolved = (await SubscriptionModels.ReadAsync(rpc, timeout.Token, signedIn: true)).Resolve(selected.Model);
                var response = await rpc.RequestAsync("account/rateLimits/read", new { }, timeout.Token);
                history.Observe(response, clock.GetUtcNow().ToUnixTimeSeconds());
                var usage = PlanUsage.Read(response, resolved);
                next = new(usage, resolved, clock.GetUtcNow().ToUnixTimeSeconds(),
                    usage.MostUsed is null ? "Plan usage unavailable" : null, selected.Model);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Never replace an unavailable percentage with zero, or keep another account's old quota.
            next = new(null, resolved ?? selected.Model, 0, "Plan usage unavailable", resolved == null ? null : selected.Model);
        }
        if (next.Usage is null) history.Observe(null, 0);
        if (settings.Current.Model == selected.Model)
            Volatile.Write(ref current, next);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60), clock);
            do { await RefreshAsync(stoppingToken); }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
