using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record NavigationNode(string Id, string Name, int MapId, double X, double Y, string SourceUrl, string AccessToken = "")
{
    [System.Text.Json.Serialization.JsonIgnore] public int? OriginMapId {get;init;}
    // Alternative entrances satisfy one ordered objective. The label stays
    // on the actual entrance, so leaving by another one requires a real path.
    [System.Text.Json.Serialization.JsonIgnore] internal string? ObjectiveStop {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public string? ServiceName {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public string? ServiceSourceUrl {get;init;}
    public MapPoint Position => new(X, Y);
    public bool Valid => Id is { Length: > 0 and <= 100 } && Name is { Length: > 0 and <= 300 } && MapId > 0 && Position.Valid;
}
public sealed record NavigationEdge(string Id, string From, string To, string Mode, double Seconds, long CostCopper,
    string Faction, List<string> Requirements, List<MapPoint> ShapePoints, string SourceUrl, string Notes,
    bool Bidirectional = false, bool TimeEstimated = true, string GeometryKind = "Unknown",string BindName="")
{
    [System.Text.Json.Serialization.JsonIgnore] internal double? DepartureHeight {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] internal double? ArrivalHeight {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] internal bool RequiresTransportArrival {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] internal string? ApproachTo {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] internal bool MissingStart {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public bool LocalJoin {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public bool IncludesSwimming {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public double BoardingWaitSeconds {get;init;}
    public bool HasGroundGeometry => Mode is "Walk" or "Mount" && GeometryKind is "Road" or "Trail" or "Access";
    [System.Text.Json.Serialization.JsonIgnore] public long NotBefore {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public bool FromAnywhere {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public string CooldownResource {get;init;}="";
}
public sealed record NavigationStop(int AdviceStep, string NodeId, int QuestId = 0, string QuestPhase = "Objective", string Completion = "Manual");
public sealed record NavigationOpportunity(string NodeId, string Category, int RequiredSkillId, int GatheringRequiredSkill,
    int GatheringNoSkillUpAt, string Reason, int QuestId=0, string QuestPhase="Objective");
public sealed record NavigationNetwork(string ClientKey, long ResearchedAt, long ExpiresAt, List<NavigationNode> Nodes,
    List<NavigationEdge> Edges, List<NavigationStop> Stops, List<Citation> Sources, long ReservedCopper = 0, string AdviceFingerprint = "",
    string GoalFingerprint = "", List<NavigationOpportunity>? Opportunities = null,int MaximumDetourSeconds=0, long UpdatedAt=0,
    List<int>? NonTravelAdviceSteps = null)
{
    // Only the in-process terrain solver can opt into native geometry bounds. Provider JSON cannot.
    [System.Text.Json.Serialization.JsonIgnore] public bool NativeRoutes { get; init; }
    // Assigned locally from the captured character, outside the provider schema.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int RequestedStepCount { get; init; }
    public string ItineraryFingerprint {get;init;}="";
}
internal sealed record FlightFareEstimate(long MinimumCopper, long MaximumCopper)
{
    internal static readonly FlightFareEstimate Unquoted = new(100, 500);

    internal static FlightFareEstimate? ForLegs(IEnumerable<NavigationLeg> legs)
    {
        long minimum = 0, maximum = 0;
        var estimated = false;
        foreach (var leg in legs)
        {
            var fare = leg.Edge.CostCopper;
            if (fare >= 0)
            {
                if (fare > long.MaxValue - maximum) return null;
                minimum += fare;
                maximum += fare;
            }
            else if (leg.EstimatedFare is { } range)
            {
                if (range.MaximumCopper > long.MaxValue - maximum) return null;
                minimum += range.MinimumCopper;
                maximum += range.MaximumCopper;
                estimated = true;
            }
            else return null;
        }
        return estimated ? new(minimum, maximum) : null;
    }

    public override string ToString() => $"{Money(MinimumCopper)}–{Money(MaximumCopper)}";

    private static string Money(long copper) => string.Join(" ", new[]
    {
        copper >= 10000 ? $"{copper / 10000}g" : "",
        copper % 10000 >= 100 ? $"{copper / 100 % 100}s" : "",
        copper % 100 > 0 ? $"{copper % 100}c" : ""
    }.Where(part => part.Length > 0));
}

public sealed record NavigationLeg(NavigationEdge Edge, NavigationNode From, NavigationNode To, int AdviceStep,double WaitSeconds=0)
{
    [System.Text.Json.Serialization.JsonIgnore] internal FlightFareEstimate? EstimatedFare { get; init; }
}
public sealed record NavigationRoute(List<NavigationLeg> Legs, double Seconds, long CostCopper, int CompletedStops,
    int RequestedStops, string Status, bool Conditional = false, double JoinDistance = 0)
{
    public bool HasUnknownFare => CostCopper < 0 || Legs.Any(leg => leg.Edge.CostCopper < 0);
    public long KnownCostCopper => HasUnknownFare ? Legs.Sum(leg => Math.Max(0, leg.Edge.CostCopper)) : CostCopper;
    [System.Text.Json.Serialization.JsonIgnore] internal FlightFareEstimate? EstimatedFare => FlightFareEstimate.ForLegs(Legs);

    internal string? EstimatedFareText(long? budgetCopper) => EstimatedFare is not { } estimate ? null
        : $"Estimated travel cost {estimate}."
            + (budgetCopper < estimate.MinimumCopper ? " The estimate exceeds the available budget."
                : budgetCopper < estimate.MaximumCopper ? " The upper estimate exceeds the available budget." : "");

    public static NavigationRoute Empty(string status, int requested = 0) => new([], 0, 0, 0, requested, status);
}

/// <summary>Validates public route data. Research can extend any map; no quest/location dispatch exists.</summary>
public static class NavigationNetworks
{
    internal const string ObservedQuestMapSource = "game:quest-map";
    public static readonly string[] Modes = ["Walk", "Mount", "Flight", "Boat", "Zeppelin", "Tram", "Portal", "Hearthstone", "Transition"];
    public static readonly string[] Phases = ["Objective", "TurnIn", "Pickup"];
    public static readonly string[] Completions = ["Manual", "Arrival", "LearnFlight"];
    public static readonly string[] Factions = ["Any", "Neutral", "Alliance", "Horde"];
    public static readonly string[] GeometryKinds = ["Unknown", "None", "Road", "Trail", "Access"];
    public static readonly string[] OpportunityCategories = ["Mining", "Herbalism", "Trainer", "Vendor", "Mailbox", "Inn", "Quest"];
    public static bool Valid(NavigationNetwork? network) => Valid(network, false);
    internal static bool Valid(NavigationNetwork? network, bool projectedStart)
    {
        if (network is null || network.RequestedStepCount is < 0 or > RequestedSteps.Maximum) return false;
        var maximum = MainAdvice.Capacity + network.RequestedStepCount;
        if (string.IsNullOrWhiteSpace(network.ClientKey) || network.ClientKey.Length > 150
            ||network.ItineraryFingerprint is null||network.ItineraryFingerprint.Length!=0&&(network.ItineraryFingerprint.Length!=64||!network.ItineraryFingerprint.All(char.IsAsciiHexDigit))
            || network.Nodes is null || network.Edges is null || network.Stops is null || network.Sources is null
            || network.Nodes.Count == 0 || network.Nodes.Count > (network.NativeRoutes ? 2048 : projectedStart ? 513 : 512)
            || network.Edges.Count > (network.NativeRoutes ? 16384 : projectedStart ? 4098 : 2048) || network.Stops.Count > 30
            || network.MaximumDetourSeconds is <0 or >300
            || network.NonTravelAdviceSteps?.Count > maximum
            || (network.NonTravelAdviceSteps ?? []).Any(step => step < 1 || step > maximum)
            || (network.NonTravelAdviceSteps ?? []).Distinct().Count() != (network.NonTravelAdviceSteps?.Count ?? 0)
            || network.ReservedCopper < 0 || network.ResearchedAt <= 0 || network.ExpiresAt <= network.ResearchedAt) return false;
        var sources = network.Sources.Where(s => s is not null && Uri.TryCreate(s.Url, UriKind.Absolute, out var uri)
            && uri.Scheme is "https" or "http" && !GameProduct.ConflictingSource(uri, GameProduct.RetailKey(network.ClientKey))).Select(s => s.Url).ToHashSet(StringComparer.Ordinal);
        if(network.NativeRoutes)sources.Add(ObservedQuestMapSource);
        if (network.Nodes.Any(n => n is null || !n.Valid || n.MapId >= 1_000_000_000 || n.OriginMapId >= 1_000_000_000
            || n.AccessToken is null || n.AccessToken.Length > 100 || !sources.Contains(n.SourceUrl))
            || network.Nodes.Select(n => n.Id).Distinct().Count() != network.Nodes.Count) return false;
        var nodes = network.Nodes.ToDictionary(n => n.Id);
        foreach (var edge in network.Edges)
        {
            if (edge is null || string.IsNullOrWhiteSpace(edge.Id) || edge.Id.Length > 100 || edge.Notes?.Length > 2000
                || string.IsNullOrWhiteSpace(edge.From) || string.IsNullOrWhiteSpace(edge.To)
                || !nodes.TryGetValue(edge.From, out var from) || !nodes.TryGetValue(edge.To, out var to)
                || (!Modes.Contains(edge.Mode) && !(network.NativeRoutes && edge.Mode=="PersonalFlight"
                    && edge.From=="local:position" && edge is {CostCopper:0,Bidirectional:false}
                    && edge.Requirements is [string capability] && capability.StartsWith("personal-flight:",StringComparison.Ordinal)))
                || !double.IsFinite(edge.Seconds) || edge.Seconds <= 0 || edge.Seconds > 86400
                || edge.CostCopper < -1 || edge.Requirements is null || edge.Requirements.Count > 16
                || edge.Requirements.Any(r => string.IsNullOrWhiteSpace(r) || r.Length > 100)
                || edge.ShapePoints is null || edge.ShapePoints.Count > (network.NativeRoutes ? 32768 : 128) || edge.ShapePoints.Any(p => p is null || !p.Valid)
                || !sources.Contains(edge.SourceUrl) || !Factions.Contains(edge.Faction)
                || edge.BindName is null || edge.BindName.Length>300 || edge.NotBefore<0
                || !double.IsFinite(edge.BoardingWaitSeconds) || edge.BoardingWaitSeconds is <0 or >3600
                || edge.FromAnywhere && edge.Mode is not ("Hearthstone" or "Portal")
                || !GeometryKinds.Contains(edge.GeometryKind)) return false;
            if (edge.Mode is "Walk" or "Mount")
            {
                // Roads must include their real endpoints; never fabricate a connector across unknown terrain.
                if (from.MapId != to.MapId || edge.CostCopper != 0 || edge.ShapePoints.Count < 2
                    || Distance(edge.ShapePoints[0], from.Position) > .0001 || Distance(edge.ShapePoints[^1], to.Position) > .0001) return false;
            }
            else if (edge.ShapePoints.Count != 0) return false; // A transport crossing is not a walkable map line.
            if (edge.Mode is "Flight" or "Portal" or "Hearthstone" or "Mount" && edge.Requirements.Count == 0) return false;
            if (edge.Mode == "Flight" && edge.Requirements.Where(r => r.StartsWith("flight:", StringComparison.Ordinal)).Distinct().Count() < 2) return false;
            if (edge.Mode=="Hearthstone" || edge.Mode=="Portal" && !edge.Requirements.Any(r=>r.StartsWith("portal:",StringComparison.Ordinal)))
            {
                // Older observations use ready:<id>. They still have to match the
                // actual ability, and the solver requires the recorded token verbatim.
                bool Ready(string ability)
                {
                    if (!ability.StartsWith("spell:",StringComparison.Ordinal) && !ability.StartsWith("item:",StringComparison.Ordinal))
                        return false;
                    var id=ability[(ability.IndexOf(':')+1)..];
                    return edge.Requirements.Contains("ready:"+ability) || edge.CooldownResource=="ready:"+ability
                        || int.TryParse(id,out var number) && number>0 && edge.Requirements.Contains("ready:"+id);
                }
                if (!edge.Requirements.Any(Ready)) return false;
            }
        }
        if (network.Opportunities?.Count > 64 || (network.Opportunities ?? []).Any(o => o is null || string.IsNullOrWhiteSpace(o.NodeId) || !nodes.ContainsKey(o.NodeId)
            || !OpportunityCategories.Contains(o.Category)
            || o.QuestId < 0 || o.Category == "Quest" && o.QuestId == 0 || o.Category != "Quest" && o.QuestId != 0
            || !Phases.Contains(o.QuestPhase)
            || string.IsNullOrWhiteSpace(o.Reason) || o.Reason.Length > 500 || o.RequiredSkillId < 0 || o.GatheringRequiredSkill < 0 || o.GatheringNoSkillUpAt < 0)) return false;
        return network.Edges.Select(e => e.Id).Distinct().Count() == network.Edges.Count
            && network.Stops.All(s => s is not null && s.AdviceStep >= 1 && s.AdviceStep <= maximum && !string.IsNullOrWhiteSpace(s.NodeId) && nodes.ContainsKey(s.NodeId)
                && s.QuestId >= 0 && Phases.Contains(s.QuestPhase) && Completions.Contains(s.Completion));
    }

    public static NavigationNetwork? Read(JsonNode? answer, List<Citation> sources, bool researched, CharacterState state, long now, bool navigationOnly = false,
        bool reuseCachedGraph = false)
    {
        if (!state.NavigationOptions.Enabled || answer?["navigationNetwork"] is not JsonObject data || SqliteKnowledgeStore.ClientKey(state) is not { } key) return null;
        if (!reuseCachedGraph && (!researched || sources.Count == 0)) return null;
        try
        {
            var cached = NavigationReferences.PlanningContext(state, now);
            var suppliedNodes = data["nodes"]?.Deserialize<List<NavigationNode>>(Protocol.Json) ?? [];
            var suppliedEdges = data["edges"]?.Deserialize<List<NavigationEdge>>(Protocol.Json) ?? [];
            var stops = data["stops"]?.Deserialize<List<NavigationStop>>(Protocol.Json) ?? [];
            var nonTravel = data["nonTravelAdviceSteps"]?.Deserialize<List<int>>(Protocol.Json);
            if (suppliedNodes.Count > 512 || suppliedEdges.Count > 2048 || stops.Count > 30) return null;
            if ((nonTravel ?? []).Any(step => (!researched || sources.Count == 0)
                && (cached?.AdviceFingerprint != Fingerprint(RequestedSteps.Text(state)) || cached.NonTravelAdviceSteps?.Contains(step) != true))) return null;
            bool SameEdge(NavigationEdge edge) => cached?.Edges.Any(old =>
                JsonSerializer.Serialize(old, Protocol.Json) == JsonSerializer.Serialize(edge, Protocol.Json)) == true;
            // A delta can reference existing endpoints without asking the model to transcribe
            // their public coordinates and every road bend again.
            var referenced = stops.Select(stop => stop.NodeId).Concat(suppliedEdges.SelectMany(edge => new[] { edge.From, edge.To })).ToHashSet();
            var nodes = suppliedNodes.Concat((reuseCachedGraph ? cached?.Nodes ?? [] : []).Where(node => referenced.Contains(node.Id)
                && !suppliedNodes.Any(supplied => supplied.Id == node.Id))).ToList();
            var cited = (researched ? sources : []).Select(source => source.Url).ToHashSet(StringComparer.Ordinal);
            var reusedNodes = nodes.Where(node => !researched || !cited.Contains(node.SourceUrl)).ToList();
            var reusedEdges = suppliedEdges.Where(edge => !researched || !cited.Contains(edge.SourceUrl)).ToList();
            // Navigation can supplement the original advice before a routing graph exists.
            // A pin proves only the identical manual stop, never an access token or an edge.
            var pins = new List<ResearchKnowledge>();
            var missing = reusedNodes.Where(node => cached?.Nodes.Contains(node) != true).ToList();
            if (missing.Count > 0)
            {
                if (!navigationOnly || !reuseCachedGraph || !researched || sources.Count == 0) return null;
                var verified = ResearchMapPins.VerifiedEntries(state, now);
                var plan = ResearchMapPins.ForPlan(state, now).Where(p => p.Valid && p.NextStep && p.Geometry is "Point" or "Area").ToList();
                var actions = ProgressionItineraries.For(state).Actions.Where(a => a.RequiresDestination)
                    .Take(MainAdvice.DisplayLimit(state)).ToDictionary(a => a.Number,
                        a => MainAdvice.DestinationPins(state, a.Number, a.Text, plan));
                foreach (var node in missing)
                {
                    var uses = stops.Where(s => s.NodeId == node.Id).ToList();
                    if (node.AccessToken != "" || uses.Count == 0 || cached?.Nodes.Any(n => n.Id == node.Id) == true
                        || verified.Where(e => e.Location.Id == node.Id).Take(2).ToArray() is not [var entry]) return null;
                    var pin = entry.Location;
                    // An objective area supplies a manual target, never a service
                    // endpoint. The original boundary remains on the advice pin.
                    if (pin.Geometry=="Area" && (pin is not {QuestId:>0,QuestPhase:"Objective"}
                        || suppliedEdges.Any(e=>e.From==node.Id || e.To==node.Id))) return null;
                    if (pin.Name != node.Name || pin.MapId != node.MapId || pin.X != node.X || pin.Y != node.Y
                        || pin.SourceUrl != node.SourceUrl || pin.Geometry is not ("Point" or "Area")
                        || uses.Any(s => s.Completion != "Manual" || s.QuestId != (pin.QuestId ?? 0)
                            || s.QuestPhase != pin.QuestPhase || !actions.TryGetValue(s.AdviceStep, out var selected)
                            || !selected.Any(p => p.Id == node.Id))) return null;
                    pins.Add(entry);
                }
            }
            if (reusedEdges.Any(edge => !SameEdge(edge)
                    || !new[] { edge.From, edge.To }.All(id => nodes.FirstOrDefault(node => node.Id == id) is { } node && cached!.Nodes.Contains(node)))) return null;
            if (!researched && (cached is null || nodes.Count == 0)) return null;
            var reusedUrls = reusedNodes.Select(node => node.SourceUrl).Concat(reusedEdges.Select(edge => edge.SourceUrl)).ToHashSet();
            var citations = (researched ? sources : []).Concat((cached?.Sources ?? []).Where(source => reusedUrls.Contains(source.Url)))
                .Concat(pins.Select(p => new Citation(p.Location.Source, p.Location.SourceUrl!)))
                .DistinctBy(source => source.Url).ToList();
            var result = new NavigationNetwork(key, now, now + 7 * 86400,
                nodes, suppliedEdges, stops, citations,
                data["reservedCopper"]?.GetValue<long>() ?? 0,
                Fingerprint(navigationOnly || string.IsNullOrWhiteSpace(answer?["nextSteps"]?.ToString()) ? RequestedSteps.Text(state) : answer!["nextSteps"]!.ToString()), Goals(state),
                data["opportunities"]?.Deserialize<List<NavigationOpportunity>>(Protocol.Json) ?? [],data["maximumDetourSeconds"]?.GetValue<int>() ?? 0,
                NonTravelAdviceSteps: nonTravel) { RequestedStepCount = navigationOnly ? state.RequestedSteps.Count : 0 };
            if (reusedUrls.Count > 0 && cached is not null)
            {
                result = result with
                {
                    ResearchedAt = Math.Min(now, cached.ResearchedAt), ExpiresAt = Math.Min(result.ExpiresAt, cached.ExpiresAt), UpdatedAt = now
                };
            }
            if (pins.Count > 0)
                result = result with { ResearchedAt = Math.Min(result.ResearchedAt, pins.Min(p => p.ResearchedAt)),
                    ExpiresAt = Math.Min(result.ExpiresAt, pins.Min(p => p.ExpiresAt)), UpdatedAt = now };
            return Valid(result) ? reuseCachedGraph ? NavigationNetworkUpdates.Apply(cached, result, now) : result : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or FormatException or NullReferenceException or ArgumentException) { return null; }
    }

    public static double Distance(MapPoint a, MapPoint b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow((a.Y - b.Y) * 2 / 3, 2));
    public static string Fingerprint(string advice) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(advice.Trim())));
    public static string Goals(CharacterState state) => Fingerprint(JsonSerializer.Serialize(new {state.Preferences, state.PlayerNotes}, Protocol.Json));

    public static JsonObject Schema()
    {
        JsonObject Field(string type) => new() { ["type"] = type };
        JsonObject Coordinate() => new() { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1 };
        JsonObject Choice(string[] values) => new() { ["type"] = "string", ["enum"] = new JsonArray(values.Select(value=>(JsonNode?)JsonValue.Create(value)).ToArray()) };
        JsonObject Object(params (string Name, JsonObject Value)[] fields) => new()
        {
            ["type"] = "object", ["additionalProperties"] = false,
            ["properties"] = new JsonObject(fields.Select(f => KeyValuePair.Create<string, JsonNode?>(f.Name, f.Value))),
            ["required"] = new JsonArray(fields.Select(f => (JsonNode?)JsonValue.Create(f.Name)).ToArray())
        };
        JsonObject Array(JsonObject item) => new() { ["type"] = "array", ["items"] = item };
        return Object(("nodes", Array(Object(("id", Field("string")), ("name", Field("string")), ("mapId", Field("integer")),
                ("x", Coordinate()), ("y", Coordinate()), ("sourceUrl", Field("string")), ("accessToken", Field("string"))))),
            ("edges", Array(Object(("id", Field("string")), ("from", Field("string")), ("to", Field("string")), ("mode", Choice(Modes)),
                ("seconds", Field("number")), ("costCopper", Field("integer")), ("faction", Choice(Factions)),
                ("requirements", Array(Field("string"))), ("shapePoints", Array(Object(("x", Coordinate()), ("y", Coordinate())))),
                ("sourceUrl", Field("string")), ("notes", Field("string")), ("bidirectional", Field("boolean")), ("timeEstimated", Field("boolean")), ("geometryKind", Choice(GeometryKinds)),("bindName",Field("string"))))),
            ("stops", Array(Object(("adviceStep", Field("integer")), ("nodeId", Field("string")), ("questId", Field("integer")), ("questPhase", Choice(Phases)), ("completion", Choice(Completions))))),
            ("reservedCopper", Field("integer")),("maximumDetourSeconds",Field("integer")),
            ("nonTravelAdviceSteps", Array(Field("integer"))),
            ("opportunities", Array(Object(("nodeId", Field("string")), ("category", Choice(OpportunityCategories)),
                ("requiredSkillId", Field("integer")), ("gatheringRequiredSkill", Field("integer")),
                ("gatheringNoSkillUpAt", Field("integer")), ("reason", Field("string")), ("questId", Field("integer")), ("questPhase", Choice(Phases))))));
    }
}

/// <summary>Time-minimal routing with a cumulative budget for known fares; unknown flight fares remain explicit.</summary>
public static class NavigationSolver
{
    private sealed record Label(string Node, int Stop, double Seconds, long Cost, ulong Consumed, Label? Previous, NavigationEdge? Edge)
    {
        public bool MissingStart {get;} = Previous?.MissingStart==true || Edge?.MissingStart==true;
        public (bool,double,long) Priority => (MissingStart,Seconds,Cost);
        public bool Dominates(Label other)=> (!MissingStart || other.MissingStart) && Cost<=other.Cost && Seconds<=other.Seconds;
    }
    public static NavigationRoute Find(NavigationNetwork network, string start, IReadOnlyList<string> stops,
        long? budgetCopper, string faction, IReadOnlySet<string> access, bool conditional = false,long now=0)
    {
        if (!NavigationNetworks.Valid(network, start == "local:position") || !network.Nodes.Any(n => n.Id == start) || stops.Count is 0 or > 30
            || stops.Any(id => !network.Nodes.Any(n => n.Id == id))) return NavigationRoute.Empty("Route endpoints are unavailable.", stops.Count);
        var nodes = network.Nodes.ToDictionary(n => n.Id);
        var supported = network.Edges.SelectMany(e => e.Bidirectional
            ? new[] { e, e with { Id = e.Id + ":reverse", From = e.To, To = e.From, ShapePoints = e.ShapePoints.AsEnumerable().Reverse().ToList(), Bidirectional = false } }
            : [e]).Where(e => e.Mode is not ("Walk" or "Mount") || e.HasGroundGeometry)
            .Where(e => e.Faction is "Any" or "Neutral" || e.Faction == faction).ToList();
        bool PriceEligible(NavigationEdge edge) => edge.CostCopper < 0 ? edge.Mode == "Flight"
            : edge.CostCopper == 0 || budgetCopper is >= 0;
        bool EndpointLearned(NavigationNode node)
        {
            var token = node.AccessToken.StartsWith("flight:", StringComparison.Ordinal) ? node.AccessToken : node.Id;
            // Some sourced graphs store both endpoint tokens only as edge requirements.
            return !token.StartsWith("flight:", StringComparison.Ordinal) || access.Contains(token);
        }
        bool AccessConfirmed(NavigationEdge edge) => edge.Requirements.All(access.Contains) &&
            (edge.Mode != "Flight" || EndpointLearned(nodes[edge.From]) && EndpointLearned(nodes[edge.To]));
        var usable = supported
            .Where(PriceEligible)
            .Where(e => conditional || AccessConfirmed(e)).ToList();
        var edges=usable.Where(e=>!e.FromAnywhere).GroupBy(e=>e.From).ToDictionary(g=>g.Key,g=>g.ToList());
        var anywhere=usable.Where(e=>e.FromAnywhere).ToList();
        var budget = budgetCopper is { } amount ? Math.Max(0, amount) : 0;
        var readiness = network.Edges.SelectMany(e => e.Requirements.Concat(e.CooldownResource.Length>0?[e.CooldownResource]:[]))
            .Where(r => r.StartsWith("ready:", StringComparison.Ordinal)).Distinct().Order().ToList();
        if (readiness.Count > 64) return NavigationRoute.Empty("Too many cooldown-dependent options for one journey.", stops.Count);
        var resourceBits = readiness.Select((token, index) => (token, bit: 1UL << index)).ToDictionary(p => p.token, p => p.bit);
        // Walking past a station cannot unlock an approach reserved for passengers.
        var landings=usable.Where(e=>e.RequiresTransportArrival).Select(e=>e.From).ToHashSet();
        bool Landed(Label label) => landings.Contains(label.Node)
            && label.Edge is { LocalJoin:false, Mode:not ("Walk" or "Mount") };
        // Preserve arrival level when a station has several unrelated floors.
        var frontier = new Dictionary<(string, int, ulong, bool, double?), List<Label>>();
        // A shorter estimate that omits an initial gap must never beat an
        // end-to-end route. Keep its label for otherwise unreachable stops.
        var queue = new PriorityQueue<Label, (bool, double, long)>();
        string Identity(string id)=>network.NativeRoutes && nodes.TryGetValue(id,out var node) ? node.ObjectiveStop??id : id;
        int Advance(string node, int stop) { while (stop < stops.Count && stops[stop] == Identity(node)) stop++; return stop; }
        var initial = new Label(start, Advance(start, 0), 0, 0, 0, null, null);
        frontier[(initial.Node, initial.Stop, initial.Consumed, false, null)] = [initial]; queue.Enqueue(initial, initial.Priority);
        var best = initial;
        Label? approach = null;
        var expansions = 0;
        while (queue.TryDequeue(out var current, out _))
        {
            if (++expansions > 100000) return NavigationRoute.Empty("Route complexity exceeds the local planning limit.", stops.Count);
            if (!frontier[(current.Node, current.Stop, current.Consumed, Landed(current), current.Edge?.ArrivalHeight)].Contains(current)) continue;
            if (current.Stop > best.Stop || current.Stop == best.Stop && current.Priority.CompareTo(best.Priority)<0) best = current;
            if (current.Stop == stops.Count) { best = current; break; }
            edges.TryGetValue(current.Node, out var outgoing);
            foreach (var edge in (outgoing ?? []).Concat(anywhere.Select(e=>e with{From=current.Node})))
            {
                if (edge.RequiresTransportArrival && !Landed(current)) continue;
                // Only an explicit stop may separate independently drawn floor approaches.
                // A station must never act as an implicit elevator on a through walk.
                if (current.Edge?.ArrivalHeight is {} arrival && edge.DepartureHeight is {} departure
                    && Math.Abs(arrival-departure)>2.5 && current.Previous?.Stop==current.Stop) continue;
                // This is the known subtotal, not an estimate of an unobserved flight fare.
                // Never let the -1 sentinel reduce a later leg's budget or label the flight free.
                var knownFare = Math.Max(0, edge.CostCopper);
                if (knownFare > budget - current.Cost) continue;
                var consumed = edge.Requirements.Where(resourceBits.ContainsKey).Aggregate(0UL, (mask, token) => mask | resourceBits[token]);
                if(edge.CooldownResource.Length>0) consumed |= resourceBits[edge.CooldownResource];
                if ((current.Consumed & consumed) != 0) continue;
                var wait=Math.Max(0,edge.NotBefore-now-current.Seconds)+edge.BoardingWaitSeconds;
                var next = new Label(edge.To, Advance(edge.To, current.Stop), current.Seconds + wait + edge.Seconds,
                    current.Cost + knownFare, current.Consumed | consumed, current, edge);
                // An approach ends on the last known surface. Keep it only as a
                // fallback for the next stop, never as arrival or a transfer.
                if (edge.ApproachTo is { } target)
                {
                    if (Identity(target) == stops[current.Stop] && (approach is null || current.Stop > approach.Stop
                        || current.Stop == approach.Stop && next.Priority.CompareTo(approach.Priority) < 0))
                        approach = next with { Stop = current.Stop };
                    continue;
                }
                var key = (next.Node, next.Stop, next.Consumed, Landed(next), edge.ArrivalHeight);
                if (!frontier.TryGetValue(key, out var labels)) frontier[key] = labels = [];
                if (labels.Any(l => l.Dominates(next))) continue;
                labels.RemoveAll(next.Dominates);
                labels.Add(next); queue.Enqueue(next, next.Priority);
            }
        }
        if (approach is not null && approach.Stop == best.Stop) best = approach;
        var legs = new List<NavigationLeg>();
        for (var label = best; label.Previous is { } previous && label.Edge is { } edge; label = previous)
        {
            var from = nodes[edge.From]; var to = nodes[edge.To];
            legs.Add(new(edge, from, to, Math.Min(previous.Stop + 1, stops.Count),
                Math.Max(0, edge.NotBefore - now - previous.Seconds) + edge.BoardingWaitSeconds)
            {
                EstimatedFare = edge is { Mode: "Flight", CostCopper: < 0 } && AccessConfirmed(edge)
                    ? FlightFareEstimate.Unquoted : null
            });
        }
        legs.Reverse();
        string Failure()
        {
            var target = stops[best.Stop];
            bool Reaches(IEnumerable<NavigationEdge> candidates)
            {
                var list = candidates.ToList(); var seen = new HashSet<string> { best.Node };
                var pending = new Queue<string>(seen);
                while (pending.TryDequeue(out var node))
                    foreach (var edge in list.Where(edge => edge.From == node || edge.FromAnywhere))
                        if (edge.ApproachTo==null && seen.Add(edge.To)) pending.Enqueue(edge.To);
                return seen.Any(id=>Identity(id)==target);
            }
            if (!Reaches(supported)) return "Sourced road or transport coverage is missing for the next destination; this is not an affordability finding.";
            var confirmed = supported.Where(edge => conditional || AccessConfirmed(edge)).ToList();
            if (!Reaches(confirmed)) return "A possible route requires unconfirmed flight discovery or other travel access.";
            if (!Reaches(confirmed.Where(edge => edge.CostCopper >= 0 || edge.Mode == "Flight"))) return "A possible non-flight connection has an unknown fare; it cannot be treated as free.";
            return "The confirmed routes exceed the remaining fare budget or require a one-use travel option already consumed by this journey.";
        }
        var unknownFare = legs.Any(leg => leg.Edge.CostCopper < 0);
        if (best.Edge?.ApproachTo != null)
            return new(legs, best.Seconds, unknownFare ? -1 : best.Cost, best.Stop, stops.Count,
                "Native path to the area. Check the final approach.", true);
        return new(legs, best.Seconds, unknownFare ? -1 : best.Cost, best.Stop, stops.Count,
            best.Stop == stops.Count ? unknownFare
                ? "Fastest route on the sourced network; flight fare unknown. Known fares fit the budget; total affordability is unconfirmed. Times are estimates."
                : "Fastest affordable route on the sourced network; times are estimates."
                : Failure(), conditional || best.MissingStart);
    }
}
