using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MapPoiTooltipTests
{
    private static MapPoi Pin => new("quest:42", 1432, "Fixture Retrieval", "Quest", .33, .68,
        "Exported game map · Game quest map API", Notes: "Quest map marker; not an exact spawn location", QuestId: 42);
    private static CharacterState State() => new()
    {
        Sections = new() { ["quests"] = new("available", 100, JsonNode.Parse("""
            {"active":[{"id":42,"title":"Fixture Retrieval","objectives":[
                {"text":"Fixture foe slain: 3/8","type":"monster","numFulfilled":3,"numRequired":8},
                {"text":"Fixture supplies: 0/9","type":"item","numFulfilled":0,"numRequired":9},
                {"text":"Inspect the fixture","type":"event","finished":false},
                {"text":"Fixture message delivered","type":"event","finished":true}
            ]}]}
            """)!.AsObject()) }
    };

    [Fact]
    public void HoverShowsAllObservedTasksAndCountsWithoutTechnicalMarkerMetadataOrMutatingEvidence()
    {
        var state = State(); var before = JsonSerializer.Serialize(state, Protocol.Json);
        var text = MapPoiTooltip.Format(Pin, state);
        Assert.StartsWith("Fixture Retrieval\n", text);
        Assert.Contains("Kill: Fixture foe slain: 3/8", text);
        Assert.Contains("Collect: Fixture supplies: 0/9", text);
        Assert.Contains("Inspect the fixture", text);
        Assert.Contains("Fixture message delivered — Complete", text);
        Assert.DoesNotContain("API", text); Assert.DoesNotContain("Exported", text);
        Assert.DoesNotContain("Quest map marker", text); Assert.DoesNotContain("combat unconfirmed", text);
        Assert.DoesNotContain("33.0", text); Assert.DoesNotContain("Around your level", text);
        Assert.Equal(before, JsonSerializer.Serialize(state, Protocol.Json));
    }

    [Theory]
    [InlineData("Fixture supplies", "Collect: Fixture supplies: 4/9")]
    [InlineData("Fixture supplies: 0/9", "Collect: Fixture supplies: 4/9")]
    [InlineData("0/9 Fixture supplies", "Collect: Fixture supplies: 4/9")]
    public void StructuredProgressUpdatesTextCountersWithoutRepeatingThem(string objective, string expected)
    {
        var state = State(); var row = state.Sections["quests"].Data!["active"]![0]!["objectives"]![1]!;
        row["text"] = objective; row["numFulfilled"] = 4;
        Assert.Contains(expected, MapPoiTooltip.Format(Pin, state));
        Assert.DoesNotContain("0/9", MapPoiTooltip.Format(Pin, state));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1)]
    public void UnknownCountsKeepTheOriginalTaskWithoutInventingZeroProgress(int? current)
    {
        var state = State(); var row = state.Sections["quests"].Data!["active"]![0]!["objectives"]![1]!;
        row["text"] = "Fixture supplies"; row["numFulfilled"] = current;
        var text = MapPoiTooltip.Format(Pin, state);
        Assert.Contains("Collect: Fixture supplies\n", text); Assert.DoesNotContain("0/9", text);
    }

    [Theory]
    [InlineData("readyToTurnIn")]
    [InlineData("complete")]
    public void ReadyQuestsReplaceOldObjectiveInstructionsWithTheHandInAction(string readyField)
    {
        var state = State(); state.Sections["quests"].Data!["active"]![0]![readyField] = true;
        var text = MapPoiTooltip.Format(Pin, state);
        Assert.Contains("Ready to turn in: Fixture Retrieval", text);
        Assert.DoesNotContain("Kill:", text); Assert.DoesNotContain("Collect:", text);
        Assert.DoesNotContain("has been turned in", text);
    }

    [Fact]
    public void PickupAndTurnInActionsKeepAcceptanceAndObjectiveReadinessDistinct()
    {
        Assert.Contains("Accept quest: Fixture Retrieval", MapPoiTooltip.Format(Pin with { QuestPhase = "Pickup" }, null));
        Assert.Contains("Already in your quest log", MapPoiTooltip.Format(Pin with { QuestPhase = "Pickup" }, State()));
        var turnIn = MapPoiTooltip.Format(Pin with { QuestPhase = "TurnIn", QuestStart = true }, State());
        Assert.Contains("Turn in: Fixture Retrieval when the objectives are complete", turnIn);
        Assert.Contains("3/8", turnIn); Assert.DoesNotContain("Accept quest", turnIn);
    }

    [Theory]
    [InlineData("available", 43)]
    [InlineData("unavailable", 42)]
    public void MissingOrUnavailableQuestDataDoesNotBorrowOtherQuestsOrPreviousAssessmentCounts(string status, int questId)
    {
        var state = State(); state.Sections["quests"].Data!["active"]![0]!["id"] = questId;
        state = state with { AssessedSections = new(State().Sections) };
        state.Sections["quests"] = state.Sections["quests"] with { Status = status };
        var text = MapPoiTooltip.Format(Pin, state);
        Assert.Contains("task details are not available yet", text);
        Assert.DoesNotContain("3/8", text); Assert.DoesNotContain("0/9", text);
        Assert.DoesNotContain("API", text);
    }

    [Fact]
    public void PartialQuestLogCanSupplyCountsAndAreaMarkersRemainSearchAreas()
    {
        var state = State(); state.Sections["quests"] = state.Sections["quests"] with { Status = "partial" };
        var text = MapPoiTooltip.Format(Pin with { Geometry = "Area", Radius = .1, GroupQuest = true }, state);
        Assert.Contains("3/8", text); Assert.Contains("Search this area", text); Assert.Contains("Group/elite objective", text);
    }

    [Fact]
    public void OtherMarkersKeepUsefulDescriptionsWithoutShowingSourcesOrGeometry()
    {
        var text = MapPoiTooltip.Format(new("fixture", 1432, "Fixture Festival", "Landmark", .3, .4,
            "Exported game map · Game area POI API", Notes: "The festival lasts until tonight."), null);
        Assert.Contains("The festival lasts until tonight.", text); Assert.DoesNotContain("API", text);
        Assert.DoesNotContain("Point", text);
    }
}
