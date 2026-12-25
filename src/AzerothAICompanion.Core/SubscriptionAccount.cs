namespace AzerothAICompanion.Core;

internal sealed class InterruptedTurn(CancellationToken token) : OperationCanceledException(token);

internal sealed class InterruptedCorrectionTimeoutException : TimeoutException { }

internal static class SubscriptionAccount
{
    public static async Task<string> AccountStatusAsync(ICodexRpc rpc, CancellationToken cancellationToken)
    {
        var result = await rpc.RequestAsync("account/read", new { refreshToken = false }, cancellationToken);
        return result["account"]?["type"]?.GetValue<string>() ?? "signedOut";
    }

    public static async Task<(Uri Url, string LoginId)> BeginLoginAsync(ICodexRpc rpc, CancellationToken cancellationToken)
    {
        var result = await rpc.RequestAsync("account/login/start", new { type = "chatgpt" }, cancellationToken);
        if (result["type"]?.GetValue<string>() != "chatgpt"
            || !Uri.TryCreate(result["authUrl"]?.GetValue<string>(), UriKind.Absolute, out var uri)
            || uri.Scheme != "https" || uri.Host is not ("auth.openai.com" or "auth0.openai.com" or "chatgpt.com"))
            throw new ProtocolException("Codex did not return a recognized ChatGPT sign-in URL.");
        var id = result["loginId"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(id)) throw new ProtocolException("Codex did not return a sign-in ID.");
        return (uri, id);
    }
}
