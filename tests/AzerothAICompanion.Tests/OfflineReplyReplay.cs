using System.Text.Json;
using System.Text.Json.Nodes;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

// Explicit offline diagnostic. The caller supplies the captured projections in
// memory. No provider, storage access, publication, event acknowledgement or retries.
public static class OfflineReplyReplay
{
    public static string Check(string json)
    {
        var row=JsonNode.Parse(json)!.AsObject();
        var state=row["state"]!.Deserialize<CharacterState>(Protocol.Json)!;
        var raw=row["response"]!.AsObject();
        var now=row["at"]!.GetValue<long>();
        var nav=row["navigation"]!.GetValue<bool>();
        var search=row["search"]!.GetValue<bool>();
        var original=raw.ToJsonString();
        if (nav) NavigationRequests.ExpandResponse(raw);
        var (text,sections)=AdviceFormat.Parse(raw);
        var sources=raw["sources"]!.Deserialize<List<Citation>>(Protocol.Json)!
            .Where(s=>Uri.TryCreate(s.Url,UriKind.Absolute,out var uri) && uri.Scheme is "http" or "https").Distinct().ToList();
        var reply=new Recommendation(text,sources,"offline",true,search,sections,
            AdviceFormat.ReadPins(raw,sources,search),AdviceFormat.ReadPlan(raw),
            NavigationNetworks.Read(raw,sources,search,state,now,nav,nav),
            AdviceFormat.ReadPlan(raw,"opportunisticQuestIds"),AdviceFormat.ReadPlan(raw,"abandonQuestIds"));
        string previous;
        try
        {
            if (nav && reply.NavigationNetwork is null) throw new ProtocolException("No valid network");
            ProgressionItineraries.ValidateBindings(state,reply,now);
            JourneyPlanning.Validate(state,reply);
            previous="Valid";
        }
        catch(ProtocolException e) { previous=e.Message.Split('.')[0]; }
        if (nav)
        {
            var result=ReplyEvidence.ValidateNavigation(reply,raw["navigationNetwork"]);
            return JsonSerializer.Serialize(new{previous,result.NoRouteEvidence,nodes=result.NavigationNetwork?.Nodes.Count??0});
        }
        if (raw["strategy"] is null || sections.StrategicReview is null) throw new InvalidDataException();
        var intent=row["intent"]!.Deserialize<PlanningIntentSnapshot>(Protocol.Json)!;
        if (intent.CharacterId!=state.CharacterId || intent.SessionId!=state.SessionId) throw new InvalidDataException();
        var strategy=StrategicResponseFormat.Read(raw["strategy"])!;
        var updated=ReplyEvidence.Reconcile(state,reply with {StrategyResponse=strategy},raw,now,(_,_)=>{});
        var resolved=updated.StrategyResponse!.Opportunities;
        var corrected=strategy.Opportunities.Zip(resolved).Count(pair=>!pair.First.Dependencies.SequenceEqual(pair.Second.Dependencies));
        int? eligibleBefore=null,eligibleAfter=null;
        if (row["checkEligibility"]?.GetValue<bool>()==true)
        {
            int Eligible(StrategicResponse candidate)
            {
                var bound=StrategicValidation.BindSources(state,candidate,sources,search,row["requestId"]!.ToString(),now);
                return StrategicOpportunities.Rank(state,bound.Opportunities,now).Count(d=>d.Eligible);
            }
            eligibleBefore=Eligible(strategy);
            eligibleAfter=Eligible(updated.StrategyResponse);
        }
        var unbound=resolved.SelectMany(o=>o.Dependencies).Count(id=>resolved.All(o=>o.Id!=id));
        var lostKeys=sections.Itinerary?.Actions.Sum(a=>a.DestinationKeys.Count)
            -updated.Advice!.Itinerary?.Actions.Sum(a=>a.DestinationKeys.Count);
        ProgressionItineraries.ValidateBindings(state,updated,now);
        JourneyPlanning.Validate(state,updated);
        updated=StrategicPlanning.BindSnapshot(intent,updated);
        if (raw.ToJsonString()!=original || updated.Advice!.NextSteps!=sections.NextSteps) throw new InvalidDataException();
        return JsonSerializer.Serialize(new{previous,eligibleBefore,eligibleAfter,corrected,unbound,lostKeys,steps=updated.Advice.Itinerary?.Actions.Count,
            unresolved=updated.Advice.Itinerary?.Actions.Where(a=>a.RequiresDestination && a.DestinationKeys.Count==0).Select(a=>a.Number),
            pins=updated.MapPins?.Count??0,removedStages=(sections.JourneyReview?.Horizon.Count??0)-(updated.Advice.JourneyReview?.Horizon.Count??0)});
    }
}
