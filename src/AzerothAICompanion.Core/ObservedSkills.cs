using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

internal sealed record ObservedSkill(int Id, int? Parent, string? Name, int Rank, int? Cap, long At, string Section);

internal static class ObservedSkills
{
    private static int? Number(JsonNode? value) =>
        value is JsonValue scalar && scalar.TryGetValue<int>(out var n) && n>0 ? n : null;

    private static IEnumerable<ObservedSkill> Rows(ObservedSection? section,string key,bool expansion)
    {
        if (section is not { Status:"available" or "partial", Data:{} data } || data[key] is not JsonArray rows) yield break;
        foreach (var row in rows.OfType<JsonObject>())
        {
            if (Number(row[expansion?"professionID":"skillId"]) is not {} id
                || Number(row[expansion?"skillLevel":"rank"]) is not {} rank) continue;
            yield return new(id,Number(row[expansion?"parentProfessionID":"parentSkillLineId"]),
                row[expansion?"professionName":"name"]?.ToString(),rank,
                Number(row[expansion?"maxSkillLevel":"maximumRank"]),section.ObservedAt,
                expansion ? "professionSpecializations" : "professions");
        }
    }

    internal static IEnumerable<ObservedSkill> Read(CharacterState? state)
    {
        if (state==null) yield break;
        var rows=Rows(state.Sections.GetValueOrDefault("professions"),"observedSkillLines",false);
        if (!GameProduct.Retail(state))
        {
            foreach (var row in rows) yield return row;
            yield break;
        }
        if (SqliteKnowledgeStore.ClientKey(state)==null) yield break;
        var section=state.Sections.GetValueOrDefault("professionSpecializations");
        rows=rows.Concat(Rows(section,"professions",true)).Concat(Rows(section,"visibleExpansions",true));
        foreach (var group in rows.GroupBy(s=>s.Id))
        {
            var latest=group.Max(s=>s.At);
            var same=group.Where(s=>s.At==latest).ToArray();
            var parents=same.Select(s=>s.Parent).OfType<int>().Distinct().ToArray();
            var caps=same.Select(s=>s.Cap).OfType<int>().Distinct().ToArray();
            if (parents.Length>1 || caps.Length>1 || same.Any(s=>s.Rank!=same[0].Rank)) continue;
            yield return same[0] with { Parent=parents.Length==1?parents[0]:null, Cap=caps.Length==1?caps[0]:null,
                Name=same.Select(s=>s.Name).FirstOrDefault(n=>!string.IsNullOrWhiteSpace(n)) };
        }
    }
}
