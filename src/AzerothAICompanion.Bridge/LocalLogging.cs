using Microsoft.Extensions.Logging;
namespace AzerothAICompanion.Bridge;
internal sealed class LocalLogging(string directory) : ILoggerProvider
{
    private readonly string path = directory;
    private readonly object gate = new();
    public ILogger CreateLogger(string categoryName) => new Logger(this,categoryName);
    public void Dispose() { }
    private sealed class Logger(LocalLogging owner,string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState:notnull => null;
        public bool IsEnabled(LogLevel level) => level>=LogLevel.Information;
        public void Log<TState>(LogLevel level,EventId id,TState state,Exception? error,Func<TState,Exception?,string> formatter)
        {
            if(!IsEnabled(level)) return;
            lock(owner.gate)
            {
                try
                {
                    Directory.CreateDirectory(owner.path);
                    File.AppendAllText(Path.Combine(owner.path,DateTime.UtcNow.ToString("yyyy-MM-dd")+".log"),
                        DateTimeOffset.UtcNow.ToString("O")+" "+level+" "+category+" "+formatter(state,null)+Environment.NewLine);
                }
                catch(Exception failure) when(failure is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
