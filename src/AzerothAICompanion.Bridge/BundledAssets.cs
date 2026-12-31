using System.Reflection;
using System.Security.Cryptography;
using System.Text;
namespace AzerothAICompanion.Bridge;
internal static class BundledAssets
{
    private static Assembly Assembly => typeof(BundledAssets).Assembly;
    internal static readonly string[] AddonFiles =
        ["Bootstrap.lua", "Lib/Json.lua", "Lib/LibDeflate.lua", "Collectors.lua", "ProgressionCollectors.lua", "ContextCollectors.lua", "MapCollector.lua", "RetailCollectors.lua", "VisualContext.lua", "VisualLocation.lua", "CollectorCore.lua", Collector + ".toc"];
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
    private const string Collector = "AzerothAICompanion_Collector";
    private static readonly string[] AddonNames = [Collector, "AzerothAICompanion", "AIAssistant"];
    internal static readonly string[] ExportNames = AddonNames.Select(name => name + ".lua").ToArray();
    internal static bool IsExport(string path) => ExportNames.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase);
    private static bool HasAddon(string root, string name) =>
        File.Exists(Path.Combine(root, "Interface", "AddOns", name, name + ".toc"));
    internal static bool HasAddon(string root) => AddonNames.Any(name => HasAddon(root, name));

    public static List<string> FindExports(string gameDirectory)
    {
        if (!Supported(gameDirectory)) return [];
        var account = Path.Combine(gameDirectory, "WTF", "Account");
        try
        {
            if (!Directory.Exists(account)) return [];
            // An uninstalled collector can leave an export behind in the same account.
            var preferred = AddonNames.OrderByDescending(name => HasAddon(gameDirectory, name))
                .Select(name => name + ".lua").ToArray();
            return Directory.EnumerateDirectories(account)
                .SelectMany(path => preferred.Select(name => Path.Combine(path, "SavedVariables", name)).Where(File.Exists).Take(1))
                .OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }
    internal sealed record Installation(string Root, string Product, string Name);

    internal static IEnumerable<string> GameChoices(BridgeSettings settings, IEnumerable<string> discovered)
    {
        var saved = settings.GameFolders.Where(p => Product(p.Value) == p.Key).Select(p => p.Value);
        var configured = saved.Prepend(settings.GameDirectory).Where(Supported).ToArray();
        var siblings = FindGames(configured.Select(p => Directory.GetParent(p)?.FullName ?? ""));
        return configured.Concat(siblings).Concat(discovered).Where(Supported)
            .Select(p => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)))
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    internal static Installation[] Installed(BridgeSettings settings, IEnumerable<string> discovered) =>
        GameChoices(settings, discovered).Where(HasAddon).Select(p => Resolve(p)).ToArray();

    internal static Installation Resolve(string gameDirectory)
    {
        var root = Path.GetFullPath(gameDirectory).TrimEnd(Path.DirectorySeparatorChar);
        var product = Product(root) ?? throw new InvalidOperationException("Choose the installed _forever_ or _retail_ game folder.");
        // WoW keys SavedVariables by addon folder. Update an existing collector in place.
        var installed = AddonNames.Where(name => HasAddon(root, name)).ToArray();
        if (installed.Length > 1)
            throw new InvalidOperationException("Multiple collector installations found. Keep only the collector with your saved data before updating.");
        return new(root, product, installed.SingleOrDefault() ?? Collector);
    }

    public static string InstallAddon(string gameDirectory, string backupDirectory) =>
        Install(Resolve(gameDirectory), backupDirectory, new());

    internal static Version? CollectorVersion(Installation game)
    {
        var path = Path.Combine(game.Root, "Interface", "AddOns", game.Name, game.Name + ".toc");
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > 65536 || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return null;
        const string prefix = "## Version:";
        var fields = File.ReadLines(path).Where(line => line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return fields.Length == 1 && Version.TryParse(fields[0][prefix.Length..].Trim(), out var version)
            && version.Build >= 0 && version.Revision < 0 ? version : null;
    }

    internal static void UpdateInstalled(Installation[] games, string backupDirectory, Action<bool> finish) =>
        InstallSelected(games, backupDirectory, finish, requireInstalled: true);

    internal static void InstallSelected(Installation[] games, string backupDirectory, Action<bool> finish,
        bool requireInstalled = false)
    {
        var undo = new Stack<Action>();
        try
        {
            foreach (var game in games)
            {
                if (Product(game.Root) != game.Product || (requireInstalled && !HasAddon(game.Root)) || Resolve(game.Root) != game)
                    throw new IOException("Collector installation changed. Restart and try again.");
                Install(game, backupDirectory, undo);
            }
            finish(undo.Count > 0);
        }
        catch (Exception failure)
        {
            var errors = new List<Exception> { failure };
            foreach (var restore in undo)
                try { restore(); } catch (Exception error) { errors.Add(error); }
            if (errors.Count > 1) throw new AggregateException("Check the Collector backups in AddonBackups.", errors);
            throw;
        }
    }

    private static string Install(Installation game, string backupDirectory, Stack<Action> undo)
    {
        var (root, product, name) = game;
        var target = Path.Combine(root, "Interface", "AddOns", name);
        var backup = Path.Combine(backupDirectory, "AddonBackups", DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-ffff") + "-" + product + "-" + Guid.NewGuid().ToString("N"));
        void Change(string path, string? content)
        {
            for (var dir = new DirectoryInfo(Path.GetDirectoryName(path)!); dir != null; dir = dir.Parent)
                if (dir.Exists && dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException("The Collector path contains a linked directory.");
            var exists = File.Exists(path);
            if (exists && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("The Collector contains a linked file.");
            if (exists ? content != null && File.ReadAllText(path) == content : content == null) return;
            var original = Path.Combine(backup, Path.GetRelativePath(target, path));
            if (exists)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(original)!);
                File.Copy(path, original);
            }
            if (content == null) File.Delete(path);
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllText(temporary, content, new UTF8Encoding(false));
                    File.Move(temporary, path, true);
                }
                finally { File.Delete(temporary); }
            }
            undo.Push(() => { if (exists) File.Copy(original, path, true); else File.Delete(path); });
            if (content != null && File.ReadAllText(path) != content) throw new IOException("Addon verification failed.");
        }
        foreach (var file in AddonFiles)
        {
            using var resource = Assembly.GetManifestResourceStream("Addon." + Path.GetFileName(file))
                ?? throw new InvalidOperationException("The bundled addon is incomplete.");
            using var reader = new StreamReader(resource, Encoding.UTF8);
            var content = reader.ReadToEnd();
            if (file == "Bootstrap.lua")
                content += "\nA.installedByCompanion = true\n";
            var manifest = file == Collector + ".toc";
            if (manifest && product == "Retail")
                content = content.Replace("## Interface: 16001", $"## Interface: {AzerothAICompanion.Core.GameProduct.RetailInterface}")
                    .Replace("## AllowLoadGameType: camelot", "## AllowLoadGameType: mainline");
            if (name == "AIAssistant")
                content = content.Replace("AzerothAICompanionDB", "AIAssistantDB")
                    .Replace("AzerothAICompanionExport", "AIAssistantExport");
            var path = Path.Combine(target, manifest ? name + ".toc" : file);
            Change(path, content);
        }
        // An explicitly requested addon update also retires the former inbound diagnostic channel.
        foreach (var file in new[] { "Diagnostics.lua", "ApprovedDiagnostic.lua", "ApprovedDiagnostic.lua.tmp", "BridgeInbox.lua",
            "Core.lua", "Batching.lua", "UI.lua", "Locale.lua" })
            Change(Path.Combine(target, file), null);
        return target;
    }
}
