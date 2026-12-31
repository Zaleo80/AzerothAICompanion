using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ProductNameTests
{
    [Theory]
    [InlineData("_forever_", "wowf")]
    [InlineData("_retail_", "wow")]
    public void InstalledCollectorMatchesExecutable(string folder, string flavor)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var game = root.CreateSubdirectory(folder).FullName;
            File.WriteAllText(Path.Combine(game, ".flavor.info"), flavor);
            File.WriteAllText(Path.Combine(game, "Wow.exe"), "");
            var addon = BundledAssets.InstallAddon(game, root.FullName);
            var version = SoftwareRelease.Current;
            Assert.Contains("A.installedByCompanion = true", File.ReadLines(Path.Combine(addon, "Bootstrap.lua")));
            Assert.Contains($"## Version: {version}", File.ReadLines(Path.Combine(addon, "AzerothAICompanion_Collector.toc")));
            Assert.Contains($"A.collectorVersion = \"{version}\"", File.ReadLines(Path.Combine(addon, "Bootstrap.lua")));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("AIAssistant")]
    [InlineData("AzerothAICompanion")]
    [InlineData("AzerothAICompanion_Collector")]
    public void CollectorAndDatabaseKeepExistingHistory(string name)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var game = Directory.CreateDirectory(Path.Combine(root.FullName, "_forever_")).FullName;
            File.WriteAllText(Path.Combine(game, ".flavor.info"), "wowf");
            var target = Path.Combine(game, "Interface", "AddOns", name);
            var toc = Path.Combine(target, name + ".toc");
            var prefix = name == "AIAssistant" ? name : "AzerothAICompanion";
            var database = Path.Combine(root.FullName, prefix + ".db");
            if (name != "AzerothAICompanion_Collector")
            {
                Directory.CreateDirectory(target);
                File.WriteAllText(toc, $"## SavedVariables: {prefix}DB, {prefix}Export");
                File.WriteAllText(database, "");
            }

            Assert.Equal(database, SqliteCharacterStore.DatabasePath(root.FullName));
            Assert.Equal(target, BundledAssets.InstallAddon(game, root.FullName));
            Assert.Single(Directory.GetDirectories(Path.Combine(game, "Interface", "AddOns")));
            Assert.True(BundledAssets.HasAddon(game));
            Assert.Contains($"## Version: {SoftwareRelease.Current}", File.ReadLines(toc));
            Assert.Contains($"## SavedVariables: {prefix}DB, {prefix}Export", File.ReadAllText(toc));
            Assert.Contains($"{prefix}Export = encoded", File.ReadAllText(Path.Combine(target, "CollectorCore.lua")));
            var folder = Directory.CreateDirectory(Path.Combine(game, "WTF", "Account", "test", "SavedVariables"));
            var export = Path.Combine(folder.FullName, name + ".lua");
            File.WriteAllText(export, $"{prefix}Export = \"{{}}\"");
            Assert.Equal(export, Assert.Single(BundledAssets.FindExports(game)));
            new BridgeSettings { SavedVariablesPath = export }.Validate();
            Assert.Equal("{}", LuaExchange.ReadExport(File.ReadAllText(export)));

            var other = name == "AzerothAICompanion_Collector" ? "AIAssistant" : "AzerothAICompanion_Collector";
            File.WriteAllText(Path.Combine(folder.FullName, other + ".lua"), "");
            Assert.Equal(export, Assert.Single(BundledAssets.FindExports(game)));
            var duplicate = Directory.CreateDirectory(Path.Combine(game, "Interface", "AddOns", other));
            File.WriteAllText(Path.Combine(duplicate.FullName, other + ".toc"), "");
            Assert.Throws<InvalidOperationException>(() => BundledAssets.InstallAddon(game, root.FullName));
        }
        finally { root.Delete(true); }
    }
}
