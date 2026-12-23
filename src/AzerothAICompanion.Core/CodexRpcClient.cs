using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using System.Runtime.CompilerServices;

namespace AzerothAICompanion.Core;

public interface ICodexRpc
{
    Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken cancellationToken);
    IAsyncEnumerable<JsonObject> Notifications(CancellationToken cancellationToken);
    CodexNotificationSubscription SubscribeAccountNotifications() => new(Notifications);
    CodexNotificationSubscription SubscribeNotifications(string threadId) => new(Notifications);
    CodexToolScope RegisterTools(string threadId, GameDataToolSession tools, CancellationToken token)
        => new(threadId, tools, token);
}

/// <summary>Uses the official Codex app-server. Tokens remain entirely owned by Codex.</summary>
public sealed class CodexRpcClient(string executable, string workspace) : ICodexRpc, IDisposable
{
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonObject>> pending = new();
    private readonly CodexNotifications notifications = new();
    private readonly CodexNotifications accountNotifications = new();
    private readonly CodexToolRouter toolRouter = new();
    private readonly SemaphoreSlim startup = new(1, 1);
    private readonly SemaphoreSlim writer = new(1, 1);
    private Process? process;
    private long sequence;
    private bool initialized;

    public static ProcessStartInfo StartInfo(string executable, string workspace)
    {
        var info = new ProcessStartInfo(executable)
        {
            WorkingDirectory = workspace, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        if (!Path.GetFileName(executable).StartsWith("codex-app-server", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add("app-server");
        foreach (var argument in new[] { "--listen", "stdio://", "-c", "model_provider=\"openai\"",
            "-c", "cli_auth_credentials_store=\"keyring\"",
            "-c", "mcp_servers={}", "-c", "plugins={}", "-c", "web_search=\"live\"",
            "-c", "features.standalone_web_search=true",
            "-c", "tools.client_search_provider=\"standalone\"",
            "-c", "sandbox_mode=\"read-only\"", "-c", "approval_policy=\"never\"",
            "-c", "features.shell_tool=false", "-c", "features.apps=false",
            "-c", "features.browser_use=false", "-c", "features.computer_use=false",
            "-c", "features.multi_agent=false", "-c", "features.multi_agent_v2=false",
            "-c", "features.code_mode=true", "-c", "features.view_image=false" })
            info.ArgumentList.Add(argument);
        // Never allow an environment API key or remote provider override to change the account route.
        foreach (var name in new[] { "OPENAI_API_KEY", "CODEX_API_KEY", "OPENAI_BASE_URL", "CODEX_ACCESS_TOKEN" })
            info.Environment.Remove(name);
        // The helper gives this inherited override precedence over initialize.clientInfo.name.
        // A launch from Codex must identify this integration, rather than its parent client.
        info.Environment.Remove("CODEX_INTERNAL_ORIGINATOR_OVERRIDE");
        // Use a dedicated Codex-managed OAuth profile, without the coding client's plugins or configuration.
        info.Environment["CODEX_HOME"] = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(workspace))!, "codex-auth");
        return info;
    }

    private async Task EnsureStartedAsync(CancellationToken cancellationToken)
    {
        await startup.WaitAsync(cancellationToken);
        try
        {
            if (initialized)
            {
                if (process!.HasExited) throw new ProtocolException("Codex disconnected. Restart the bridge before recovery.");
                return;
            }
            Directory.CreateDirectory(workspace);
            var info = StartInfo(executable, workspace);
            Directory.CreateDirectory(info.Environment["CODEX_HOME"]!);
            process = Process.Start(info)
                ?? throw new ProviderRejectedException("The installed Codex app-server could not be started.");
            _ = ReadLoopAsync(process);
            // Drain diagnostics without retaining raw prompts, account details or authentication URLs.
            _ = DrainErrorsAsync(process);
            await SendRequestAsync("initialize", new
            {
                clientInfo = new { name = "wow_ai_assistant", title = "AzerothAICompanion", version = "0.1.0" },
                capabilities = new { experimentalApi = true }
            }, cancellationToken);
            await WriteAsync(new { method = "initialized", @params = new { } }, cancellationToken);
            initialized = true;
        }
        finally { startup.Release(); }
    }

    public async Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken cancellationToken)
    {
        await EnsureStartedAsync(cancellationToken);
        return await SendRequestAsync(method, parameters, cancellationToken);
    }

    private async Task<JsonObject> SendRequestAsync(string method, object parameters, CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref sequence);
        var completion = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending[id] = completion;
        try
        {
            await WriteAsync(new { id, method, @params = parameters }, cancellationToken);
            return await completion.Task.WaitAsync(TimeSpan.FromSeconds(45), cancellationToken);
        }
        finally { pending.TryRemove(id, out _); }
    }

    private async Task WriteAsync(object message, CancellationToken cancellationToken)
    {
        await writer.WaitAsync(cancellationToken);
        try
        {
            await process!.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message, Protocol.Json).AsMemory(), cancellationToken);
            await process.StandardInput.FlushAsync(cancellationToken);
        }
        finally { writer.Release(); }
    }

    private async Task ReadLoopAsync(Process child)
    {
        try
        {
            while (await child.StandardOutput.ReadLineAsync() is { } line)
            {
                var message = JsonNode.Parse(line)?.AsObject();
                if (message is null) continue;
                if (message["method"] is not null)
                {
                    if (message["id"] is not null)
                    {
                        // Respond separately: a tool may arrive before turn/start has returned its turn ID.
                        _ = AnswerClientRequestAsync(message);
                    }
                    else if (message["method"]!.GetValue<string>() == "account/login/completed")
                        accountNotifications.Publish(message);
                    else if (message["method"]!.GetValue<string>() is "item/completed" or "turn/completed" or "thread/tokenUsage/updated")
                        notifications.Publish(message);
                }
                else if (message["id"]?.GetValue<long>() is { } id && pending.TryRemove(id, out var completion))
                {
                    if (message["error"] is not null)
                        completion.TrySetException(new ProtocolException("Codex rejected a protocol request. Check client compatibility, sign-in and model access."));
                    else completion.TrySetResult(message["result"]?.AsObject() ?? new JsonObject());
                }
            }
        }
        catch (Exception) { /* Failure is reported through pending requests and the notification channel. */ }
        finally
        {
            var error = new ProtocolException("Codex app-server disconnected. Restart the bridge; pending changes are retained.");
            foreach (var request in pending.Values) request.TrySetException(error);
            notifications.Complete(error);
            accountNotifications.Complete(error);
        }
    }

    private static async Task DrainErrorsAsync(Process child)
    {
        try { while (await child.StandardError.ReadLineAsync() is not null) { } }
        catch (Exception) { /* Process shutdown can close redirected streams. */ }
    }

    private async Task AnswerClientRequestAsync(JsonObject request)
    {
        try { await WriteAsync(await toolRouter.RespondAsync(request), CancellationToken.None); }
        catch (Exception error) when (error is IOException or InvalidOperationException or ObjectDisposedException)
        { /* Disconnect is reported by the reader; tools never retry or mutate pending work. */ }
    }

    public CodexToolScope RegisterTools(string threadId, GameDataToolSession tools, CancellationToken token)
        => toolRouter.Register(threadId, tools, token);

    public CodexNotificationSubscription SubscribeAccountNotifications() => accountNotifications.Subscribe(null);
    public CodexNotificationSubscription SubscribeNotifications(string threadId) => notifications.Subscribe(threadId);
    public async IAsyncEnumerable<JsonObject> Notifications([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var subscription = notifications.Subscribe(null);
        await foreach (var notification in subscription.ReadAllAsync(cancellationToken)) yield return notification;
    }

    public void Dispose()
    {
        if (process is null) return;
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        process.Dispose();
    }
}
