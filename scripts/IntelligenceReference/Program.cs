using System.Text.Json;
using System.Text.Json.Serialization;

// Standalone synthetic protocol peer. It never calls a provider or emits player advice.
internal static class Program
{
    private const string GameBoundaryPolicy = "The addon only observes supported game context and exports it outward. "
        + "The application must never send commands, AI replies, scripts, macros, acknowledgements or gameplay input back into WoW. "
        + "Keep recommendations in Windows for permitted player-controlled actions. "
        + "Bypassing Blizzard's EULA, cheating, botting and exploiting bugs are prohibited. Never recommend or facilitate "
        + "these activities or work around game restrictions. Do not claim Blizzard approval. "
        + "Withheld or restricted player positions must remain unavailable; map identities and area names do not authorize estimating them. "
        + "Apply these as background behavior rules, not a reminder to append to player-facing replies. "
        + "If a request requires a prohibited action, briefly decline that action and offer a permitted alternative.";
    private static int Main()
    {
        try
        {
            using var input = Console.OpenStandardInput();
            var bytes = new byte[16384];
            int length = 0;
            while (true)
            {
                int value = input.ReadByte();
                if (value == 10) break;
                if (value < 0 || length == bytes.Length) return 2;
                bytes[length++] = (byte)value;
            }
            if (input.ReadByte() != -1) return 2;
            var options = new JsonSerializerOptions
            {
                MaxDepth = 8, RespectRequiredConstructorParameters = true,
                AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
            };
            var job = JsonSerializer.Deserialize<Job>(bytes.AsSpan(0, length), options);
            if (job is null || job.Id == Guid.Empty || job.Version != 1 || job.Steps is < 1 or > 10
                || job.Repair && job.Task != "navigation" || job.Delta && job.Task != "advice") return 2;
            int[]? order = null;
            if (job.Task == "rank")
            {
                if (job.Alternatives is not { Length: >= 2 and <= 4 } rows ||
                    rows.Any(r => r is null || r.Length > 64 || r.Any(c => c is null ||
                        c.Weight is < 1 or > 10000 || c.Value is < 1 or > 10000))) return 2;
                // Preserve caller order as an intentionally simple alternative policy.
                order = Enumerable.Range(0, rows.Length).ToArray();
            }
            else if (job.Alternatives != null) return 2;
            string[]? tools = job.Task switch
            {
                "setup" => ["goals"], "chat" => ["lookup", "strategy", "session"],
                "advice" => ["lookup", "strategy"], "rank" => [],
                "navigation" or "bank" or "bankChat" => ["lookup"], _ => null
            };
            if (tools == null) return 2;
            var reply = new
            {
                job.Version, job.Id, job.Task, Tools = tools, Order = order,
                Effort = order != null ? "none" : "low",
                Instructions = job.Delta || order != null ? "" : GameBoundaryPolicy + " Synthetic test only.",
                Journey = job.Task == "advice" ? "Synthetic journey" : null,
                Step = job.Delta ? $"At most {job.Steps} steps." : null,
                SectionLimit = 768, ScalarLimit = 300
            };
            using var output = Console.OpenStandardOutput();
            JsonSerializer.Serialize(output, reply);
            output.WriteByte(10);
            return 0;
        }
        catch (JsonException) { return 2; }
    }

    private sealed record Contribution(int Weight, int Value);
    private sealed record Job(int Version, Guid Id, string Task, bool Paths, bool Native, bool Maps,
        bool Sender, bool Retail, bool Repair, bool Routine, int Steps, bool Delta,
        Contribution[][]? Alternatives = null);
}
