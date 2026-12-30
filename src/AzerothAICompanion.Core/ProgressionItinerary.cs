using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed record ItineraryOpportunity(string Text,string Condition,int RequiredSkillId=0);
public sealed record ItineraryAction(string Id,int Number,string Text,List<StepQuestRequirement> Requirements,
    bool ManualOnly,List<string> DestinationKeys,List<string> DependsOn,string Condition,List<ItineraryOpportunity> Opportunities,bool RequiresDestination=true)
{
    // Windows derives these links from the validated strategic review, never from provider-supplied IDs.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? ObjectiveIds { get; init; }
    // Display-only companions to the action. Neither changes confirmation or route identity.
    public string Tip { get; init; } = "";
    public string Outlook { get; init; } = "";
}
public sealed record ProgressionItinerary(List<ItineraryAction> Actions,bool Structured=true)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? DeferredTravel { get; init; }
    [JsonIgnore] public string Text=>string.Join("\n",Actions.Select(action=>$"{action.Number}. {action.Text}"));
}

/// <summary>One accepted intent model for prose, confirmations and sourced destination bindings.
/// It contains no observations, inferred completion, route geometry or executable actions.</summary>
public static class ProgressionItineraries
{
    private const string ActionIdPattern = "^[A-Za-z0-9:_-]{1,80}$";

    public static ProgressionItinerary For(CharacterState state) => RequestedSteps.Combine(state, Suggested(state));

    internal static ProgressionItinerary Suggested(CharacterState state)
    {
        if(state.Advice.Itinerary is {Structured:true} saved&&saved.Text==state.Advice.NextSteps.Trim())return saved;
        var pins=ResearchMapPins.PlanIdentity(state with { RequestedSteps = [] });
        var actions=new List<ItineraryAction>();
        foreach(var (number,text) in MainAdvice.Actions(state.Advice.NextSteps).Take(MainAdvice.Limit(state)))
        {
            var displayed = RequestedSteps.DisplayNumber(state.RequestedSteps, number);
            var old=state.NextStepChecks.FirstOrDefault(check=>check.Number==displayed&&check.Text==text);
            var definition=state.Advice.StepCompletion?.FirstOrDefault(entry=>entry.AdviceStep==number)
                ??NextStepChecklist.LegacyDefinition(state,number,text,old);
            var keys=MainAdvice.LegacyDestinationPins(state,number,text,pins).Select(pin=>pin.Id).ToList();
            actions.Add(new("legacy:"+number,number,text,definition.Requirements,definition.ManualOnly,keys,[],"",[]));
        }
        return new(actions,false);
    }
    public static List<MapPoi> DestinationPins(CharacterState state,int number,IEnumerable<MapPoi> candidates)
    {
        var action=For(state).Actions.FirstOrDefault(action=>action.Number==number);
        return action is null ? [] : DestinationPins(action, candidates);
    }

    internal static List<MapPoi> DestinationPins(ItineraryAction action, IEnumerable<MapPoi> candidates) =>
        candidates.Where(pin=>action.DestinationKeys.Contains(pin.Id)
            ||pin.ItineraryKey is {Length:>0} key&&action.DestinationKeys.Contains(key))
            .OrderBy(pin=>action.DestinationKeys.IndexOf(action.DestinationKeys.Contains(pin.Id)?pin.Id:pin.ItineraryKey!)).ToList();
    public static string ConfirmationScope(CharacterState state)
    {
        var itinerary=For(state);
        if(!itinerary.Structured)return NavigationNetworks.Fingerprint(state.Advice.NextSteps);
        return NavigationNetworks.Fingerprint(JsonSerializer.Serialize(itinerary.Actions.Select(action=>new
        {action.Id,action.Number,action.Requirements,action.ManualOnly,action.DestinationKeys,action.DependsOn,action.Condition,action.RequiresDestination}),Protocol.Json));
    }
    public static bool MatchesNetwork(CharacterState state,NavigationNetwork? network)=>network is not null
        && (For(state).Structured?network.ItineraryFingerprint==ConfirmationScope(state)
            :network.AdviceFingerprint==NavigationNetworks.Fingerprint(state.Advice.NextSteps));
    public static bool CompleteBindings(ItineraryAction action, IReadOnlyList<MapPoi> pins)
    {
        if (action.DestinationKeys.Count == 0) return false;
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in action.DestinationKeys)
        {
            if (pins.Where(pin => pin.Id == key || pin.ItineraryKey == key).Take(2).ToArray() is not [var match]
                || !used.Add(match.Id) || match.QuestId is > 0 && action.Requirements.Count > 0
                    && !ResearchMapPins.MatchesPhase(action, match)) return false;
        }
        return true;
    }

    internal static void ValidateBindings(CharacterState captured,Recommendation answer,long now)
    {
        if(answer.Advice?.Itinerary is not {Structured:true} itinerary)return;
        // Explicit keys promise usable destination evidence. Do not silently publish prose after
        // malformed coordinates, missing search evidence or a client change removed its pins.
        // Empty keys remain an honest unresolved destination, never permission to invent one.
        var pins=ResearchMapPins.Selected(ResearchMapPins.Candidates(captured,answer,now),itinerary)
            .Where(pin=>pin.Valid&&pin.NextStep&&pin.Geometry is "Point" or "Area").ToList();
        foreach(var action in itinerary.Actions.Where(action=>action.RequiresDestination&&action.DestinationKeys.Count>0))
            if(!CompleteBindings(action,pins))
                throw new ProtocolException($"Advice action {action.Number} references a destination without valid current-client sourced map pins. Use normalized coordinates in 0..1 and observed web research or applicable cached evidence. Previous guidance and pending changes are retained.");
    }
    internal static ProgressionItinerary? Read(JsonNode? value,string nextSteps)
    {
        if(value is null)return null;
        List<ItineraryAction>? actions;
        try{actions=value.Deserialize<List<ItineraryAction>>(Protocol.Json);}
        catch(JsonException){throw new ProtocolException("Invalid structured itinerary.");}
        if(actions is null||actions.Count>MainAdvice.Capacity)throw new ProtocolException("Invalid itinerary size.");
        if(actions.Count==0&&string.IsNullOrWhiteSpace(nextSteps))return null;
        var ids=new HashSet<string>(StringComparer.Ordinal);
        for(var i=0;i<actions.Count;i++)
        {
            var action=actions[i];
            if(action is null||action.Id is null||!Regex.IsMatch(action.Id,ActionIdPattern,RegexOptions.CultureInvariant)
                ||action.Number!=i+1||!ids.Add(action.Id)||action.Text is not {Length:>0 and <=4000}||action.Text.Contains('\n')
                ||!ValidNote(action.Tip)||!ValidNote(action.Outlook)
                ||action.Requirements is null||action.Requirements.Count>32||action.Requirements.Any(requirement=>requirement is null
                    ||requirement.QuestId<=0||requirement.Phase is not ("Pickup" or "Objective" or "TurnIn"))
                ||action.DestinationKeys is null||action.DestinationKeys.Count>32||action.DestinationKeys.Any(key=>string.IsNullOrWhiteSpace(key)||key.Length>200)
                ||action.DependsOn is null||action.DependsOn.Count>10||action.DependsOn.Any(id=>id==action.Id||!ids.Contains(id))
                ||action.Condition is not {Length:<=2000}||action.Opportunities is null||action.Opportunities.Count>4
                ||action.Opportunities.Any(opportunity=>opportunity is null||opportunity.Text is not {Length:>0 and <=1000}
                    ||opportunity.Condition is not {Length:>0 and <=1000}||opportunity.RequiredSkillId<0))
                throw new ProtocolException("Invalid itinerary action, reference or prerequisite order.");
        }
        var result=new ProgressionItinerary(actions);
        if(nextSteps.Trim()!="[clear]"&&nextSteps.Trim()!=result.Text)
            throw new ProtocolException("Advice text disagrees with its structured itinerary.");
        if(nextSteps.Trim()=="[clear]"&&actions.Count>0)throw new ProtocolException("A cleared itinerary cannot contain actions.");
        return result;
    }
    private static bool ValidNote(string? text) => text is { Length: <= 240 }
        && !text.Any(char.IsControl) && text.IndexOfAny(['☐','☑','\u2028','\u2029']) < 0;
    internal static JsonNode Schema()
    {
        var schema = JsonNode.Parse("""
        {"type":"array","maxItems":10,"items":{"type":"object","additionalProperties":false,"properties":{
          "id":{"type":"string","description":"Unique action identifier. Use letters, digits, colon, underscore or hyphen without spaces."},"number":{"type":"integer"},"text":{"type":"string","description":"Exact action text after the number in nextSteps, including identical wording and Markdown. nextSteps is the numbered projection of this itinerary, not an independently worded summary. Describe only this action and the quest phases it binds. If a later pickup or hand-in is selected, give it a separate conditional step with its own destination. Keep deferred phases out of this text. Name the verified destination here and supply coordinates through the destination binding."},
          "tip":{"type":"string","maxLength":240,"description":"Displayed when this is the first unchecked step. One short plain sentence with a practical technique or avoidable mistake for this action grounded in observations and verified facts. No changing counts, coordinates, required instructions or generic cautions. Empty when unhelpful."},
          "outlook":{"type":"string","maxLength":240,"description":"One punchy sentence in plain English, aim for 12 words or fewer. Connect this step to a concrete, verified benefit for the player's goals with a little character-appropriate Warcraft flair. Keep prerequisites conditional. No extra tasks, private review text or repeated labels. Empty when no useful link is known."},
          "requirements":{"type":"array","items":{"type":"object","additionalProperties":false,"properties":{
            "questId":{"type":"integer"},"phase":{"type":"string","enum":["Pickup","Objective","TurnIn"]}},"required":["questId","phase"]}},
          "manualOnly":{"type":"boolean"},"requiresDestination":{"type":"boolean","description":"True when this action requires reaching a location, even when it is on the current map. False for work such as inspecting gear or allocating talents that does not require going somewhere."},"destinationKeys":{"type":"array","maxItems":32,"items":{"type":"string","maxLength":200},"description":"Use a matching current, verified destination key or a key for a new sourced pin. Match the exact quest and phase where applicable. Name the destination in text and bind its key here so Windows can show the map and coordinates. Leave empty for preparation that requires no destination."},
          "dependsOn":{"type":"array","items":{"type":"string"},"description":"Exact identifiers of prerequisite actions earlier in this itinerary."},"condition":{"type":"string","description":"If a selected turn-in is not ready in the quest log, state that it requires the log to mark it ready. A full objective counter alone is insufficient."},
          "opportunities":{"type":"array","items":{"type":"object","additionalProperties":false,"properties":{
            "text":{"type":"string"},"condition":{"type":"string"},"requiredSkillId":{"type":"integer"}},"required":["text","condition","requiredSkillId"]}}},
          "required":["id","number","text","tip","outlook","requirements","manualOnly","requiresDestination","destinationKeys","dependsOn","condition","opportunities"]}}
        """)!;
        var fields = schema["items"]!["properties"]!;
        fields["id"]!["pattern"] = ActionIdPattern;
        fields["dependsOn"]!["items"]!["pattern"] = ActionIdPattern;
        return schema;
    }
}
