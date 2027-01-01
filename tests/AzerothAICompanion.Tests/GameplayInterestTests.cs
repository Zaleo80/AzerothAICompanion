using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;
using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Tests;

public sealed class GameplayInterestTests
{
    private const string Description = "Exploring is my favourite. I enjoy professions. I usually avoid PvP. I like dungeons with friends but would rather skip raids. I want to collect ten mounts.";

    private static JsonObject Row(string path, int weight, string quote, string condition = "") => new()
    {
        ["target"] = path, ["weight"] = weight, ["sourceQuote"] = quote, ["condition"] = condition
    };

    private static JsonObject Batch(params JsonObject[] items) => new()
        { ["goals"] = new JsonArray(), ["interests"] = new JsonArray(items) };

    private static StrategicToolSession Setup(CharacterState state) => new(state, ContextTests.Update() with
    {
        CharacterSetup = new(new() { Playstyle = new(Goals: Description) { UnifiedDescription = true } }),
        Purpose = RequestPurpose.Chat
    }, 1000);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OneDescriptionProducesSeparateInterestsAndAnAchievement(bool retail)
    {
        var state = RetailTests.State(retail);
        var tools = Setup(state);
        var batch = Batch(Row("G02", 3, "Exploring is my favourite"), Row("G06", 2, "I enjoy professions"),
            Row("G05", -1, "I usually avoid PvP"), Row("G04/Dungeons", 2, "I like dungeons with friends", "with friends"),
            Row("G04/Raids", -1, "would rather skip raids"));
        batch["goals"]!.AsArray().Add(JsonNode.Parse("""
            {"id":"mounts","title":"Collect ten mounts","kind":"Goal","scope":"character","description":"Collect ten mounts",
             "reason":"Personal ambition","sourceQuote":"I want to collect ten mounts","goalType":"Achievement","complementary":false,"equivalentIds":[]}
            """));
        tools.Invoke("strategy_propose_goals", batch);
        Assert.Empty(state.Preferences.GoalPreferences.Interests);
        var profile = GameplayInterests.Merge(GoalSuggestions.Reconcile(new(), tools.SetupSuggestions), tools.SetupInterests, Description);
        var selected = GoalSuggestions.Select(profile, profile.Suggestions, Description);
        Assert.Equal(5, selected.Interests.Count);
        Assert.Equal(10000, Assert.Single(selected.Goals).Weight);
        Assert.Empty(selected.HardConstraints);
        var loaded = JsonSerializer.Deserialize<GoalPreferenceProfile>(JsonSerializer.Serialize(selected, Protocol.Json), Protocol.Json)!;
        Assert.Equal(selected, loaded);
        state = state with { Preferences = new() { GoalPreferences = loaded } };
        Assert.Equal(3, GameplayInterests.LegacyFit(state, 1000, "Exploration"));
        Assert.Equal(2, GameplayInterests.Fit(state, 1000, "G06", "Fishing"));
        Assert.Equal(-1, GameplayInterests.LegacyFit(state, 1000, "PvP"));
        Assert.Equal(-1, GameplayInterests.LegacyFit(state, 1000, "Raids"));
        Assert.Null(GameplayInterests.LegacyFit(state, 1000, "Dungeons"));
        Assert.Null(GameplayInterests.Fit(state, 1000, "G04"));
        Assert.Null(GameplayInterests.Fit(state, 1000, "G09"));
        var model = CompactAdviceContext.Strategy(state, 1000)["preferences"]!["gameplayInterests"]!.ToJsonString();
        Assert.Contains("with friends", model);
        Assert.Contains("Dungeons · Enjoy · with friends", ProgressionOverview.Trends(state, 1000));
        Assert.DoesNotContain("sourceQuote", model);
        Assert.DoesNotContain("interests", CompactAdviceContext.Preferences(state.Preferences).ToJsonString());
    }

    [Fact]
    public void SchemaUsesTheSameCatalogPathsAndPermitsDescriptionsWithoutGoals()
    {
        var definition = StrategicToolSession.Definitions(new(new CharacterPreferences())).OfType<JsonObject>()
            .Single(t => t["name"]!.ToString() == "strategy_propose_goals")["inputSchema"]!;
        var fields = definition["properties"]!;
        Assert.Equal(0, fields["goals"]!["minItems"]!.GetValue<int>());
        var choice = fields["interests"]!["items"]!["properties"]!;
        var paths = choice["target"]!["enum"]!.AsArray().Select(p => p!.ToString()).ToHashSet();
        Assert.Contains("G04/Dungeons/CompleteDungeon", paths);
        Assert.DoesNotContain("G05/Dungeons", paths);
        Assert.Equal(GameplayCatalog.Domains.Count + GameplayCatalog.Elements.Count + GameplayCatalog.Activities.Count, paths.Count);
        Assert.Equal(new[] { -1, 1, 2, 3 }, choice["weight"]!["enum"]!.Deserialize<int[]>());
    }

    [Fact]
    public void SetupRejectsCrossDomainPathsUnquotedInterestsAndDuplicateProposalsAtomically()
    {
        var tools = Setup(RetailTests.State());
        var valid = Row("G04/Dungeons/CompleteDungeon", 2, "I like dungeons with friends", "with friends");
        Assert.Throws<ArgumentException>(() => tools.Invoke("strategy_propose_goals", Batch(Row("G05/Dungeons", 2, Description))));
        Assert.Throws<ProtocolException>(() => tools.Invoke("strategy_propose_goals", Batch(Row("G05", 3, "Invented"))));
        Assert.Throws<ProtocolException>(() => tools.Invoke("strategy_propose_goals", Batch(Row("G05", -1, Description, "never"))));
        Assert.Throws<ProtocolException>(() => tools.Invoke("strategy_propose_goals", Batch(Row("G02", 0, Description))));
        Assert.Empty(tools.SetupInterests);
        tools.Invoke("strategy_propose_goals", Batch(valid));
        Assert.Equal("CompleteDungeon", Assert.Single(tools.SetupInterests).ActivityId);
        Assert.Empty(tools.SetupSuggestions);
        Assert.Throws<ProtocolException>(() => tools.Invoke("strategy_propose_goals",
            Batch(Row("G02", 3, "Exploring is my favourite"), valid.DeepClone().AsObject())));
        Assert.Single(tools.SetupInterests);
    }

    [Fact]
    public void ManualRemovalsAndNarrowCorrectionsSurviveReanalysisWithoutLeakingToSharedGoals()
    {
        var item = new GameplayInterest("G04", 2, "I like dungeons with friends") { ElementId = "Dungeons", Condition = "with friends" };
        var other = new GameplayInterest("G04", -1, "would rather skip raids") { ElementId = "Raids" };
        var profile = new GoalPreferenceProfile
        {
            Interests = [item with { Condition = "with my guild", Weight = 3, Origin = "Player" },
                other with { Removed = true, Origin = "Player" }, new("G02", 3, "Earlier description")]
        };
        var updated = GameplayInterests.Merge(profile, [item, other], Description);
        Assert.Equal(profile, updated);
        var shared = new PlayerStrategyProfile("shared", 1, "", new() { Scope = "player", Goals = [new("g", "Goal", 10000, true)] });
        var state = RetailTests.State() with { SharedStrategy = shared, Preferences = new() { GoalPreferences = updated } };
        var inherited = GoalPreferences.Effective(state);
        Assert.Equal(profile.Interests, inherited.Interests);
        Assert.True(Assert.Single(inherited.Goals).Locked);
        Assert.Empty(GoalPreferences.Effective(state with { Preferences = new() }).Interests);
        Assert.Null(GameplayInterests.LegacyFit(state, 1000, "Raids"));
        Assert.DoesNotContain("interests", JsonSerializer.Serialize(shared, Protocol.Json));
    }

    [Fact]
    public async Task LegacyImportPreservesBothClientsAndSurvivesInterruptedSaveAndRestart()
    {
        var folder = Directory.CreateTempSubdirectory("gameplay-interest-");
        try
        {
            var old = new JsonCharacterStore(folder.FullName);
            var original = RetailTests.State(false) with { Preferences = new() { GoalPreferences = new()
            {
                Goals = [new("g", "Learn to heal", 10000, Locked: true)],
                HardConstraints = ["Avoid Raids"]
            } } };
            await old.SaveAsync(original, default);
            var legacyFile = Assert.Single(folder.GetFiles("*.json"));
            string legacy = await File.ReadAllTextAsync(legacyFile.FullName);
            Assert.DoesNotContain("\"interests\"", legacy);
            var store = new SqliteCharacterStore(folder.FullName);
            var imported = (await store.LoadAsync(original.CharacterId, default))!;
            Assert.Equal(original.Preferences, imported.Preferences);
            var profile = GameplayInterests.Merge(imported.Preferences.GoalPreferences,
                [new("G05", -1, "I usually avoid PvP"), new("G02", 3, "Exploring is my favourite")], Description);
            var updated = imported with { Preferences = imported.Preferences with { GoalPreferences = profile } };
            await store.SaveAsync(updated, default);
            var retail = RetailTests.State(true);
            await store.SaveAsync(retail, default);
            var restarted = new SqliteCharacterStore(folder.FullName);
            var restored = (await restarted.LoadAsync(original.CharacterId, default))!;
            Assert.Equal(updated.Preferences, restored.Preferences);
            Assert.True(Assert.Single(restored.Preferences.GoalPreferences.Goals).Locked);
            Assert.True(AdviceCoverage.Excluded(restored.Preferences.GoalPreferences, "Raids"));
            Assert.False(AdviceCoverage.Excluded(restored.Preferences.GoalPreferences, "Dungeons"));
            Assert.Empty((await restarted.LoadAsync(retail.CharacterId, default))!.Preferences.GoalPreferences.Interests);
            Assert.Equal(legacy, await File.ReadAllTextAsync(legacyFile.FullName));
            await restarted.SaveAsync(restored, default);
            using var interrupted = new CancellationTokenSource();
            interrupted.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => restarted.SaveAsync(CharacterGuidance.Reset(restored), interrupted.Token));
            Assert.Equal(updated.Preferences, (await restarted.LoadAsync(original.CharacterId, default))!.Preferences);
            await restarted.SaveAsync(CharacterGuidance.Reset(restored), default);
            Assert.Empty((await restarted.LoadAsync(original.CharacterId, default))!.Preferences.GoalPreferences.Interests);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task EarlierWritersCanOmitInterestsButCannotRestoreThemOverEditedOrResetProfiles()
    {
        var folder = Directory.CreateTempSubdirectory("interest-downgrade-");
        try
        {
            var original = RetailTests.State() with { Preferences = new() { GoalPreferences = new()
                { Version = 1, Interests = [new("G05", -1, "Avoid PvP")] } } };
            var store = new SqliteCharacterStore(folder.FullName);
            var shared = await store.LoadPlayerStrategyAsync(default, true);
            await store.SaveStrategicStateAsync(original, shared with { Version = shared.Version + 1 }, shared.Version, default);
            using var db = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = SqliteCharacterStore.DatabasePath(folder.FullName), Pooling = false }.ToString());
            db.Open();
            using var old = db.CreateCommand();
            old.CommandText = "UPDATE characters SET state=json_remove(state,'$.preferences.goalPreferences.interests')";
            old.ExecuteNonQuery();
            async Task<CharacterState> Reload() =>
                (await new SqliteCharacterStore(folder.FullName).LoadAsync(original.CharacterId, default))!;
            var recovered = await Reload();
            Assert.Equal(original.Preferences, recovered.Preferences);
            await store.SaveAsync(recovered, default);
            old.CommandText = """
                CREATE TRIGGER interrupt_save BEFORE DELETE ON character_interests
                BEGIN SELECT RAISE(ABORT, 'Simulate an interrupted write'); END;
                """;
            old.ExecuteNonQuery();
            await Assert.ThrowsAsync<SqliteException>(() => store.SaveAsync(CharacterGuidance.Reset(original), default));
            Assert.Equal(original.Preferences, (await Reload()).Preferences);
            old.CommandText = "DROP TRIGGER interrupt_save";
            old.ExecuteNonQuery();
            old.CommandText = "UPDATE characters SET state=json_set(json_remove(state,'$.preferences.goalPreferences.interests'),'$.preferences.goalPreferences.version',2)";
            old.ExecuteNonQuery();
            Assert.Empty((await Reload()).Preferences.GoalPreferences.Interests);
            await store.SaveAsync(recovered, default);
            old.CommandText = "UPDATE characters SET state=$state";
            old.Parameters.AddWithValue("$state", JsonSerializer.Serialize(CharacterGuidance.Reset(original), Protocol.Json));
            old.ExecuteNonQuery();
            Assert.Empty((await Reload()).Preferences.GoalPreferences.Interests);
            await store.SaveAsync(await Reload(), default);
            old.CommandText = "SELECT COUNT(*) FROM character_interests";
            Assert.Equal(0L, (long)old.ExecuteScalar()!);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void ClosestUnconditionalPreferenceWinsAndTemporaryChatOverridesExpire()
    {
        var profile = new GoalPreferenceProfile { Interests = [new("G04", 2, "I like PvE"),
            new("G04", 3, "Especially dungeons") { ElementId = "Dungeons" },
            new("G04", -1, "Except keystones") { ElementId = "MythicPlus" }] };
        var state = RetailTests.State() with { Preferences = new() { GoalPreferences = profile } };
        Assert.Equal(-1, GameplayInterests.Fit(state, 1000, "G04", "MythicPlus", "CompleteKeystone"));
        var inherited = state with { Preferences = new() { GoalPreferences = profile with { Interests = [.. profile.Interests.Take(2)] } } };
        Assert.Equal(3, GameplayInterests.Fit(inherited, 1000, "G04", "MythicPlus", "CompleteKeystone"));
        Assert.Equal(3, GameplayInterests.Fit(state, 1000, "G04", "Dungeons", "CompleteDungeon"));
        Assert.Equal(2, GameplayInterests.LegacyFit(state, 1000, "Raids"));
        var temporary = state with { PlayerMemory = [new("edit", "Dungeons", "Skip dungeons", "session", 1000,
            "r", "Skip dungeons", "Skip dungeons", state.SessionId, 1200, "", 0, []) { ActivityPreference = "Avoid" }] };
        Assert.Equal(-1, GameplayInterests.LegacyFit(temporary, 1100, "Dungeons"));
        Assert.Equal(3, GameplayInterests.LegacyFit(temporary, 1201, "Dungeons"));
        Assert.Null(GameplayInterests.Fit(state, 1000, "G05", "Dungeons"));
    }
}
