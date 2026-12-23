using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AzerothAICompanion.Core;

internal sealed record Benefit(int Weight, int Value);
internal sealed record TaskSpec(int Version, Guid Id, string Task, bool Paths, bool Native, bool Maps,
    bool Sender, bool Retail, bool Repair, bool Routine, int Steps, bool Delta, Benefit[][]? Alternatives = null);
internal sealed record Plan(int Version, Guid Id, string Task, string Instructions, string Effort,
    string? Journey, string? Step, string[] Tools, int[]? Order = null,
    int SectionLimit = 768, int ScalarLimit = 300);

internal static class IntelligenceClient
{
    private const string Prefix = "Intelligence.win-x64.";
    private static readonly string? Resource = typeof(IntelligenceClient).Assembly.GetManifestResourceNames()
        .SingleOrDefault(name => name.StartsWith(Prefix, StringComparison.Ordinal));
    internal static bool Available => Resource != null;
    internal static bool CanPrepare => Available || TestWorker != null;
    private static readonly JsonSerializerOptions Wire = new()
    {
        MaxDepth = 8, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true, AllowDuplicateProperties = false
    };

    // The test assembly installs a deterministic reference implementation only in source-only builds.
    internal static Func<TaskSpec,Plan>? TestWorker { private get; set; }

    internal static async Task<Plan> PrepareAsync(TaskSpec spec, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Resource is null && TestWorker != null) return Validate(spec, TestWorker(spec));
        if (Resource is null)
            throw new ProviderRejectedException(ObservationEngine.EngineUnavailable);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var lease = OpenVerified(Resource);
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(lease.Name)
                {
                    WorkingDirectory = Path.GetDirectoryName(lease.Name)!,
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
                }
            };
            process.StartInfo.Environment.Clear();
            process.StartInfo.Environment["SystemRoot"] = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            process.Start();
            try
            {
                var request = JsonSerializer.SerializeToUtf8Bytes(spec, Wire);
                if (request.Length > 16384) throw new InvalidDataException();
                await process.StandardInput.BaseStream.WriteAsync(request, limit.Token);
                await process.StandardInput.BaseStream.WriteAsync("\n"u8.ToArray(), limit.Token);
                process.StandardInput.Close();
                var result = await ReadAsync(process.StandardOutput.BaseStream, spec, limit.Token);
                await process.WaitForExitAsync(limit.Token);
                if (process.ExitCode != 0) throw new InvalidDataException();
                return result;
            }
            finally
            {
                if (!process.HasExited)
                {
                    try { process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (process.HasExited) { }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException
            or System.ComponentModel.Win32Exception or OperationCanceledException or CryptographicException)
        {
            if (spec.Task == "rank") throw new ProtocolException("Intelligence could not rank the completed alternatives.");
            throw new ProviderRejectedException("Intelligence could not prepare this request. No provider turn was started.");
        }
    }

    internal static async Task<Plan> ReadAsync(Stream stream, TaskSpec spec, CancellationToken token)
    {
        using var bytes = new MemoryStream();
        var buffer = new byte[8192];
        int n;
        while ((n = await stream.ReadAsync(buffer, token)) != 0)
        {
            if (bytes.Length + n > 524289) throw new InvalidDataException();
            bytes.Write(buffer, 0, n);
        }
        int end = (int)bytes.Length - 1;
        if (end < 1 || bytes.GetBuffer()[end] != 10 || bytes.GetBuffer().AsSpan(0, end).Contains((byte)10))
            throw new InvalidDataException();
        return Validate(spec, JsonSerializer.Deserialize<Plan>(bytes.GetBuffer().AsSpan(0, end), Wire)
            ?? throw new InvalidDataException());
    }

    internal static Plan Validate(TaskSpec spec, Plan result)
    {
        if (result.Id != spec.Id || result.Task != spec.Task || spec.Id == Guid.Empty ||
            spec.Version != 1 || result.Version != 1) throw new InvalidDataException();
        if (spec.Task == "rank")
        {
            if (spec.Alternatives is not { Length: >= 2 and <= 4 } rows ||
                result.Order is null || result.Order.Length != rows.Length ||
                !result.Order.Order().SequenceEqual(Enumerable.Range(0, rows.Length)) ||
                result.Tools is not { Length: 0 } || result.Instructions != "" || result.Effort != "none"
                || result.Step != null || result.Journey != null) throw new InvalidDataException();
            return result;
        }
        string[] allowed = spec.Task switch
        {
            "setup" => ["goals"],
            "bank" or "bankChat" or "navigation" => ["lookup"],
            "chat" => ["lookup","strategy","session"],
            "advice" => ["lookup","strategy"],
            _ => throw new InvalidDataException()
        };
        if (result.Order != null || result.SectionLimit is < 1 or > 768 || result.ScalarLimit is < 1 or > 300
            || result.Tools == null || !result.Tools.SequenceEqual(allowed)
            || result.Effort is not ("low" or "medium" or "high")
            || result.Instructions is null || (spec.Delta ? result.Instructions.Length != 0
                : !result.Instructions.Contains(ChatGptAdvisor.GameBoundaryPolicy, StringComparison.Ordinal))
            || (spec.Task == "advice") != !string.IsNullOrWhiteSpace(result.Journey)
            || spec.Delta != !string.IsNullOrWhiteSpace(result.Step))
            throw new InvalidDataException();
        return result;
    }

    private static FileStream OpenVerified(string resource)
    {
        var hash = resource[Prefix.Length..];
        if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) throw new InvalidDataException();
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "AzerothAICompanion", "Engines", hash);
        Directory.CreateDirectory(directory);
        for (var entry = new DirectoryInfo(directory); entry != null; entry = entry.Parent)
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
        var path = Path.Combine(directory, "Intelligence.exe");
        if (!File.Exists(path))
        {
            var temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                {
                    using var data = typeof(IntelligenceClient).Assembly.GetManifestResourceStream(resource)!;
                    data.CopyTo(output);
                    Verify(output, hash);
                }
                try { File.Move(temp, path); }
                catch (IOException) when (File.Exists(path)) { }
            }
            finally { File.Delete(temp); }
        }
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
        var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try { Verify(file, hash); return file; }
        catch { file.Dispose(); throw; }
    }

    internal static void Verify(Stream stream, string hash)
    {
        stream.Position = 0;
        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException();
    }
}

