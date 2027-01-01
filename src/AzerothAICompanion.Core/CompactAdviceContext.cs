using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>Provider projections only. Original evidence remains in the immutable lookup snapshot.</summary>
public static class CompactAdviceContext
{

    public static JsonObject Preferences(CharacterPreferences preferences, bool includeGoals = false)
    {
        var view = JsonSerializer.SerializeToNode(preferences with
        {
            GoalPreferences = preferences.GoalPreferences with { Suggestions = [], Proposals = [], Interests = [] }
        }, Protocol.Json)!.AsObject();
        // Setup progress and empty legacy answers are local state, not player intent.
        view.Remove("needsOnboarding");
        view.Remove("llmRequestsEnabled");
        if (view["playstyle"] is JsonObject playstyle)
            foreach (var field in PlayerMemory.ProfileFields)
                if (string.IsNullOrWhiteSpace(playstyle[field]?.GetValue<string>())) playstyle.Remove(field);
        // The effective view includes the same selected goals, plus their resolved objective IDs.
        var profile = view["goalPreferences"]!.AsObject();
        profile.Remove("initialGoalsTextHash");
        profile.Remove("goalReviewVersion");
        if (includeGoals) return view;
        profile.Remove("goals");
        profile["goalsFrom"] = "strategicContext.preferences.goals";
        return view;
    }

    public static object Checklist(CharacterState state, long now) => NextStepChecklist.Current(state, now)
        .Select(check => new { check.Number, check.CreatedAt, check.CompletedAt, check.CompletionSource,
            check.ManualOnly, check.Requirements });

    internal static IEnumerable<GameplayEvent> Events(IReadOnlyList<GameplayEvent> events)
    {
        // Historical lifecycle echoes carry no new gameplay evidence for the provider.
        // Keep the latest marker for each kind and key. The captured batch remains intact.
        var latest = events.Where(e => PriorityScheduling.IsCharacterLifecycle(e.Kind))
            .GroupBy(e => (e.Kind, e.Key))
            .ToDictionary(group => group.Key, group => group.MaxBy(e => (e.ObservedAt, e.Sequence)));
        return events.Where(e => e.Kind != "bag_gear_changed" &&
            (!PriorityScheduling.IsCharacterLifecycle(e.Kind) || ReferenceEquals(e, latest[(e.Kind, e.Key)])));
    }

    public static Dictionary<string, ObservedSection> Sections(CharacterState state,
        IReadOnlyDictionary<string, ObservedSection>? changed = null, int sectionLimit = 768, int scalarLimit = 300) => TravelNavigation.ProviderSections(state, changed)
        .ToDictionary(pair => pair.Key, pair => pair.Key == "recipes"
            ? RecipeSummary(state, pair.Value) : Project(pair.Key, pair.Value, sectionLimit, scalarLimit));

    private static ObservedSection RecipeSummary(CharacterState state, ObservedSection section)
    {
        var rows = CraftPlanning.RecipeRows(state, section).ToArray();
        // A book switch can expose the same learned recipe in two filtered lists.
        // Preserve the observations. Only direct skill-line evidence resolves a conflicting book.
        static bool Verified(string book, JsonObject recipe) =>
            recipe["professionID"]?.ToString() == book || recipe["parentProfessionID"]?.ToString() == book;
        var evidence = rows.GroupBy(row => row.Recipe["recipeId"]!.ToString()).Select(group =>
        {
            var latest = group.OrderByDescending(row => row.At).ThenByDescending(row => Verified(row.Book,row.Recipe)).First();
            var conflict = group.Any(row => row.Book != latest.Book &&
                (!Verified(latest.Book,latest.Recipe) || Verified(row.Book,row.Recipe)));
            return (latest, conflict);
        }).ToArray();
        var ambiguous = evidence.Where(item => item.conflict)
            .Select(item => item.latest.Recipe["recipeId"]!.ToString()).ToHashSet();
        var available = StrategicResources.Capture(state, Math.Max(section.ObservedAt,
            state.Sections.GetValueOrDefault("inventory")?.ObservedAt ?? 0)).AvailableItems;
        var samples = evidence.Select(item => item.latest).OrderByDescending(row => row.At)
            .Select(row => new { row, inputs = CraftPlanning.CarriedInputs(row.Recipe, available) })
            .Where(item => item.inputs is not null).GroupBy(item => item.row.Book)
            .SelectMany(group => group.Take(6)).Take(16).Select(item => new
            {
                book = ambiguous.Contains(item.row.Recipe["recipeId"]!.ToString()) ? null : item.row.Book,
                id = item.row.Recipe["recipeId"], name = item.row.Recipe["name"]?.ToString() is { Length: <= 120 } name ? name : null,
                outputItemId = item.row.Recipe["outputItemId"],
                canSkillUpAtObservation = item.row.Recipe["canSkillUp"],
                difficultyAtObservation = item.row.Recipe["difficulty"], observedAt = item.row.At,
                requiredItemsForOne = item.inputs
            }).ToArray();
        var books = rows.GroupBy(row => row.Book).Take(32).Select(book => new
        {
            name = book.First().Name, learnedCount = book.Count(), lastObservedAt = book.Max(row => row.At),
            observationId = $"recipes/professions/{book.Key}/knownById"
        }).ToArray();
        return section with { Data = JsonSerializer.SerializeToNode(new
        {
            books, independentCarriedInputMatches = samples, detailAvailable = books.Length > 0,
            conflictingBookRecipeIds = ambiguous.Take(64).ToArray(),
            coverage = "Positive learned recipes only. Closed books retain evidence. Omitted recipes are unknown. Trainer offers are separate."
        }, Protocol.Json)!.AsObject() };
    }

    // Both Chat and assessments need non-equippable identities. Keep links, tooltips and individual
    // slots in the immutable observation tools. Partial gear stats need not hide a full bag scan.
    public static object? ChatBags(CharacterState state)
    {
        if (state.Sections.GetValueOrDefault("inventory") is not { Status: "available" or "partial", Data: { } data } inventory
            || data["contents"] is not JsonArray rows) return null;
        var counts = StrategicResources.CarriedItems(state);
        var names = new Dictionary<int, string?>();
        var unknownCounts = new HashSet<int>();
        var slots = new HashSet<(int, int)>();
        var allSlots = int.TryParse(data["occupiedSlots"]?.ToString(), out var occupied) && occupied == rows.Count;
        var complete = rows.Count <= 256 && (allSlots || inventory.Status == "available" && data["occupiedSlots"] is null);
        if (data["bags"] is JsonArray && data["carriedBagCoverage"]?.ToString() != "complete") complete = false;
        foreach (var row in rows.Take(256))
        {
            if (row is not JsonObject item || !int.TryParse(item["itemId"]?.ToString(), out var id) || id <= 0)
            {
                complete = false;
                continue;
            }
            if (int.TryParse(item["bag"]?.ToString(), out var bag) && bag >= 0
                && int.TryParse(item["slot"]?.ToString(), out var slot) && slot > 0)
                complete &= slots.Add((bag, slot));
            else if (inventory.Status == "partial") complete = false;
            if (!long.TryParse((item["stackCount"] ?? item["count"] ?? item["quantity"])?.ToString(), out var quantity)
                || quantity is <= 0 or > 1_000_000_000) unknownCounts.Add(id);
            var name = item["name"] is JsonValue value && value.TryGetValue<string>(out var text)
                && text.Length <= 128 && !string.IsNullOrWhiteSpace(text) ? text : null;
            names[id] = name ?? names.GetValueOrDefault(id);
        }
        return new
        {
            inventory.ObservedAt, inventory.Status,
            completeIdentities = complete && names.Values.All(name => name is not null),
            items = names.Select(pair => new { itemId = pair.Key, name = pair.Value,
                count = !unknownCounts.Contains(pair.Key) && counts.TryGetValue(pair.Key, out var count) ? (long?)count : null }).ToArray()
        };
    }

    private static ObservedSection Project(string name, ObservedSection section, int sectionLimit, int scalarLimit)
    {
        if (section.Data is not { } data) return section;
        // The quest index carries every known active quest and its supported objective counters once.
        if (name == "quests") return section with { Data = new JsonObject
        {
            ["logSpace"] = data["logSpace"]?.DeepClone(), ["detailAvailable"] = true,
            ["observationId"] = name, ["activeCount"] = (data["active"] as JsonArray)?.Count
        } };
        if (data.ToJsonString(Protocol.Json).Length <= sectionLimit || name is "character" or "client" or "zone" or "equipmentSets") return section;
        var summary = new JsonObject { ["detailAvailable"] = true, ["observationId"] = name };
        foreach (var (key, value) in data)
        {
            if (value is null || value is JsonValue && value.ToJsonString().Length <= scalarLimit)
                summary[key] = value?.DeepClone();
            else summary[key] = new JsonObject { ["observationId"] = name + "/" + key,
                ["count"] = value is JsonArray array ? array.Count : value is JsonObject obj ? obj.Count : null };
        }
        return section with { Data = summary };
    }

    private static int? Count(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<int>(out var n) && n >= 0 ? n : null;

    // Keep needs per quest. Only the selected leg establishes which items must coexist.
    private static IEnumerable<object> NonStackableNeeds(CharacterState state, JsonObject inventory, int? free,
        IReadOnlySet<int>? questIds)
    {
        if (state.Sections.GetValueOrDefault("quests") is not { Status: "available" or "partial", Data: { } log }
            || log["active"] is not JsonArray active || inventory["contents"] is not JsonArray contents) yield break;
        var singles = contents.OfType<JsonObject>().Where(item => Count(item["itemId"]) > 0)
            .GroupBy(item => Count(item["itemId"])!.Value)
            .Where(group => group.All(item => Count(item["maximumStackCount"]) == 1 && Count(item["stackCount"]) == 1))
            .Select(group => group.Key).ToHashSet();
        foreach (var quest in active.OfType<JsonObject>())
        {
            if (QuestActions.Failed(quest) || QuestActions.Ready(quest) || Count(quest["id"]) is not int questId
                || questId <= 0 || questIds is not null && !questIds.Contains(questId)
                || quest["objectives"] is not JsonArray objectives) continue;
            foreach (var objective in objectives.OfType<JsonObject>())
            {
                if (objective["type"]?.ToString() != "item" || objective["finished"]?.ToString() == "true"
                    || Count(objective["itemId"]) is not int itemId || !singles.Contains(itemId)
                    || Count(objective["numRequired"]) is not int required
                    || Count(objective["numFulfilled"]) is not int held || held >= required) continue;
                var slotsNeeded = required - held;
                yield return new { questId, itemId, slotsNeeded,
                    exceedsRegularSpace = free.HasValue ? slotsNeeded > free.Value : (bool?)null };
            }
        }
    }

    internal static object? InventorySummary(CharacterState state, IReadOnlySet<int>? questIds = null)
    {
        var inventory = state.Sections.GetValueOrDefault("inventory");
        if (inventory is null) return null;
        if (inventory is not { Status: "available" or "partial", Data: { } data })
            return new { inventory.Status, inventory.ObservedAt };

        var total = Count(data["regularTotalSlots"]);
        var free = Count(data["regularFreeSlots"]);
        var allTotal = Count(data["totalSlots"]);
        var allFree = Count(data["freeSlots"]);
        var valid = total > 0 && free <= total && total <= allTotal && free <= allFree
            && allFree - free <= allTotal - total;
        // Positive evidence only. A partial scan or a pending price cannot establish a sale.
        var greys = (data["contents"] as JsonArray)?.OfType<JsonObject>()
            .Count(item => Count(item["quality"]) == 0 && Count(item["vendorPriceCopper"]) > 0);
        return new
        {
            inventory.Status, inventory.ObservedAt,
            freeSlots = data["freeSlots"], totalSlots = data["totalSlots"],
            regularTotalSlots = valid ? total : null, regularFreeSlots = valid ? free : null,
            nonStackableNeeds = NonStackableNeeds(state, data, valid ? free : null, questIds).Take(128).ToArray(),
            belowThreeFree = valid ? free < 3 : (bool?)null,
            atLeast90PercentFull = valid ? 10L * free <= total : (bool?)null,
            observedSellableGreyStacks = greys, pendingItemCount = data["pendingItemCount"]
        };
    }

    public static object Preparation(CharacterState state, long? capturedAt = null)
    {
        object? Reference(string key) => state.Sections.TryGetValue(key, out var value)
            ? new { value.Status, value.ObservedAt, observationId = key, detailAvailable = true } : null;
        // A delta can omit unchanged bags even when the new journey needs more loot space.
        var character = state.Sections.GetValueOrDefault("character");
        if (character?.Data is { } data) character = character with { Data = new JsonObject(
            new[] { "classToken", "level", "maximumLevel", "experience", "requiredExperience", "restedExperience", "moneyCopper" }
                .Where(data.ContainsKey).Select(key => new KeyValuePair<string, JsonNode?>(key, data[key]?.DeepClone()))) };
        return new
        {
            development = DevelopmentReview.Summary(state),
            completion = CompletionReview.Summary(state),
            activities = ActivityReview.Summary(state, capturedAt ?? state.ImportedAt),
            character, experienceToNextLevel = GameplayProgression.Context(state).Mode == "EndGame" ? null : ExperienceGap(character),
            inventory = InventorySummary(state),
            previouslyShownTraining = state.ShownTraining.TakeLast(32),
            previousOpportunityWindows = state.Advice.PreparationReview?.OpportunityWindows ?? [],
            state.Preferences.SoloRole, state.Preferences.GroupRole, state.Preferences.AllowChallenging,
            professions = Reference("professions"), zone = Reference("zone"),
            knownSpells = Reference("spells"), talents = Reference("talents"), legacy = Reference("legacy"),
            pointCurrencies = new { talents = PointCurrencies(state.Sections.GetValueOrDefault("talents"),false),
                legacy = PointCurrencies(state.Sections.GetValueOrDefault("legacy"),true),
                policy = "Observed balances, not earned reward totals. Shared currency IDs are listed once, never summed across trees. Null means unknown or conflicting. Query entries, allocated ranks and effects before recommending." },
            trainer = Reference("trainer"), equipment = Reference("equipment"), equipmentSets = Reference("equipmentSets"),
            statistics = Reference("statistics"), party = Reference("party"), progression = Reference("progression")
        };
    }

    private static int? ExperienceGap(ObservedSection? character)
    {
        if (character is not { Status: "available" or "partial", Data: { } data }
            || !int.TryParse(data["experience"]?.ToString(), out var current)
            || !int.TryParse(data["requiredExperience"]?.ToString(), out var required)
            || current < 0 || current >= required) return null;
        return required - current;
    }

    internal static JsonArray PointCurrencies(ObservedSection? section,bool nested)
    {
        if(section is not {Status:"available" or "partial",Data:{} data})return [];
        var configurations=nested?(data["trees"] as JsonArray??[]).Take(32)
            .Where(tree=>tree?["status"]?.ToString() is "available" or "partial").Select(tree=>tree?["data"])
            :new JsonNode?[]{data};
        var rows=new List<(int Currency,int Tree,int? Quantity,bool? Staged)>();
        foreach(var config in configurations)
        {
            bool? staged=config?["hasStagedChanges"] is JsonValue flag&&flag.TryGetValue<bool>(out var value)?value:null;
            foreach(var tree in (config?["treeCurrencies"] as JsonArray??[]).Take(32))
            {
                if(!int.TryParse(tree?["treeId"]?.ToString(),out var treeId)||treeId<=0)continue;
                foreach(var currency in (tree?["currencies"] as JsonArray??[]).Take(32))
                    if(int.TryParse(currency?["traitCurrencyID"]?.ToString(),out var id)&&id>0)
                        rows.Add((id,treeId,int.TryParse(currency?["quantity"]?.ToString(),out var quantity)&&quantity>=0?quantity:null,staged));
            }
        }
        return new JsonArray(rows.GroupBy(row=>row.Currency).Take(64).Select(group=>
        {
            var quantities=group.Select(row=>row.Quantity).Distinct().ToList();
            return (JsonNode)new JsonObject { ["traitCurrencyId"]=group.Key,
                ["quantity"]=quantities.Count==1?quantities[0]:null,["conflicting"]=quantities.Count>1,
                ["treeIds"]=new JsonArray(group.Select(row=>row.Tree).Distinct().Select(id=>(JsonNode?)JsonValue.Create(id)).ToArray()),
                ["hasStagedChanges"]=group.Any(row=>row.Staged==true)?true:group.All(row=>row.Staged==false)?false:null };
        }).ToArray());
    }

    public static object Development(CharacterState state)
    {
        var talents = state.Sections.GetValueOrDefault("talents");
        var balances = PointCurrencies(talents,false);
        var ready = balances.Any(b => b?["quantity"]?.GetValue<int>() > 0
            && b?["hasStagedChanges"]?.GetValue<bool>() == false);
        // The observed tooltip may describe the current rank, not a future effect.
        static string? Text(JsonNode? n, int limit) => n is JsonValue value &&
            value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) && text.Length <= limit ? text : null;
        var choices = ready ? talents?.Data?["purchasableEntries"] as JsonArray : null;
        return new
        {
            allocated = (ready ? talents?.Data?["allocatedNodes"] as JsonArray : null)?
                .OfType<JsonObject>().Take(64).Select(e => new { tree = e["treeId"], node = e["nodeId"],
                    spell = e["spellId"], rank = e["currentRank"], max = e["maximumRanks"] }),
            talentsObservedAt = talents?.ObservedAt,
            balances,
            choices = (choices ?? []).OfType<JsonObject>()
                .Where(e => e["canPurchase"]?.ToString() == "true").Take(64)
                .Select(e => new { tree = e["treeId"], node = e["nodeId"], entry = e["entryId"],
                    spell = e["spellId"], rank = e["currentRank"], max = e["maximumRanks"],
                    name = Text(e["nameOverride"], 128) ?? Text(e["spellName"], 128),
                    observedSpellText = Text(e["spellDescription"], 384),
                    costs = (e["costs"] as JsonArray)?.OfType<JsonObject>().Take(8)
                        .Select(c => new { currencyId = c["ID"], amount = c["amount"] }) }),
            skills = ObservedSkills.Read(state).Where(s => s.Cap > 0 && s.Rank <= s.Cap)
                .Take(64).Select(s => new { s.Id, s.Name, s.Rank, s.Cap, s.At })
        };
    }

    public static JsonObject Objectives(CharacterState state, long now)
    {
        var view = JsonSerializer.SerializeToNode(PlayerObjectives.Context(state, now), Protocol.Json)!.AsObject();
        foreach (var item in view["items"]!.AsArray().OfType<JsonObject>())
        {
            // Keep source hashes here. Original text and proof records stay in strategy_read.
            item.Remove("evidence");
            if (item["source"] is JsonObject source)
            {
                if (JsonNode.DeepEquals(source["currentReferenceId"],source["referenceId"])) source.Remove("currentReferenceId");
            }
            var definition = item["definition"]!.AsObject();
            if (item["resetAt"] is null) item.Remove("resetAt");
            if (definition["activity"] is null) definition.Remove("activity");
            if (definition["journey"]?.ToString() == "Character") definition.Remove("journey");
            if (item["status"]?.ToString() is "Completed" or "Abandoned")
            {
                // Keep identity, achievement and recurrence. Full archived definitions remain in strategy_read.
                foreach (var key in new[] { "description", "constraints", "criteria", "activity", "expectedCopper",
                    "costEveryDays", "priority", "role", "investment", "dependencies", "mandatory" })
                    definition.Remove(key);
            }
            foreach (var key in new[] { "parentId", "dependencies", "criteria", "constraints" })
                if (definition[key] is null || definition[key]?.ToString() == "") definition.Remove(key);
            foreach (var key in new[] { "completedAt", "expiresAt", "acceptedAt" })
                if (item[key] is null || item[key]?.ToString()=="0") item.Remove(key);
            if (JsonNode.DeepEquals(definition["title"], definition["description"])) definition.Remove("description");
            foreach (var key in new[] { "completionSource", "blockingReason", "criteriaClientKey" })
                if (item[key]?.ToString() == "") item.Remove(key);
        }
        return view;
    }

    public static JsonObject Strategy(CharacterState state, long now)
    {
        var result = JsonSerializer.SerializeToNode(StrategicOrchestrator.Context(state, now), Protocol.Json)!.AsObject();
        result.Remove("objectives"); // playerObjectives is the single canonical objective view.
        result.Remove("metrics"); // Operational counters do not inform gameplay choices.
        result.Remove("outcomes");
        result.Remove("evidence");
        result["historyCounts"] = JsonSerializer.SerializeToNode(new
        {
            outcomes = state.Strategy.Outcomes.GroupBy(row => (row.Result, row.Attribution))
                .Select(group => new { group.Key.Result, group.Key.Attribution, count = group.Count() }),
            evidence = state.Strategy.Evidence.GroupBy(row => row.Kind)
                .Select(group => new { kind = group.Key, count = group.Count() })
        }, Protocol.Json);
        foreach (var recommendation in result["recommendations"]?.AsArray() ?? [])
            if (recommendation is JsonObject record)
            {
                // Baselines copy observations for local causal/completion checks. They are not another
                // current inventory or build to send to the model. The strategic read tool retains them.
                record.Remove("baseline");
                record.Remove("proofs");
                foreach (var key in new[]{"alternativeReasons","outcomeCriteria","sources","stateReason","planId",
                    "outcomeId","updatedAt","presentedAt","manualConfirmedAt"})
                    record.Remove(key);
            }
        return result;
    }

    public static JsonObject ChatStrategy(CharacterState state,long now)
    {
        var result = Strategy(state,now);
        foreach (var key in new[]{"recommendations","observationSources","opportunities","ranking","gameplayCandidates","historyCounts","geographicGroups"})
            result.Remove(key);
        return result;
    }

    public static object ChatObjectives(CharacterState state,long now) => new
    {
        state.Objectives.Revision,
        items = state.Objectives.Items.Where(o=>PlayerObjectives.InScope(o,state,now) && GameplayProgression.Applicable(state,o)
            && o.Status is not (ObjectiveStatus.Abandoned or ObjectiveStatus.Completed))
            .Select(o=>new {o.Id,o.Status,o.Definition.Title,o.Definition.Constraints,o.Definition.Mandatory,o.BlockingReason})
    };

    public static object Travel(CharacterState state,GameDataSnapshot? snapshot=null)
    {
        var travel = TravelNavigation.PlanningContext(state);
        var coverage = snapshot is null ? null : WorldProgress.Network(state, snapshot);
        return new { travel.MoneyCopper, travel.MoneyStatus, travel.MoneyObservedAt, travel.Hearthstone,
            flightObservationId = "travel/flights", fareObservationId = "travel/fares",
            flightDiscovery = new
            {
                catalogue = coverage?.Summary,
                learnedIds = travel.Flights.Where(flight=>flight.Undiscovered==false).Select(flight=>flight.Id).Order().ToArray(),
                confirmedUnlearnedIds = travel.Flights.Where(flight=>flight.Undiscovered==true).Select(flight=>flight.Id).Order().ToArray(),
                observationText = "flightAccess/",
                candidates = FlightCandidates(state,snapshot,coverage),
                policy = "Other nodes remain unknown, not unlearned. For original proof use observations by exact id flightAccess/<node id> only for relevant nodes. Avoid listing the full network. Review each candidate in flightPoints with a pickup step or concrete deferral. Candidates cover current/accepted journey areas, not every possible transit area; query public flights for further relevant areas and original locations/eligibility."
            },
            unquotedLearnedFlightEstimateCopper = FlightFareEstimate.Unquoted,
            policy = "Confirm both flight points are learned. Use observed fares first. The range is only a planning estimate per learned flight with no known fare. Keep actual fares unknown and do not claim confirmed affordability." };
    }

    private static object[] FlightCandidates(CharacterState state,GameDataSnapshot? snapshot,FlightCoverage? coverage)
    {
        if(snapshot is null || coverage is null)return [];
        var pins=ResearchMapPins.ForPlan(state,snapshot.CapturedAt);
        var maps=ProgressionItineraries.For(state).Actions
            .SelectMany(action=>ProgressionItineraries.DestinationPins(state,action.Number,pins)).Select(pin=>pin.MapId).ToHashSet();
        if(PlayerMapSnapshot.From(state).MapId is {} map)maps.Add(map);
        var result=new Dictionary<string,object>();
        var missing = coverage.Unlearned.Select(row => row.Id).ToHashSet();
        foreach (var reference in coverage.Eligible.Where(row => row.MapId is { } id && maps.Contains(id)))
        {
            if (coverage.Learned.Any(row => row.Id == reference.Id)) continue;
            result.TryAdd(reference.Id,new{reference.Id,reference.Name,reference.FlightMaster,reference.MapId,
                undiscovered=missing.Contains(reference.Id) ? true : (bool?)null});
        }
        return result.Values.Take(48).ToArray();
    }
}
