using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

internal static class QuestLeadSources
{
    internal static bool Accepts(string client, GameDataRecord row) => row.Dataset == "questLeads" &&
        row.Provenance.SourceEdition switch
        {
            "Forever" => ForeverQuestChains.Compatible(client),
            "Retail" => RetailQuestChains.Compatible(client),
            _ => false
        };

    internal static IReadOnlyList<GameDataRecord> Read(string directory, CharacterState state, long now)
    {
        if (SqliteKnowledgeStore.ClientKey(state) is not { } key
            || state.Sections.GetValueOrDefault("character") is not {Status:"available" or "partial", Data: JsonObject character} section
            || section.ObservedAt > now || character["faction"]?.ToString() is not ("Alliance" or "Horde")
            || !int.TryParse(character["level"]?.ToString(), out var level) || level is < 1 or > 1000) return [];
        var retail = RetailQuestChains.Compatible(key);
        if (!retail && !ForeverQuestChains.Compatible(key)) return [];
        var faction = character["faction"]!.ToString();
        var active = new HashSet<int>();
        if (state.Sections.GetValueOrDefault("quests") is {Status:"available" or "partial", Data:JsonObject log} observed
            && observed.ObservedAt <= now && log["active"] is JsonArray rows)
            foreach (var row in rows.OfType<JsonObject>())
                if (int.TryParse(row["id"]?.ToString(), out var id) && id > 0) active.Add(id);
        try
        {
            foreach (var slot in new[] { "current", "previous" })
            {
                if (QuestChainUpdates.Load(directory,retail,slot) is not {} saved) continue;
                var revision = saved.Revision;
                using var archive = new ZipArchive(new MemoryStream(saved.Bytes), ZipArchiveMode.Read);
                var rowsFromArchive = retail ? RetailQuestChains.FromArchive(archive,active)
                    : ForeverQuestChains.FromArchive(archive,character,faction,level,active);
                var proof = new GameDataProvenance("Unverified quest diagram leads. Source build unknown.",
                    SourceRevision: QuestChainUpdates.Name(key) + " " + revision.Version, RetrievedAt: revision.RetrievedAt,
                    Sources: [new(revision.Source,revision.Digest,revision.RetrievedAt)]) { Edition = retail ? "Retail" : "Forever" };
                return rowsFromArchive.Select(row => row with { Provenance = proof }).ToArray();
            }
            var file = new FileInfo(Path.Combine(directory, retail ? RetailQuestChains.FileName : ForeverQuestChains.FileName));
            if (!file.Exists || file.Length <= 0 || file.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || (retail ? file.Length != RetailQuestChains.Size : file.Length > 1_000_000)) return [];
            using var input = file.OpenRead();
            if (input.Length != file.Length) return [];
            var digest = retail ? RetailQuestChains.Digest : ForeverQuestChains.Digest;
            if (Convert.ToHexString(SHA256.HashData(input)) != digest) return [];
            input.Position = 0;
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            return retail ? RetailQuestChains.FromArchive(zip, active)
                : ForeverQuestChains.FromArchive(zip, character, faction, level, active);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException or OverflowException or ArgumentException)
        {
            return [];
        }
    }
}
