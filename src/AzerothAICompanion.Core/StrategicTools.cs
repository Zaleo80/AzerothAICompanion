using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>Immutable request view plus bounded proposals. No tool commits state or performs I/O.</summary>
public sealed class StrategicToolSession
{
    private readonly CharacterState captured;
    private readonly ContextUpdate request;
    private readonly long now;
    private int proposals;
    public List<GoalSuggestion> SetupSuggestions { get; } = [];
    internal List<GameplayInterest> SetupInterests { get; } = [];
    public List<StrategyProposal> ObjectiveProposals { get; } = [];
    public PreferenceProposal? PreferenceProposal { get; private set; }
    public StrategicResponse? Development { get; private set; }
    public PreferenceCommand? ExplicitSessionCommand { get; private set; }
    public StrategicToolSession(CharacterState state, ContextUpdate request, long now)
    {
        // The serialized copy prevents later imports or caller mutation changing this request's view.
        captured = JsonSerializer.Deserialize<CharacterState>(JsonSerializer.Serialize(state, Protocol.Json), Protocol.Json)!
            with { SharedStrategy = state.SharedStrategy is null ? null : JsonSerializer.Deserialize<PlayerStrategyProfile>(JsonSerializer.Serialize(state.SharedStrategy, Protocol.Json), Protocol.Json) };
        this.request = request with { CharacterSetup = request.CharacterSetup is not { } setup ? null : new(
            JsonSerializer.Deserialize<CharacterPreferences>(JsonSerializer.Serialize(setup.Draft, Protocol.Json), Protocol.Json)!) };
        this.now = now;
    }
    internal AdviceTravelLookup? BindTravel(JsonObject payload) => AdviceTravelLookup.Bind(captured, now, payload);

    public static JsonArray Definitions(CharacterSetupContext? setup = null)
    {
        var definitions = JsonNode.Parse("""
        [
        {"type":"function","name":"strategy_read","description":"Read a bounded strategic dataset from this request's immutable selected-character snapshot.","inputSchema":{"type":"object","properties":{"dataset":{"type":"string","enum":["preferences","objectives","development","resources","recommendations","outcomes","evidence","diagnostics"]},"offset":{"type":"integer","minimum":0,"maximum":512},"limit":{"type":"integer","minimum":1,"maximum":20}},"required":["dataset"],"additionalProperties":false}},
        {"type":"function","name":"strategy_propose_goals","description":"Stage up to eight distinct goal interpretations in the private onboarding draft. No persistence.","inputSchema":{"type":"object","properties":{"goals":{"type":"array","maxItems":8,"items":{"type":"object","properties":{"id":{"type":"string","maxLength":100},"title":{"type":"string","maxLength":200},"description":{"type":"string","maxLength":1000},"kind":{"type":"string","enum":["Goal","Objective","MandatoryObjective","Constraint","Session"]},"scope":{"type":"string","enum":["character"]},"sourceQuote":{"type":"string","maxLength":1000},"reason":{"type":"string","maxLength":1000},"complementary":{"type":"boolean"},"equivalentIds":{"type":"array","maxItems":128,"items":{"type":"string","maxLength":100}}},"required":["id","title","description","kind","scope","sourceQuote","reason","complementary"],"additionalProperties":false}}},"required":["goals"],"additionalProperties":false}},
        {"type":"function","name":"strategy_propose_objective","description":"Stage a reviewable objective edit or subordinate objective. No direct writes.","inputSchema":{"type":"object","properties":{"action":{"type":"string","enum":["Create","Edit","Block","Accept","Pause","Resume","Complete","Abandon"]},"objectiveId":{"type":"string","maxLength":100},"title":{"type":"string","maxLength":200},"description":{"type":"string","maxLength":2000},"parentId":{"type":"string","maxLength":100},"dependencies":{"type":"array","maxItems":32,"items":{"type":"string","maxLength":100}},"reason":{"type":"string","maxLength":1000}},"required":["action","objectiveId","title","description","parentId","dependencies","reason"],"additionalProperties":false}},
        {"type":"function","name":"strategy_propose_preferences","description":"Evaluate a bounded existing-goal balance proposal against current locks, scope and contextual evidence.","inputSchema":{"type":"object","properties":{"id":{"type":"string","maxLength":100},"profileVersion":{"type":"integer","minimum":0},"weights":{"type":"array","maxItems":64,"items":{"type":"object","properties":{"goalId":{"type":"string","maxLength":100},"weight":{"type":"integer","minimum":0,"maximum":10000}},"required":["goalId","weight"],"additionalProperties":false}},"reason":{"type":"string","maxLength":2000},"evidenceIds":{"type":"array","maxItems":64,"items":{"type":"string","maxLength":100}},"confidence":{"type":"number","minimum":0,"maximum":1}},"required":["id","profileVersion","weights","reason","evidenceIds","confidence"],"additionalProperties":false}}
        ]
        """)!.AsArray();
        var goals = definitions.OfType<JsonObject>().Single(tool => tool["name"]?.GetValue<string>() == "strategy_propose_goals")
            ["inputSchema"]!["properties"]!["goals"]!;
        goals["minItems"] = 1;
        var goalSchema = goals["items"]!;
        goalSchema["properties"]!["kind"]!["enum"] = JsonSerializer.SerializeToNode(GoalSuggestions.Kinds);
        goalSchema["properties"]!["kind"]!["description"] =
            "For a new dislike, prefer interests. For lower enjoyment outside its catalog use Avoidance with a short free-text title retaining the precise activity and conditions, timing Both, complementary false and a literal sourceQuote. Preserve existing avoidance titles. " +
            "Only use Constraint for explicit hard limits. Never infer avoidance from omission. Only use a whole domain title if the preference covers it entirely. Examples of whole domains: " +
            string.Join(", ", StrategicOpportunities.Domains);
        goalSchema["properties"]!["id"]!["minLength"] = 1;
        goalSchema["properties"]!["title"]!["minLength"] = 1;
        if (setup is not null)
        {
            var ids = GoalSuggestions.Current(setup.Draft.GoalPreferences).Select(item => item.Id).ToArray();
            var schema = goals.Parent!.Parent!.AsObject();
            schema["properties"]!["interests"] = GameplayInterests.Schema();
            schema["required"]!.AsArray().Add("interests");
            if (ids.Length == 0) goals["minItems"] = 0;
            goals["description"] = "Review all existing intentions. For interests alone with no goals use []. Never turn an interest into an invented ambition.";
            var claims = goalSchema["properties"]!["equivalentIds"]!;
            claims["maxItems"] = ids.Length;
            if (ids.Length > 0) claims["items"]!["enum"] = JsonSerializer.SerializeToNode(ids);
            claims["description"] = "Claim each existing goal once across all batches by intended outcome. Keep distinct ambitions, exclusions, scopes and locks separate. Use [] for a new goal.";
        }
        var preferences = definitions.OfType<JsonObject>().Single(tool => tool["name"]?.GetValue<string>() == "strategy_propose_preferences")
            ["inputSchema"]!["properties"]!;
        StrategicResponseFormat.ConstrainPreferences(preferences);
        goalSchema["properties"]!["timing"] = new JsonObject { ["type"] = "string",
            ["enum"] = JsonSerializer.SerializeToNode(GameplayProgression.Timings) };
        goalSchema["properties"]!["goalType"] = new JsonObject
        {
            ["anyOf"] = new JsonArray(new JsonObject { ["type"] = "string", ["enum"] = JsonSerializer.SerializeToNode(GoalTypes.Values) },
                new JsonObject { ["type"] = "null" }),
            ["description"] = GoalTypes.Guidance + " Classify each weighted goal by intended outcome. Keep existing types. Use the description to specify the finish condition, recurring behaviour or lasting direction without inventing a metric or cadence. Use null for non-goals."
        };
        goalSchema["required"]!.AsArray().Add("goalType");
        goalSchema["required"]!.AsArray().Add("equivalentIds");
        definitions.Add(new JsonObject { ["type"] = "function", ["name"] = "strategy_propose_development",
            ["description"] = "Stage bounded sourced milestone, future capability, gear-retention and resource-reservation proposals. No active-plan replacement or acceptance. Final citations and search are validated on successful completion.",
            ["inputSchema"] = DevelopmentSchema() });
        definitions.Add(JsonNode.Parse("""
            {"type":"function","name":"strategy_propose_session","description":"Stage temporary focus or mute from a literal explicit instruction in this Chat question. Never change lasting weights.","inputSchema":{"type":"object","properties":{"action":{"type":"string","enum":["Focus","ClearFocus","Mute"]},"goalId":{"type":"string","maxLength":100},"until":{"type":"integer","minimum":0},"sourceQuote":{"type":"string","maxLength":1000}},"required":["action","goalId","until","sourceQuote"],"additionalProperties":false}}
            """));
        return definitions;
    }

    private static JsonNode DevelopmentSchema()
    {
        var schema = StrategicResponseFormat.Schema();
        // Only advertise collections that this proposal can actually stage.
        var fields = schema["properties"]!.AsObject();
        foreach (var key in fields.Select(pair => pair.Key).ToList())
            if (key is not ("milestones" or "gear" or "reservations")) fields.Remove(key);
        schema["required"] = new JsonArray("milestones", "gear", "reservations");
        return schema;
    }

    public object Invoke(string tool, JsonObject args)
    {
        if (captured.CharacterId == ObservationEngine.GeneralChat) throw new ArgumentException("Select a character for strategic tools.");
        void Keys(params string[] allowed) { if (args.Any(pair => !allowed.Contains(pair.Key))) throw new ArgumentException("Unknown strategic argument."); }
        string Text(string key) => args[key]?.GetValue<string>() ?? throw new ArgumentException("Missing strategic argument.");
        if (request.CharacterSetup is not null && tool != "strategy_propose_goals")
            throw new ArgumentException("Only private goal suggestions are available during setup.");
        if (tool == "strategy_read")
        {
            Keys("dataset", "offset", "limit"); var offset = args["offset"]?.GetValue<int>() ?? 0; var limit = args["limit"]?.GetValue<int>() ?? 10;
            if (offset is < 0 or > 512 || limit is < 1 or > 20) throw new ArgumentException();
            object Rows<T>(IEnumerable<T> rows) => new { total = rows.Count(), offset, records = rows.Skip(offset).Take(limit).ToList() };
            return Text("dataset") switch
            {
                "preferences" => PreferencesView(offset, limit),
                "objectives" => Rows(captured.Objectives.Items), "development" => new { captured.Strategy.Development, milestones = Rows(captured.Strategy.Milestones) },
                "resources" => new { availability = StrategicResources.Capture(captured, now), reservations = Rows(captured.Strategy.Reservations), gear = Rows(captured.Strategy.Gear) },
                "recommendations" => Rows(captured.Strategy.Recommendations), "outcomes" => Rows(captured.Strategy.Outcomes),
                "evidence" => Rows(captured.Strategy.Evidence), "diagnostics" => new { captured.Strategy.Metrics, interventions = Rows(captured.Strategy.Interventions), captured.Strategy.Plan },
                _ => throw new ArgumentException("Unknown strategic dataset.")
            };
        }
        if (proposals >= 16) throw new ArgumentException("Strategic proposal limit reached.");
        if (tool == "strategy_propose_goals")
        {
            Keys("goals", "interests"); if (request.CharacterSetup is not { } setup || args["goals"] is not JsonArray rows || rows.Count > 8
                || rows.Any(row => row is not JsonObject)) throw new ArgumentException("Goal extraction requires a private setup draft.");
            var description = setup.Draft.Playstyle?.Describe() ?? "";
            var interests = args["interests"] is JsonArray items ? GameplayInterests.Parse(items, description)
                : args.ContainsKey("interests") ? throw new ArgumentException("Invalid interests.") : new List<GameplayInterest>();
            if (rows.Count == 0 && (interests.Count == 0 || GoalSuggestions.Current(setup.Draft.GoalPreferences).Count > 0))
                throw new ArgumentException("Review existing goals or provide explicit interests.");
            _ = GameplayInterests.Merge(setup.Draft.GoalPreferences, [.. SetupInterests, .. interests], description);
            var values = new List<GoalSuggestion>();
            foreach (var row in rows.OfType<JsonObject>())
            {
                string[] allowed = ["id", "title", "description", "kind", "scope", "sourceQuote", "reason", "complementary"];
                if (row.Count < allowed.Length || allowed.Any(key => !row.ContainsKey(key))
                    || row.Any(pair => !allowed.Contains(pair.Key) && pair.Key is not ("equivalentIds" or "timing" or "goalType"))
                    || !row.ContainsKey("equivalentIds")) throw new ArgumentException();
                var suggestion = row.Deserialize<GoalSuggestion>(Protocol.Json) ?? throw new ArgumentException();
                if (suggestion.Scope != "character") throw new ArgumentException("Onboarding goals belong to the selected character.");
                suggestion = suggestion with { Status = "Proposed", Origin = suggestion.Complementary ? "Suggested" : "ExplicitStatement" };
                GoalSuggestions.Validate([suggestion]);
                if (!suggestion.Complementary && (string.IsNullOrWhiteSpace(suggestion.SourceQuote)
                    || !(setup.Draft.Playstyle is { } profile && PlayerMemory.ProfileFields.Any(field => PlayerMemory.Field(profile, field).Contains(suggestion.SourceQuote, StringComparison.Ordinal))
                        || GoalSuggestions.Current(setup.Draft.GoalPreferences).Any(old => old.Origin is "Player" or "ExplicitStatement"
                            && new[] { old.SourceQuote, old.Description, old.Title }.Any(text => text.Contains(suggestion.SourceQuote, StringComparison.Ordinal))))))
                    throw new ArgumentException("An interpretation needs literal player wording.");
                values.Add(suggestion);
            }
            GoalSuggestions.Validate(values); GoalSuggestions.Validate(SetupSuggestions.Concat(values).ToList());
            GoalSuggestions.ValidateClaims(setup.Draft.GoalPreferences, SetupSuggestions.Concat(values).ToList(), complete: false);
            SetupSuggestions.AddRange(values); SetupInterests.AddRange(interests); proposals++;
            return new { staged = values.Count, interests = interests.Count, destination = "Private setup draft; nothing saved or selected" };
        }
        if (tool == "strategy_propose_development")
        {
            Keys("opportunities", "milestones", "reservations", "gear", "horizons", "proposals", "preferenceProposal");
            var proposal = args.DeepClone().AsObject();
            foreach (var key in new[] { "opportunities", "horizons", "proposals" })
                if (!proposal.ContainsKey(key)) proposal[key] = new JsonArray();
            if (!proposal.ContainsKey("preferenceProposal")) proposal["preferenceProposal"] = null;
            var value = StrategicResponseFormat.Read(proposal) ?? throw new ArgumentException();
            if (value.Opportunities.Count > 0 || value.PreferenceProposal is not null || value.Horizons.Count > 0 || value.Proposals.Count > 0)
                throw new ArgumentException("This tool accepts development milestones, gear and reservation proposals only; current plan and preference changes use their own contracts.");
            StrategicValidation.State(captured with { Strategy = captured.Strategy with { Milestones = value.Milestones,
                Reservations = value.Reservations, Gear = value.Gear } });
            Development = value; proposals++; return new { staged = true, requires = "Final source validation and player acceptance of milestones/reservations" };
        }
        if (tool == "strategy_propose_session")
        {
            Keys("action", "goalId", "until", "sourceQuote"); var quote = Text("sourceQuote");
            if (request.Purpose != RequestPurpose.Chat || string.IsNullOrWhiteSpace(quote) || request.Question?.Contains(quote, StringComparison.Ordinal) != true) throw new ArgumentException("Session changes need a literal current player instruction.");
            var command = new PreferenceCommand(Text("action"), Text("goalId"), Until: args["until"]!.GetValue<long>());
            if (command.Action is not ("Focus" or "ClearFocus" or "Mute")) throw new ArgumentException();
            _ = GoalPreferences.Apply(GoalPreferences.Effective(captured), command, captured.SessionId, now);
            ExplicitSessionCommand = command; proposals++; return new { staged = true, requires = "Successful completion against unchanged scope" };
        }
        if (tool == "strategy_propose_objective")
        {
            Keys("action", "objectiveId", "title", "description", "parentId", "dependencies", "reason");
            var action = Text("action"); var id = Text("objectiveId"); var old = captured.Objectives.Items.FirstOrDefault(value => value.Id == id);
            var dependencies = args["dependencies"]?.Deserialize<List<string>>(Protocol.Json) ?? throw new ArgumentException();
            var definition = (old?.Definition ?? new(Text("title"))) with { Title = Text("title"), Description = Text("description"), ParentId = Text("parentId"), Dependencies = dependencies };
            if (action == "Create" && !captured.Objectives.Items.Any(value => value.Id == definition.ParentId)) throw new ArgumentException("New work needs a chosen parent objective.");
            var command = new ObjectiveCommand(action, id, action is "Create" or "Edit" ? definition : null, Text("reason"));
            _ = PlayerObjectives.Apply(captured, command, now); // Validate against the immutable view, discard the candidate.
            ObjectiveProposals.Add(new("proposal:" + Guid.NewGuid().ToString("N"), "ObjectiveEdit", definition.Title,
                JsonSerializer.Serialize(command, Protocol.Json), definition.ParentId, "", Text("reason"), now)); proposals++;
            return new { staged = true, requires = "Player review and acceptance; no objective was changed" };
        }
        if (tool == "strategy_propose_preferences")
        {
            Keys("id", "profileVersion", "weights", "reason", "evidenceIds", "confidence");
            var weights = (args["weights"] as JsonArray ?? throw new ArgumentException()).ToDictionary(row => row!["goalId"]!.GetValue<string>(), row => row!["weight"]!.GetValue<int>(), StringComparer.Ordinal);
            var proposal = new PreferenceProposal(Text("id"), args["profileVersion"]!.GetValue<long>(), weights, Text("reason"),
                args["evidenceIds"]!.Deserialize<List<string>>(Protocol.Json)!, args["confidence"]!.GetValue<double>(), now);
            _ = GoalPreferences.Propose(GoalPreferences.Effective(captured), proposal, captured.Strategy.Evidence, now);
            PreferenceProposal = proposal; proposals++; return new { staged = true, requires = "Selected adaptation mode and host validation at successful request completion" };
        }
        throw new ArgumentException("Unknown strategic tool.");
    }

    private object PreferencesView(int offset, int limit)
    {
        var profile = GoalPreferences.Effective(captured);
        return new { profile.Version, profile.Scope, profile.Companion, profile.Adaptation, profile.HardConstraints,
            PreferToAvoid = ActivityPreferences.Resolve(captured, now),
            GameplayInterests = AzerothAICompanion.Core.GameplayInterests.Context(captured, now, offset, limit),
            totalGoals = profile.Goals.Count, goals = profile.Goals.Skip(offset).Take(limit).ToList() };
    }
}

