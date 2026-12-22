using System.Reflection;
using System.Security.Cryptography;
using System.Text;
namespace AIAssistant.Bridge;
internal static class BundledAssets
{
    private static Assembly Assembly => typeof(BundledAssets).Assembly;
    internal static readonly string[] AddonFiles =
        ["Bootstrap.lua", "Lib/Json.lua", "Lib/LibDeflate.lua", "Collectors.lua", "ProgressionCollectors.lua", "ContextCollectors.lua", "MapCollector.lua", "VisualContext.lua", "VisualLocation.lua", "CollectorCore.lua", "AIAssistant.toc"];
    public static string Codex(string dataDirectory, string developmentFallback)
    {
        using var resource = Assembly.GetManifestResourceStream("Runtime.Codex.exe");
        if (resource is null)
            return File.Exists(developmentFallback) ? developmentFallback
                : throw new InvalidOperationException("This build is missing its bundled ChatGPT helper. Use scripts/Publish-Portable.ps1.");
        var hash = Convert.ToHexString(SHA256.HashData(resource));
        var directory = Path.Combine(dataDirectory, "Runtime", hash[..16]);
        Directory.CreateDirectory(directory);
        ExtractRuntime("Runtime.CodeModeHost.exe", Path.Combine(directory, "codex-code-mode-host.exe"));
        var path = Path.Combine(directory, "codex-app-server.exe");
        if (File.Exists(path))
        {
            using var existing = File.OpenRead(path);
            if (Convert.ToHexString(SHA256.HashData(existing)) == hash) return path;
        }
        resource.Position = 0;
        using (var output = File.Create(path + ".tmp")) resource.CopyTo(output);
        File.Move(path + ".tmp", path, true);
        foreach (var name in new[] { "LICENSE.txt", "NOTICE.txt" })
        {
            using var notice = Assembly.GetManifestResourceStream("Runtime." + name);
            if (notice is null) continue;
            using var output = File.Create(Path.Combine(directory, name));
            notice.CopyTo(output);
        }
        return path;
    }
    private static void ExtractRuntime(string resourceName, string path)
    {
        using var resource = Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("The portable build is missing a required official tool-runtime component.");
        var hash = SHA256.HashData(resource);
        if (File.Exists(path))
        {
            using var existing = File.OpenRead(path);
            if (SHA256.HashData(existing).AsSpan().SequenceEqual(hash)) return;
        }
        resource.Position = 0;
        using (var output = File.Create(path + ".tmp")) resource.CopyTo(output);
        File.Move(path + ".tmp", path, true);
    }
    private static IEnumerable<string> GameRoots()
    {
        foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
        foreach (var software in new[] { @"SOFTWARE", @"SOFTWARE\WOW6432Node" })
        {
            string? path = null;
            try
            {
                using var key = hive.OpenSubKey(software + @"\Microsoft\Windows\CurrentVersion\Uninstall\World of Warcraft");
                path = key?.GetValue("InstallLocation") as string;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            if (!string.IsNullOrWhiteSpace(path)) yield return path;
        }
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles })
            yield return Path.Combine(Environment.GetFolderPath(folder), "World of Warcraft");
        foreach (var drive in DriveInfo.GetDrives().Where(drive => drive.DriveType == DriveType.Fixed))
            foreach (var folder in new[] { "", "Games", "Program Files (x86)", "Program Files", "Battle.net" })
                yield return Path.Combine(drive.Name, folder, "World of Warcraft");
    }
    internal static bool IsForever(string directory) => Product(directory) == "Forever";
    internal static bool Supported(string directory) => Product(directory) is not null;
    internal static string? Product(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) || directory.StartsWith(@"\\", StringComparison.Ordinal)) return null;
        try
        {
            var marker = new FileInfo(Path.Combine(directory, ".flavor.info"));
            if (!marker.Exists || marker.Length > 4096 || marker.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
            var rows = File.ReadLines(marker.FullName).Select(x => x.Trim().ToLowerInvariant())
                .Where(x => x.Length > 0 && !x.StartsWith('#') && x is not ("product flavor!string:0" or "flavor!string:0")).ToArray();
            if (rows is ["wowf"]) return "Forever";
            return rows is ["wow"] && Path.GetFileName(Path.TrimEndingDirectorySeparator(directory))
                .Equals("_retail_", StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(directory, "Wow.exe"))
                ? "Retail" : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }
    public static List<string> FindGames() => FindGames(GameRoots());
    internal static List<string> FindGames(IEnumerable<string> roots) => roots
        .Where(path => Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal))
        .Select(path => Path.TrimEndingDirectorySeparator(path))
        .SelectMany(path => new[] { "_forever_", "_retail_" }.Select(folder =>
            Path.GetFileName(path).Equals(folder, StringComparison.OrdinalIgnoreCase) ? path : Path.Combine(path, folder)))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Where(path => File.Exists(Path.Combine(path, "Wow.exe")) && Supported(path)).OrderByDescending(IsForever).ToList();
    public static List<string> FindExports(string gameDirectory)
    {
        if (!Supported(gameDirectory)) return [];
        var account = Path.Combine(gameDirectory, "WTF", "Account");
        try
        {
            if (!Directory.Exists(account)) return [];
            return Directory.EnumerateDirectories(account)
                .Select(path => Path.Combine(path, "SavedVariables", "AIAssistant.lua"))
                .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }
    public static string InstallAddon(string gameDirectory, string backupDirectory)
    {
        var root = Path.GetFullPath(gameDirectory).TrimEnd(Path.DirectorySeparatorChar);
        var product = Product(root) ?? throw new InvalidOperationException("Choose the installed _forever_ or _retail_ game folder.");
        var target = Path.Combine(root, "Interface", "AddOns", "AIAssistant");
        if (Directory.Exists(target))
        {
            var backup = Path.Combine(backupDirectory, "AddonBackups", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-ffff"));
            foreach (var source in Directory.EnumerateFiles(target, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(backup, Path.GetRelativePath(target, source));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(source, destination, false);
            }
        }
        foreach (var file in AddonFiles)
        {
            using var resource = Assembly.GetManifestResourceStream("Addon." + Path.GetFileName(file))
                ?? throw new InvalidOperationException("The bundled addon is incomplete.");
            using var reader = new StreamReader(resource, Encoding.UTF8);
            var content = reader.ReadToEnd();
            if (file == "AIAssistant.toc" && product == "Retail")
                content = content.Replace("## Interface: 16001", $"## Interface: {AIAssistant.Core.GameProduct.RetailInterface}")
                    .Replace("## AllowLoadGameType: camelot", "## AllowLoadGameType: mainline");
            var path = Path.Combine(target, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", content, new UTF8Encoding(false));
            File.Move(path + ".tmp", path, true);
            if (File.ReadAllText(path) != content) throw new IOException("Addon verification failed: " + file);
        }
        // An explicitly requested addon update also retires the former inbound diagnostic channel.
        foreach (var file in new[] { "Diagnostics.lua", "ApprovedDiagnostic.lua", "ApprovedDiagnostic.lua.tmp", "BridgeInbox.lua",
            "Core.lua", "Batching.lua", "UI.lua", "Locale.lua" })
            File.Delete(Path.Combine(target, file));
        return target;
    }
}
