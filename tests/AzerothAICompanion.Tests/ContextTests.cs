using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ContextTests
{
    internal static ContextUpdate Update(string type = "snapshot", long baseline = 0, long version = 1,
        string batch = "batch-1", string session = "session-1") => new(1, type, "character-1", session,
        batch, baseline, version, 1000, new()
        {
            ["client"] = new("available", 1000, new JsonObject
                { ["flavor"] = "Forever", ["version"] = "1.60.1", ["build"] = "71139" }),
            ["character"] = new("available", 1000, new JsonObject { ["level"] = 14 })
        }, []);

    // Exercises the sourced-road fallback with an unavailable public version format.
    internal static ContextUpdate FutureClient()
    {
        var update=Update();update.Sections["client"].Data!["version"]="fixture";update.Sections["client"].Data!["build"]="71140";return update;
    }

    [Fact]
    public void DeltaReplacesChangedSectionsAndRetainsOthers()
    {
        var initial = ContextMerger.Apply(null, Update());
        var delta = Update("delta", 1, 2, "batch-2") with
        {
            Sections = new() { ["character"] = new("available", 1001, new JsonObject { ["level"] = 15 }) }
        };
        var result = ContextMerger.Apply(initial, delta);
        Assert.Equal("Forever", result.Sections["client"].Data!["flavor"]!.GetValue<string>());
        Assert.Equal(15, result.Sections["character"].Data!["level"]!.GetValue<int>());
        Assert.Equal(14, initial.Sections["character"].Data!["level"]!.GetValue<int>());
    }

    [Theory]
    [InlineData(0, 2, "session-1")]
    [InlineData(1, 2, "other-session")]
    [InlineData(1, 1, "session-1")]
    public void RejectsWrongBaseSessionOrStaleVersion(long baseline, long version, string session)
    {
        var initial = ContextMerger.Apply(null, Update());
        Assert.Throws<ProtocolException>(() => ContextMerger.Apply(initial,
            Update("delta", baseline, version, "next", session)));
    }

    [Fact]
    public void RejectsUnversionedOrUnknownFlavorContext()
    {
        var update = Update();
        update.Sections["client"].Data!["flavor"] = "Retail";
        Assert.Throws<ProtocolException>(() => ContextMerger.Apply(null, update));
        Assert.Throws<ProtocolException>(() => Protocol.Read(JsonSerializer.Serialize(update with { SchemaVersion = 9 }, Protocol.Json)));
    }

    [Fact]
    public void UnavailableDataIsPreservedAsUnknown()
    {
        var update = Update();
        update.Sections["bank"] = new("unavailable", 1000, null, "Not observed");
        Assert.Null(ContextMerger.Apply(null, update).Sections["bank"].Data);
    }

    [Fact]
    public void RecoverySnapshotsDoNotDuplicatePreviouslyObservedQuestHistory()
    {
        var update = Update() with { Events = [new(1, "quest_turned_in", "1", 1000)] };
        var first = ContextMerger.Apply(null, update);
        var recovered = ContextMerger.Apply(first, update with { BatchId = "new-batch", SnapshotVersion = 2 });
        Assert.Single(recovered.History);
    }

    [Fact]
    public async Task StoreUsesSafeCharacterFilenamesAndRoundTripsState()
    {
        var path = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-tests-" + Guid.NewGuid());
        try
        {
            var store = new JsonCharacterStore(path);
            var state = ContextMerger.Apply(null, Update() with { CharacterId = "../../player" });
            await store.SaveAsync(state, CancellationToken.None);
            var restored = await store.LoadAsync(state.CharacterId, CancellationToken.None);
            Assert.Equal(state.Version, restored!.Version);
            Assert.Single(Directory.GetFiles(path, "*.json"));
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path, true); }
    }

}
