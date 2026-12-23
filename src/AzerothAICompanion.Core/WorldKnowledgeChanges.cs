using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace AzerothAICompanion.Core;

public sealed partial class SqliteKnowledgeStore
{
    // Only positive, newer observations of the same identity can disprove a stored claim.
    // Do not turn missing sections, alternate recipes or transient quest stages into removals.
    internal void ReconcileFacts(CharacterState previous, CharacterState state, IReadOnlyList<HistoricalEvent> fresh, long now)
    {
        if (previous.CharacterId != state.CharacterId || ClientKey(state) is not {} client
            || ClientKey(previous) != client) return;
        var quests = state.Sections.GetValueOrDefault("quests");
        var recipes = state.Sections.GetValueOrDefault("recipes");
        bool Changed(string name, ObservedSection? section) => section is { Status:"available" or "partial", Data:not null }
            && section.ObservedAt > 0 && section.ObservedAt <= now
            && section.ObservedAt > (previous.Sections.GetValueOrDefault(name)?.ObservedAt ?? 0)
            && !JsonNode.DeepEquals(section.Data,previous.Sections.GetValueOrDefault(name)?.Data);
        var changedQuests = fresh.Any(e=>e.Event.Kind=="quest_accepted") && Changed("quests",quests);
        var changedRecipes = Changed("recipes",recipes);
        if (!changedQuests && !changedRecipes) return;
        try
        {
            var proofs = new List<(string Subject,string? Target,long At)>();
            var playerLevel=0;
            if (changedQuests && quests!.Data!["active"] is JsonArray active
                && state.Sections.GetValueOrDefault("character") is {Status:"available",Data:{} character} section
                && section.ObservedAt >= quests.ObservedAt && section.ObservedAt <= now
                && int.TryParse(character["level"]?.ToString(),out playerLevel) && playerLevel>0)
            {
                foreach(var row in active.OfType<JsonObject>())
                    if(int.TryParse(row["id"]?.ToString(),out var questId) && questId>0)
                        foreach(var e in fresh.Where(e=>e.SessionId==state.SessionId && e.Event.Kind=="quest_accepted"
                            && e.Event.Key==questId.ToString() && e.Event.ObservedAt<=quests.ObservedAt
                            && e.Event.ObservedAt>=previous.ExportedAt))
                            proofs.Add(("quest:"+questId,null,e.Event.ObservedAt));
            }
            if (changedRecipes)
            {
                var old=Schematics(previous.Sections.GetValueOrDefault("recipes"),client);
                var current=Schematics(recipes,client);
                var priorByOutput=old.ToLookup(r=>r.Output);
                var nextByOutput=current.ToLookup(r=>r.Output);
                foreach(var next in current)
                {
                    if(nextByOutput[next.Output].Count()!=1 || priorByOutput[next.Output].Count()!=1) continue;
                    var prior=priorByOutput[next.Output].Single();
                    if(next.Recipe!=prior.Recipe || next.Skill!=prior.Skill || next.At<=prior.At
                        || next.Ingredients.Count!=prior.Ingredients.Count || !next.Ingredients.Except(prior.Ingredients).Any()) continue;
                    foreach(var item in prior.Ingredients.Except(next.Ingredients))
                        proofs.Add(("item:"+next.Output,"item:"+item,next.At));
                }
            }
            if(proofs.Count==0) return;
            var facts=ReadFacts(state,now);
            var retirement=new List<(string Id,long At)>();
            foreach(var fact in facts)
            {
                var f=fact.Finding;
                foreach(var proof in proofs)
                {
                    if(proof.Subject!=f.Subject || proof.At<=fact.ResearchedAt) continue;
                    if(proof.Target is null)
                    {
                        if(f.Relation!="startsAt" || f.Requirements is not {MinimumLevel:>0} requirements
                            || playerLevel>=requirements.MinimumLevel
                            || !(requirements with {MinimumLevel=0}).Matches(state)) continue;
                    }
                    else if(f.Relation!="requires" || f.Target!=proof.Target || f.Requirements?.Matches(state)==false) continue;
                    retirement.Add((fact.Id,proof.At));
                    if(f.Shareable) retirement.Add((fact.RelationId,proof.At));
                }
            }
            if(retirement.Count==0) return;
            using var db=Open();
            using var tx=db.BeginTransaction();
            using var cmd=db.CreateCommand();
            cmd.Transaction=tx;
            cmd.CommandText="""
                UPDATE world_facts SET data=json_set(data,'$.supersededAt',$at)
                WHERE client=$client AND owner IN ('',$owner) AND id=$id AND expires>$now
                AND json_extract(data,'$.researchedAt')<$at AND json_extract(data,'$.supersededAt') IS NULL
                """;
            cmd.Parameters.AddWithValue("$owner",state.CharacterId);
            cmd.Parameters.AddWithValue("$client",client);
            cmd.Parameters.AddWithValue("$now",now);
            var id=cmd.Parameters.Add("$id",SqliteType.Text);
            var at=cmd.Parameters.Add("$at",SqliteType.Integer);
            foreach(var record in retirement)
            {
                id.Value=record.Id;
                at.Value=record.At;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
        catch(Exception error) when(error is SqliteException or IOException or UnauthorizedAccessException)
        { /* Optional knowledge maintenance cannot invalidate an accepted observation. */ }
    }

    private sealed record Schematic(int Skill,int Recipe,int Output,long At,HashSet<int> Ingredients);

    private static List<Schematic> Schematics(ObservedSection? section,string client)
    {
        var result=new List<Schematic>();
        if(section is not {Status:"available" or "partial" or "stale",Data:{} data}
            || data["observedClient"] is not JsonObject source
            || string.Join("/",source["flavor"]?.ToString(),source["version"]?.ToString(),source["build"]?.ToString())!=client
            || data["professions"] is not JsonObject professions) return result;
        static int Number(JsonNode? n)=>n is JsonValue v && v.TryGetValue<int>(out var i) && i>0 ? i : 0;
        foreach(var (skillKey,value) in professions)
        {
            if(value is not JsonObject skill || skill["knownById"] is not JsonObject known
                || !long.TryParse(skill["observedAt"]?.ToString(),out var at) || at<=0 || at>section.ObservedAt
                || Number(skill["professionId"]) is not (>0 and var skillId) || skillId.ToString()!=skillKey) continue;
            foreach(var (key,entry) in known)
            {
                if(entry is not JsonObject row || Number(row["recipeId"]) is not (>0 and var recipe) || key!=recipe.ToString()
                    || Number(row["outputItemId"]) is not (>0 and var output)
                    || row["reagents"] is not JsonArray {Count:>0} slots) continue;
                var ingredients=new HashSet<int>();
                foreach(var slot in slots.OfType<JsonObject>())
                {
                    if(slot["required"] is not JsonValue flag || !flag.TryGetValue<bool>(out var required) || !required
                        || Number(slot["quantityRequired"])==0 || slot["variableQuantities"] is not (null or JsonArray {Count:0})
                        || slot["reagents"] is not JsonArray {Count:1} choices || choices[0] is not JsonObject item
                        || item["currencyID"] is not null || Number(item["itemID"]) is not (>0 and var id)) break;
                    ingredients.Add(id);
                }
                if(ingredients.Count==slots.Count) result.Add(new(skillId,recipe,output,at,ingredients));
            }
        }
        return result;
    }
}
