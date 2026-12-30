using System.Collections.Concurrent;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>One active turn per thread. Registration is removed on success, failure and cancellation.</summary>
public sealed class CodexToolScope : IDisposable
{
    private readonly TaskCompletionSource<string> turn = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource lifetime;
    private readonly string threadId;
    private readonly GameDataToolSession tools;
    private readonly Action? unregister;
    private readonly CancellationToken token;
    private int disposed;
    private readonly Dictionary<string, (string Fingerprint, JsonObject Result)> completed = [];
    private readonly object callGate = new();
    internal CodexToolScope(string threadId, GameDataToolSession tools, CancellationToken token, Action? unregister = null)
    {
        this.threadId = threadId; this.tools = tools; this.unregister = unregister;
        lifetime = CancellationTokenSource.CreateLinkedTokenSource(token); this.token = lifetime.Token;
    }
    public void BindTurn(string turnId) => turn.TrySetResult(turnId);
    internal async Task<JsonObject> InvokeAsync(JsonObject parameters)
    {
        try
        {
            // A call can arrive before the turn/start response. Do not block the RPC reader while binding it.
            var expected = await turn.Task.WaitAsync(TimeSpan.FromSeconds(45), token);
            token.ThrowIfCancellationRequested();
            if (parameters["threadId"]?.GetValue<string>() != threadId || parameters["turnId"]?.GetValue<string>() != expected
                || parameters["callId"]?.GetValue<string>() is not { Length: > 0 and <= 200 }
                || parameters["namespace"] is not null || parameters["arguments"] is not JsonObject arguments)
                return GameDataToolSession.Error("Lookup does not match the active request.");
            var callId = parameters["callId"]!.GetValue<string>();
            var fingerprint = NavigationNetworks.Fingerprint(parameters.ToJsonString());
            // A native solve can be CPU intensive. Never make the RPC reader wait
            // for a solve or for a following call queued behind it.
            if (tools.Travel != null) await Task.Yield();
            lock (callGate)
            {
                if (completed.TryGetValue(callId, out var previous)) return previous.Fingerprint == fingerprint
                    ? (JsonObject)previous.Result.DeepClone() : GameDataToolSession.Error("A tool call ID cannot be reused with changed arguments.");
                if (completed.Count >= GameDataToolSession.MaximumCalls) return GameDataToolSession.Error("The request's tool-call limit was reached.");
                token.ThrowIfCancellationRequested();
                var result = tools.InvokeScoped(parameters["tool"]?.GetValue<string>() ?? "", arguments, token);
                token.ThrowIfCancellationRequested();
                completed.Add(callId, (fingerprint, (JsonObject)result.DeepClone())); return result;
            }
        }
        catch (Exception error) when (error is OperationCanceledException or TimeoutException or InvalidOperationException)
        { return GameDataToolSession.Error("The local lookup request is inactive or invalid."); }
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel(); unregister?.Invoke(); lifetime.Dispose();
    }
}

internal sealed class CodexToolRouter
{
    private readonly ConcurrentDictionary<string, CodexToolScope> scopes = new();
    internal CodexToolScope Register(string threadId, GameDataToolSession tools, CancellationToken token)
    {
        var scope = new CodexToolScope(threadId, tools, token, () => scopes.TryRemove(threadId, out _));
        if (!scopes.TryAdd(threadId, scope)) throw new ProtocolException("A local data view is already active for this conversation.");
        return scope;
    }
    internal async Task<JsonObject> RespondAsync(JsonObject request)
    {
        JsonObject result;
        try
        {
            if (request["method"]?.GetValue<string>() != "item/tool/call")
                return new() { ["id"] = request["id"]?.DeepClone(), ["error"] = new JsonObject
                    { ["code"] = -32601, ["message"] = "Only registered read-only game-data tools are permitted. Approvals and other client requests are disabled." } };
            result = request["params"] is JsonObject parameters && parameters["threadId"]?.GetValue<string>() is { } thread
                && scopes.TryGetValue(thread, out var scope) ? await scope.InvokeAsync(parameters)
                : GameDataToolSession.Error("No local data view is active for this request.");
        }
        catch (InvalidOperationException) { result = GameDataToolSession.Error("Invalid local lookup request."); }
        return new() { ["id"] = request["id"]?.DeepClone(), ["result"] = result };
    }
}
