using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ScriptRemovalTests
{
    [Fact]
    public void ProviderSchemasAndSavedStateDiscardRetiredScriptFields()
    {
        foreach (var schema in new[] { AdviceFormat.Schema(false), AdviceFormat.Schema(true), ChatFormat.Schema() })
        {
            var properties = schema["properties"]!.AsObject();
            var required = schema["required"]!.AsArray().Select(v => v!.GetValue<string>()).ToList();
            foreach (var field in new[] { "diagnosticKind", "macroTitle", "macroText", "macroExplanation" })
            {
                Assert.False(properties.ContainsKey(field));
                Assert.DoesNotContain(field, required);
            }
        }

        var legacy = JsonNode.Parse(JsonSerializer.Serialize(new CharacterState
        {
            CharacterId = "Player-test", UncertainBatchId = "pending",
            PlayerNotes = [new("goal", 1000, "Keep my existing goal.")],
            Conversation = [new("My question", "My answer")]
        }, Protocol.Json))!.AsObject();
        legacy["script"] = JsonNode.Parse("""{"diagnosticKind":"money","macroText":"/cast Example"}""");
        legacy["diagnosticResults"] = JsonNode.Parse("""{"status":"available","observedAt":1000,"data":{"receipts":[]}}""");
        var state = JsonSerializer.Deserialize<CharacterState>(legacy.ToJsonString(), Protocol.Json)!;
        var saved = JsonNode.Parse(JsonSerializer.Serialize(state, Protocol.Json))!.AsObject();
        Assert.False(saved.ContainsKey("script"));
        Assert.False(saved.ContainsKey("diagnosticResults"));
        Assert.Equal("pending", state.UncertainBatchId);
        Assert.Equal("Keep my existing goal.", Assert.Single(state.PlayerNotes).Text);
        Assert.Equal("My question", Assert.Single(state.Conversation).Question);

        var settings = JsonSerializer.Deserialize<BridgeSettings>("""
            {"inboxPath":"retired.lua","automaticAdvice":true,"enableVisualLocationCapture":false,"enableVisualContextImport":true}
            """, Protocol.Json)!;
        var savedSettings = JsonNode.Parse(JsonSerializer.Serialize(settings, Protocol.Json))!.AsObject();
        Assert.False(savedSettings.ContainsKey("inboxPath"));
        Assert.False(savedSettings.ContainsKey("automaticAdvice"));
        Assert.False(savedSettings.ContainsKey("enableVisualLocationCapture"));
        Assert.False(savedSettings.ContainsKey("enableVisualContextImport"));
    }

    [Fact]
    public void ExplicitAddonUpdateBacksUpAndRemovesRetiredExecutableFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-script-removal-" + Guid.NewGuid());
        try
        {
            var game = Path.Combine(directory, "game");
            var target = Path.Combine(game, "Interface", "AddOns", "AzerothAICompanion_Collector");
            var data = Path.Combine(directory, "data");
            Directory.CreateDirectory(target);
            File.WriteAllText(Path.Combine(game, ".flavor.info"), "wowf");
            string[] retired = ["Diagnostics.lua", "ApprovedDiagnostic.lua", "ApprovedDiagnostic.lua.tmp", "BridgeInbox.lua",
                "Core.lua", "Batching.lua", "UI.lua", "Locale.lua"];
            foreach (var file in retired)
                File.WriteAllText(Path.Combine(target, file), "-- retired fixture");

            BundledAssets.InstallAddon(game, data);

            var toc = File.ReadAllText(Path.Combine(target, "AzerothAICompanion_Collector.toc"));
            Assert.DoesNotContain("Diagnostic", toc);
            Assert.DoesNotContain("RunApprovedDiagnostic", File.ReadAllText(Path.Combine(target, "CollectorCore.lua")));
            foreach (var file in retired)
            {
                Assert.False(File.Exists(Path.Combine(target, file)));
                Assert.Single(Directory.GetFiles(Path.Combine(data, "AddonBackups"), file, SearchOption.AllDirectories));
            }
            Assert.All(BundledAssets.AddonFiles, file => Assert.True(File.Exists(Path.Combine(target, file))));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }
}
