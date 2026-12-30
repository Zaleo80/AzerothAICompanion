using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

/// <summary>Frozen shortlist and search receipts for one already authorized turn.</summary>
internal sealed class KnowledgeRequest
{
    internal ResearchCheck Receipts { get; } = new();
    private readonly Dictionary<string,List<string>> snippets = new(StringComparer.Ordinal);
    private readonly HashSet<string> offered = new(StringComparer.Ordinal);
    private readonly string client;
    private readonly long captured;
    private readonly List<WorldFact> facts;
    private readonly List<WorldFact> eligible;
    private int searches;
    public object Summary { get; }
    public IReadOnlyList<GameDataRecord> Records {get;}

    public KnowledgeRequest(CharacterState state, ContextUpdate update, long now)
    {
        client=SqliteKnowledgeStore.ClientKey(state)!;
        captured=now;
        facts=state.WorldFacts!.Where(f=>f.Current(client,now)).ToList();
        var priority = new HashSet<string>();
        var active = new HashSet<string>();
        var selectedQuests = update.ChatObjective?.QuestRequirements.Select(r=>"quest:"+r.QuestId).ToHashSet() ?? [];
        var changed = update.Events.Where(e=>PriorityScheduling.IsQuestChange(e.Kind))
            .Select(e=>"quest:"+e.Key).ToHashSet(StringComparer.Ordinal);
        priority.UnionWith(changed);
        foreach(var c in NextStepChecklist.Current(state,now).Where(c=>c.CompletedAt is null))
            foreach(var r in c.Requirements) priority.Add("quest:"+r.QuestId);
        if(state.Sections.GetValueOrDefault("quests") is {Status:"available" or "partial",Data:{} data}
            && data["active"] is JsonArray quests)
            foreach(var row in quests.OfType<JsonObject>())
            {
                active.Add("quest:"+row["id"]);
                if(row["objectives"] is JsonArray objectives)
                    foreach(var objective in objectives.OfType<JsonObject>())
                        if(objective["itemId"] is {} id) active.Add("item:"+id);
            }
        var intent=StrategicPlanning.Capture(state,now);
        var focus=string.Join(" ",intent.Intentions.Select(i=>i.Text))+" "+RequestedSteps.Text(state);
        var words=Words(focus);
        // Named references connect different quests to the same contact or place.
        // This is a retrieval signal only. Never transfer one quest's criteria to another.
        var names=Regex.Matches(RequestedSteps.Text(state),@"\[([^\[\]\r\n]{4,120})\]")
            .Select(m=>m.Groups[1].Value.Trim()).Where(n=>n.Length>=4 && n.Any(char.IsLetter))
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(64).ToArray();
        var chat=update.Purpose==RequestPurpose.Chat ? update.Question+" "+update.ChatObjective?.Text : "";
        var question=Words(chat);
        var items=state.ItemReferences.Where(i=>i.ClientKey==client && i.ResearchedAt<=now && i.ExpiresAt>now
            && i.Name is {Length:>0 and <=160}).ToList();
        foreach(var item in items)
            if(chat.Contains(item.Name,StringComparison.OrdinalIgnoreCase)
                || focus.Contains(item.Name,StringComparison.OrdinalIgnoreCase)) priority.Add("item:"+item.ItemId);

        eligible = facts.Where(f=>f.Finding.Requirements?.Matches(state)!=false).ToList();
        var related = eligible.Select(f=>f.Finding).Where(f=>priority.Contains(f.Subject) || selectedQuests.Contains(f.Subject))
            .Select(f=>f.Target).Where(id=>!string.IsNullOrEmpty(id)).ToHashSet(StringComparer.Ordinal);
        int Score(WorldFinding f)
        {
            var tokens=Words(f.Detail+" "+f.SourceUrl.Replace('-',' '));
            var named=names.Any(name=>f.Detail.Contains(name,StringComparison.OrdinalIgnoreCase));
            // An incidental word in a goal or URL should not displace current work.
            // Keep unrelated facts searchable, including those for past quests.
            if (!named && update.Purpose!=RequestPurpose.Chat && priority.Count>0 && f.Subject.StartsWith("quest:",StringComparison.Ordinal)
                && !priority.Contains(f.Subject) && !active.Contains(f.Subject) && !related.Contains(f.Subject)
                && !priority.Contains(f.Target) && !active.Contains(f.Target)) return 0;
            return (named?12:0) + (selectedQuests.Contains(f.Subject)?60:0)
                + (changed.Contains(f.Subject)?50:changed.Contains(f.Target)?40:0)
                + (priority.Contains(f.Subject)?30:priority.Contains(f.Target)?20:related.Contains(f.Subject)?15:0)
                + (active.Contains(f.Subject)?10:active.Contains(f.Target)?5:0)
                + tokens.Count(question.Contains)*8 + tokens.Count(words.Contains);
        }
        var selected=new JsonArray();
        var budget=3000;
        foreach(var fact in eligible
            .Select(f=>(Fact:f,Score:Score(f.Finding))).Where(x=>x.Score>0)
            .OrderByDescending(x=>x.Score).ThenByDescending(x=>x.Fact.ResearchedAt).Select(x=>x.Fact))
        {
            if (selected.Count==6) break;
            var f=fact.Finding;
            var row=JsonSerializer.SerializeToNode(new {fact.Id,f.Subject,f.Relation,f.Target,f.Detail,f.SourceUrl,
                fact.ResearchedAt,fact.ExpiresAt,f.Universal,f.Requirements},Protocol.Json)!;
            var size=JsonSerializer.SerializeToUtf8Bytes(row,Protocol.Json).Length;
            if(size>budget) continue;
            budget-=size;
            offered.Add(fact.Id);
            selected.Add(row);
        }
        // Historical choices explain deferral. They are never proof of current readiness.
        var prior = state.Advice.StrategicReview;
        var decisions = prior?.IntentSnapshot?.Revision == intent.Revision
            ? prior.Goals.Where(g=>g.Disposition is "Deferred" or "Blocked")
                .Select(g=>new {g.IntentionId,g.Disposition,g.Reason,g.NextMilestone,g.ReconsiderWhen})
                .Where(g=>JsonSerializer.SerializeToUtf8Bytes(g,Protocol.Json).Length<=700).Take(3).ToArray() : null;
        priority.UnionWith(selectedQuests);
        var planning = new QuestPlanning(state, facts, now, priority.Union(active).Union(changed).ToHashSet());
        var leads = state.QuestLeads.Where(r => QuestLeadSources.Accepts(client, r)).ToList();
        Records = facts.Select(f => f.Record(state)).Concat(planning.Rows).Concat(leads).ToArray();
        var researchLeads = leads.Count == 0 ? null : new
        {
            candidates = leads.Where(r => r.Category != "Chain" || priority.Contains(r.Id)).GroupBy(r => r.Category).Select(g => new { category = g.Key, ids = g.Take(4).Select(r => r.Id).ToArray() }).ToArray(),
            policy = "Optional quest archive, source build unknown. Query questLeads for search terms only. Query by id quest:N. Diagram links cannot establish mandatory steps, alternatives or eligibility. Dungeon map associations can cover entire chains. Independently verify all relevant requirements, identities and objectives on this exact build with web citations before use. Never cite leads as evidence or infer player progress."
        };
        var locations=ResearchMapPins.ForPlan(state,now).Where(p=>p.QuestId is >0 && (priority.Contains("quest:"+p.QuestId)
            || active.Contains("quest:"+p.QuestId))).Where(p=>p.Geometry is "Point" or "Area")
            .OrderByDescending(p=>changed.Contains("quest:"+p.QuestId)).ThenByDescending(p=>priority.Contains("quest:"+p.QuestId))
            .ThenByDescending(p=>p.NextStep).Take(12)
            .Select(p=>new{p.Id,p.QuestId,p.QuestPhase,p.MapId,name=p.Name.Length<=100?p.Name:null,p.Category,p.Geometry}).ToArray();
        var references=items.Where(i=>priority.Contains("item:"+i.ItemId)||active.Contains("item:"+i.ItemId))
            .OrderByDescending(i=>priority.Contains("item:"+i.ItemId)).Take(6).Select(i=>new{i.ItemId,i.Name}).ToArray();
        Summary=new { facts=selected, questPlanning=planning.Summary, researchLeads, researchLocationIds=locations, itemReferences=references, previousDecisionsToReconsider=decisions,
            policy="Current snapshot only. Match facts by subject, relation and target before searching. Reuse matching location ids as destinationKeys without resubmitting pins. Check missing details by exact id. Query game_data_query datasets knowledge, research and items. Shared facts and past decisions never prove access, eligibility or progress. Check requirements against this character. False or unknown eligibility needs verification before recommending execution." };
    }

    private static HashSet<string> Words(string text) => Regex.Matches(text,@"[\p{L}\p{N}]{4,}")
        .Select(m=>m.Value.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);

    internal bool Supports(string url, IReadOnlySet<string> retrieved, long now) =>
        eligible.Any(f => f.Finding.SourceUrl == url && f.Current(client, now)
            && (offered.Contains(f.Id) || retrieved.Contains(f.Id)));

    public void ObserveSearch(JsonNode item)
    {
        searches++;
        Receipts.Observe(item, (url, row) =>
        {
            if (row["snippet"] is JsonValue text && text.TryGetValue<string>(out var excerpt)
                && excerpt.Length is > 0 and <= 4096 && snippets.Count < 256)
            {
                if (!snippets.TryGetValue(url, out var results)) snippets[url] = results = [];
                if (results.Count < 4) results.Add(excerpt);
            }
        });
    }

    public List<WorldFact> Collect(JsonNode? answer,List<Citation> citations,long now,Action<string,object> trace,
        IReadOnlySet<string> retrieved,TokenUsage? usage)
    {
        var findings=new List<WorldFact>();
        if(answer?["newFindings"] is JsonArray rows)
            foreach(var row in rows.OfType<JsonObject>().Take(6))
            {
                try
                {
                    if(row.Deserialize<WorldFinding>(Protocol.Json) is not {} f || !f.Valid(client)
                        || !Receipts.Contains(f.SourceUrl) || !citations.Any(c=>c.Url==f.SourceUrl)
                        || facts.Any(old=>old.Finding==f) || findings.Any(old=>old.Finding==f)) continue;
                    var fact=new WorldFact(f,captured,0);
                    if(f.PublicSource && f.HasPublicScope && f.Detail.Length>0
                        && Regex.Matches(f.Detail,@"\S+").Count<=16
                        && snippets.TryGetValue(f.SourceUrl,out var excerpts)
                        && excerpts.Any(text=>text.Contains(f.Detail,StringComparison.Ordinal)))
                        fact=fact with {PublicEvidence="SourceFragment"};
                    findings.Add(fact with { ExpiresAt=captured+fact.Lifetime });
                }
                catch(JsonException) { /* A malformed optional finding is not advice. */ }
            }
        var used=answer?["reusedFacts"] is JsonArray ids ? ids.OfType<JsonValue>().Take(12)
            .Select(id=>id.ToString()).Distinct().Count(id=>(offered.Contains(id)||retrieved.Contains(id))
                && facts.Any(f=>f.Id==id && f.Current(client,now))) : 0;
        trace("Knowledge",new {available=facts.Count,preselected=offered.Count,lookedUp=retrieved.Count,
            reportedReused=used,webSearchActions=searches,newCandidates=findings.Count,requestUsage=usage});
        return findings;
    }
}
