using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

internal static class EquipmentProgress
{
    // Only positive slot observations explain a saved-set switch. Retain every
    // pending event for the next assessment, including transient intermediate items.
    internal static bool Local(CharacterState state,IReadOnlyList<HistoricalEvent> changes)
    {
        if (changes.Count==0 || changes.Any(e=>e.Event.Kind!="equipment_changed" || e.SessionId!=state.SessionId)
            || state.AssessedAt<=0 || state.ChecklistRefresh is not null || state.NavigationRefresh is not null
            || state.UncertainBatchId is not null || state.Strategy.PendingPresentation is not null
            || !ObservationComparison.NavigationQuestsEquivalent(state.AssessedSections.GetValueOrDefault("quests"),state.Sections.GetValueOrDefault("quests"))
            || !ObservationComparison.Equivalent("completedQuests",state.AssessedSections.GetValueOrDefault("completedQuests"),state.Sections.GetValueOrDefault("completedQuests"))
            || string.IsNullOrWhiteSpace(state.Advice.NextSteps) || PlayerObjectives.PlanChanged(state)
            || SqliteKnowledgeStore.ClientKey(state) is not {} client
            || SqliteKnowledgeStore.ClientKey(state with {Sections=state.AssessedSections})!=client
            || state.Sections.GetValueOrDefault("equipment") is not {Status:"available",Data:{} equipment} current
            || state.AssessedSections.GetValueOrDefault("equipment") is not {Status:"available",Data:{} baseline}
            || current.ObservedAt<changes.Max(e=>e.Event.ObservedAt)
            || equipment["slots"] is not JsonArray now || baseline["slots"] is not JsonArray old) return false;

        var touched = changes.Select(c=>c.Event.Key).ToHashSet();
        if (now.Count != old.Count || old.Count==0 || now.Count>64) return false;
        if (touched.Any(k=>!int.TryParse(k,out var n)||n<=0)) return false;
        static JsonObject? Slot(JsonArray slots,string key)
        {
            var matching=slots.OfType<JsonObject>().Where(s=>s["slot"]?.ToString()==key).Take(2).ToList();
            return matching.Count==1 ? matching[0] : null;
        }
        static bool Positive(JsonNode? value) => value is JsonValue flag && flag.TryGetValue<bool>(out var yes) && yes;
        static bool Same(JsonObject a, JsonObject b) =>
            Positive(a["empty"]) && Positive(b["empty"]) && a["itemId"] is null && b["itemId"] is null
            || int.TryParse(a["itemId"]?.ToString(),out var id) && id>0 && b["itemId"]?.ToString()==id.ToString()
                && a["link"]?.ToString() is {Length:>0} link && b["link"]?.ToString()==link;

        var changed = new List<string>();
        var all = now.OfType<JsonObject>().Select(s=>s["slot"]?.ToString()).ToHashSet();
        if (all.Count!=now.Count || !touched.IsSubsetOf(all)) return false;
        foreach(var key in all)
        {
            if (key is null || Slot(old,key) is not {} before || Slot(now,key) is not {} after) return false;
            if (!Same(before,after))
            {
                if (!touched.Contains(key)) return false;
                changed.Add(key);
            }
        }
        if (changed.Count==0) return true;
        if (state.Sections.GetValueOrDefault("equipmentSets") is not {Status:"available" or "partial",Data:{} sets} live
            || live.ObservedAt<changes.Max(e=>e.Event.ObservedAt)
            || state.AssessedSections.GetValueOrDefault("equipmentSets") is not {Status:"available" or "partial",Data:{} previous}
            || previous["sets"] is not JsonArray known || sets["sets"] is not JsonArray active) return false;
        // The destination must already have been known at the last assessment.
        return active.OfType<JsonObject>().Any(set => Positive(set["isEquipped"])
            && set["id"] is JsonValue id && set["slots"] is JsonArray slots
            && known.OfType<JsonObject>().Any(saved=>JsonNode.DeepEquals(id,saved["id"])
                && saved["slots"] is JsonArray original && changed.All(key =>
                    Slot(slots,key) is {} assigned && Slot(original,key) is {} prior
                    && !Positive(assigned["ignored"]) && !Positive(prior["ignored"])
                    && Same(prior,assigned) && Same(assigned,Slot(now,key)!))));
    }
}
