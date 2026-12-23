using AzerothAICompanion.Core;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace AzerothAICompanion.Tests;

internal static class EngineFixture
{
    internal static bool Official => IntelligenceClient.Available;

    [ModuleInitializer]
    internal static void Install()
    {
        GameFiles.UseFixtures(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "game-fixtures.txt")).Trim());
        if (!IntelligenceClient.Available) IntelligenceClient.TestWorker = Reference;
    }

    internal static Plan Reference(TaskSpec s) => s.Task == "rank"
        ? new(1, s.Id, s.Task, "", "none", null, null, [], Enumerable.Range(0, s.Alternatives!.Length)
            .OrderByDescending(i => s.Alternatives[i].Sum(c => (long)c.Weight * c.Value)).ToArray())
        : new(1, s.Id, s.Task,
        s.Delta ? "" : ChatGptAdvisor.GameBoundaryPolicy + "\nSynthetic policy for " + s.Task,
        s.Task is "chat" or "setup" or "navigation" or "bankChat" ? "low" : s.Routine ? "medium" : "high",
        s.Task == "advice" ? "Synthetic journey" : null, s.Delta ? $"at most {s.Steps}" : null,
        s.Task switch
        {
            "chat" => ["lookup", "strategy", "session"],
            "setup" => ["goals"],
            "advice" => ["lookup", "strategy"],
            _ => ["lookup"]
        });

    internal static TaskSpec Spec(string task, bool paths = true, bool retail = false, int steps = 5) =>
        new(1, Guid.NewGuid(), task, paths, true, false, false, retail, false, false, steps, false);

    internal static string Prompt(string task, bool paths = true, bool retail = false, int steps = 5) =>
        IntelligenceClient.PrepareAsync(Spec(task, paths, retail, steps), default).GetAwaiter().GetResult().Instructions;
    internal static string AdviceJourney => IntelligenceClient.PrepareAsync(Spec("advice"), default).GetAwaiter().GetResult().Journey!;
}

public class IntelligenceProtocolTests
{
    [Fact]
    public async Task RankingCannotInjectDuplicateOrUnknownChoices()
    {
        var spec = EngineFixture.Spec("rank") with
        {
            Alternatives = [[new(2000, 9000)], [new(4000, 8000)], [new(4000, 8000)]]
        };
        var result = await IntelligenceClient.PrepareAsync(spec, default);
        Assert.Equal(new[] { 1, 2, 0 }, result.Order);
        Assert.Throws<InvalidDataException>(() => IntelligenceClient.Validate(spec, result with { Order = [1,1,0] }));
        Assert.Throws<InvalidDataException>(() => IntelligenceClient.Validate(spec, result with { Order = [3,2,0] }));
    }

    [Theory]
    [InlineData("chat")]
    [InlineData("navigation")]
    [InlineData("advice")]
    [InlineData("bank")]
    [InlineData("bankChat")]
    [InlineData("setup")]
    public async Task IsolatedTurn(string task)
    {
        var spec = EngineFixture.Spec(task);
        var plan = await IntelligenceClient.PrepareAsync(spec, default);
        Assert.Equal(spec.Id, plan.Id);
        Assert.Equal(EngineFixture.Reference(spec).Tools, plan.Tools);
        Assert.Contains(ChatGptAdvisor.GameBoundaryPolicy, plan.Instructions);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => IntelligenceClient.PrepareAsync(spec, cancelled.Token));
    }

    [Fact]
    public async Task RejectInvalidFramesAndCorruption()
    {
        var spec = EngineFixture.Spec("advice");
        var plan = EngineFixture.Reference(spec);
        string frame = JsonSerializer.Serialize(plan) + "\n";
        foreach (var invalid in new[] { "", frame + frame, frame.Trim(), new string('x', 524290),
            JsonSerializer.Serialize(plan with { Version = 2 }) + "\n",
            JsonSerializer.Serialize(plan with { Id = Guid.NewGuid() }) + "\n",
            JsonSerializer.Serialize(plan with { Task = "chat" }) + "\n",
            JsonSerializer.Serialize(plan with { Instructions = "no policy" }) + "\n",
            JsonSerializer.Serialize(plan with { Tools = ["shell"] }) + "\n" })
        {
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(invalid));
            await Assert.ThrowsAsync<InvalidDataException>(() => IntelligenceClient.ReadAsync(stream, spec, default));
        }
        using var binary = new MemoryStream([1,2,3]);
        Assert.Throws<InvalidDataException>(() => IntelligenceClient.Verify(binary, new string('0',64)));
    }
}
