using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class MainStepMarkerTests
{
    [Fact]
    public void MarkerNumbersFollowVisibleMainActionsInsteadOfTheBroaderRetainedQuestOrder()
    {
        var steps = Enumerable.Range(1, 5).Select(id => new ObjectiveStep(id, "Fixture quest " + id,
            "Objective", 1432, "pin-" + id, "Complete the observed objective", "Fixture", [])).ToList();
        var state = new CharacterState { Plan = new(steps, 1000),
            Advice = new(NextSteps: "1. Prepare equipment.\n2. Visit [Fixture quest 4](https://example.com/quest/4/).") };
        var numbers = MainAdvice.StepNumbers(state);
        Assert.Equal(2, numbers["pin-4"]); Assert.Single(numbers);
        Assert.DoesNotContain("pin-5", numbers.Keys);
        Assert.Empty(MainAdvice.StepNumbers(state with { Advice = new(NextSteps: "1. Prepare equipment.") }));
    }
}
