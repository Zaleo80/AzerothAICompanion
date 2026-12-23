using System.Text.Json.Nodes;
using System.Threading.Channels;

namespace AzerothAICompanion.Core;

public sealed class CodexNotificationSubscription(
    Func<CancellationToken, IAsyncEnumerable<JsonObject>> read, Action? close = null) : IDisposable
{
    public IAsyncEnumerable<JsonObject> ReadAllAsync(CancellationToken token) => read(token);
    public void Dispose() => close?.Invoke();
}

/// <summary>Registers before turn/start so even an immediate completion reaches its own reader.</summary>
public sealed class CodexNotifications
{
    private readonly object gate = new();
    private readonly Dictionary<Channel<JsonObject>, string?> readers = [];
    private bool completed;
    private Exception? failure;

    public CodexNotificationSubscription Subscribe(string? threadId)
    {
        var channel = Channel.CreateUnbounded<JsonObject>();
        lock (gate)
        {
            if (completed) channel.Writer.TryComplete(failure);
            else readers.Add(channel, threadId);
        }
        return new(token => channel.Reader.ReadAllAsync(token), () =>
        {
            lock (gate) { readers.Remove(channel); channel.Writer.TryComplete(); }
        });
    }

    public void Publish(JsonObject notification)
    {
        var threadId = notification["params"]?["threadId"]?.GetValue<string>();
        lock (gate)
            foreach (var (channel, target) in readers)
                if (target is null || target == threadId) channel.Writer.TryWrite(notification);
    }

    public void Complete(Exception? error = null)
    {
        lock (gate)
        {
            completed = true; failure = error;
            foreach (var channel in readers.Keys) channel.Writer.TryComplete(error);
            readers.Clear();
        }
    }
}
