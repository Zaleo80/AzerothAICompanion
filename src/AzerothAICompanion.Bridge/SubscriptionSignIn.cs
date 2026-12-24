using System.Diagnostics;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal enum AccountAction { Check, SignIn, Switch }

internal sealed class SubscriptionSignIn(BridgeSettings settings, Func<ICodexRpc>? create = null,
    Action<Uri>? browse = null, ICodexRpc? sharedRpc = null) : IDisposable
{
    private ICodexRpc? rpc;

    internal Task<SubscriptionModels> ReadModelsAsync(CancellationToken token) =>
        SubscriptionModels.ReadAsync(rpc ?? throw new InvalidOperationException(), token, signedIn: true);

    internal async Task<bool> ConnectAsync(AccountAction action, Action<string> status, CancellationToken token)
    {
        if (!File.Exists(settings.CodexExecutable))
        {
            status("Bundled helper unavailable. Reopen the published app.");
            return false;
        }
        rpc ??= sharedRpc ?? create?.Invoke() ?? new CodexRpcClient(settings.CodexExecutable, settings.CodexWorkspace);
        status("Checking your ChatGPT account…");
        if (action == AccountAction.Switch || await SubscriptionAccount.AccountStatusAsync(rpc, token) != "chatgpt")
        {
            token.ThrowIfCancellationRequested();
            if (action == AccountAction.Check) { status("Signed out. Use Sign in with ChatGPT."); return false; }
            using var events = rpc.SubscribeAccountNotifications();
            var (url, loginId) = await SubscriptionAccount.BeginLoginAsync(rpc, token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(5));
            var completed = false;
            try
            {
                token.ThrowIfCancellationRequested();
                if (browse is not null) browse(url);
                else Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
                status(action == AccountAction.Switch
                    ? "Choose a different ChatGPT account in your browser to finish signing in."
                    : "Finish signing in through your browser. This window will update automatically.");
                // The previous account can still be active while the browser is open.
                await foreach (var message in events.ReadAllAsync(timeout.Token))
                {
                    if (message["method"]?.GetValue<string>() != "account/login/completed"
                        || message["params"]?["loginId"]?.GetValue<string>() != loginId) continue;
                    completed = true;
                    if (message["params"]?["success"]?.GetValue<bool>() != true) break;
                    if (await SubscriptionAccount.AccountStatusAsync(rpc, timeout.Token) == "chatgpt")
                    {
                        SubscriptionModels.Reset(rpc);
                        return SignedIn();
                    }
                    break;
                }
                status("Sign-in was not completed. Use Check account to verify your current sign-in.");
                return false;
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && timeout.IsCancellationRequested)
            {
                status("Sign-in timed out. You can try again.");
                return false;
            }
            finally
            {
                if (!completed && sharedRpc is not null)
                {
                    try { await rpc.RequestAsync("account/login/cancel", new { loginId }, CancellationToken.None); }
                    catch (Exception) { /* The helper may already have stopped. */ }
                }
            }
        }
        return SignedIn();

        bool SignedIn()
        {
            token.ThrowIfCancellationRequested();
            status("Signed in with ChatGPT subscription. API billing is not used.");
            return true;
        }
    }

    public void Dispose()
    {
        if (sharedRpc is null) (rpc as IDisposable)?.Dispose();
    }
}
