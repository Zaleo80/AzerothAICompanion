using System.Diagnostics;
using AIAssistant.Core;

namespace AIAssistant.Bridge;

internal sealed class SubscriptionSignIn(BridgeSettings settings, Func<ICodexRpc>? create = null, Action<Uri>? browse = null) : IDisposable
{
    private ICodexRpc? rpc;

    internal async Task<bool> ConnectAsync(bool login, Action<string> status, CancellationToken token)
    {
        if (!File.Exists(settings.CodexExecutable))
        {
            status("Bundled helper unavailable. Reopen the published app.");
            return false;
        }
        rpc ??= create?.Invoke() ?? new CodexRpcClient(settings.CodexExecutable, settings.CodexWorkspace);
        status("Checking your ChatGPT account…");
        if (await SubscriptionAccount.AccountStatusAsync(rpc, token) != "chatgpt")
        {
            token.ThrowIfCancellationRequested();
            if (!login) { status("Signed out. Use Sign in with ChatGPT."); return false; }
            var url = await SubscriptionAccount.BeginLoginAsync(rpc, token);
            token.ThrowIfCancellationRequested();
            if (browse is not null) browse(url);
            else Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
            status("Finish signing in through your browser. This window will update automatically.");
            for (var attempt = 0; ; attempt++)
            {
                if (attempt == 150) { status("Sign-in timed out. You can try again."); return false; }
                await Task.Delay(2000, token);
                if (await SubscriptionAccount.AccountStatusAsync(rpc, token) == "chatgpt") break;
            }
        }
        token.ThrowIfCancellationRequested();
        status("Signed in with ChatGPT subscription. API billing is not used.");
        return true;
    }

    public void Dispose() => (rpc as IDisposable)?.Dispose();
}
