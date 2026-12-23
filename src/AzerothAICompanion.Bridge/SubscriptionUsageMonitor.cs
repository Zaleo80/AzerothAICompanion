using AzerothAICompanion.Core;
using Microsoft.Extensions.Hosting;

namespace AzerothAICompanion.Bridge;

internal sealed record SubscriptionUsageStatus(PlanUsage? Usage, string Model, long ObservedAt, string? Message = null);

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
            return value.Model == selected.Model ? value : new(null, selected.Model, 0, "Checking plan usage…");
        }
    }

    internal async Task RefreshAsync(CancellationToken token)
    {
        var selected = settings.Current;
        SubscriptionUsageStatus next;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            if (await SubscriptionAccount.AccountStatusAsync(rpc, timeout.Token) != "chatgpt")
                next = new(null, selected.Model, 0, "Sign in to view plan usage");
            else
            {
                var response = await rpc.RequestAsync("account/rateLimits/read", new { }, timeout.Token);
                var usage = PlanUsage.Read(response, selected.Model);
                next = new(usage, selected.Model, clock.GetUtcNow().ToUnixTimeSeconds(),
                    usage.MostUsed is null ? "Plan usage unavailable" : null);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception)
        {
            // Never replace an unavailable percentage with zero, or keep another account's old quota.
            next = new(null, selected.Model, 0, "Plan usage unavailable");
        }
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
