using System.Text.Json;
using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

public sealed record MapVisit(int MapId, string Name, string Zone, string Subzone, string ClientKey,
    string Session, string Export, long ObservedAt, int[] OverlayFiles);

public sealed record NetworkProof(string SourceClient, long ReviewedAt, List<FlightObservation> Nodes)
{
    public string[] RestrictionSources { get; init; } = [];
}

public sealed record FlightCoverage(string? SourceClient, long? ReviewedAt, List<FlightReference> Eligible,
    List<FlightObservation> Learned, List<FlightReference> Unlearned, List<FlightReference> Unknown,
    int UnresolvedEligibility)
{
    public List<FlightReference> Ineligible { get; init; } = [];
    public bool Complete => Eligible.Count > 0 && UnresolvedEligibility == 0 && Learned.Count == Eligible.Count;
    public string[] Ids => Eligible.Select(f => f.Id).Order(StringComparer.Ordinal).ToArray();
    public object Summary => new { SourceClient, ReviewedAt, eligible = Eligible.Count, ineligible = Ineligible.Count, learned = Learned.Count,
        unlearned = Unlearned.Count, unknown = Unknown.Count, UnresolvedEligibility, allListedLearned = Complete,
        scope = "Eligible public catalogue only. Keep learned transport usable. No pickups when all listed points are learned. Missing proof stays unknown." };
}

public static class WorldProgress
{
    // A sighting belongs to one named place, client and character. Keep the original
    // observation even when an unchanged section is carried through a later export.
    public static CharacterState Observe(CharacterState state, string source, long now)
    {
        if (SqliteKnowledgeStore.ClientKey(state) is not { } key || state.Visits.Count >= 8192
            || state.Sections.GetValueOrDefault("discovery") is not { Status: "available" or "partial", Data: { } data } section
            || section.ObservedAt <= 0 || section.ObservedAt > now + 300
            || data["onTaxi"]?.ToString() != "false"
            || !int.TryParse(data["mapId"]?.ToString(), out var id) || id is <= 0 or >= 1_000_000_000) return state;
        var zone = data["zone"]?.ToString() ?? "";
        var subzone = data["subzone"]?.ToString() ?? "";
        var name = data["name"]?.ToString() ?? zone;
        if (zone.Length > 256 || subzone.Length > 256 || name.Length > 256
            || state.Visits.Any(v => v.MapId == id && v.Zone == zone && v.Subzone == subzone && v.ClientKey == key)) return state;
        var files = (data["overlayFiles"] as JsonArray ?? []).Take(256)
            .Select(f => int.TryParse(f?.ToString(), out var file) ? file : 0).Where(i => i > 0).Distinct().ToArray();
        return state with { Visits = [.. state.Visits, new(id, name, zone, subzone, key, state.SessionId, source, section.ObservedAt, files)] };
    }

    public static IEnumerable<MapVisit> Visits(CharacterState state)
    {
        var client = SqliteKnowledgeStore.ClientKey(state);
        return state.Visits.Where(v => v.ClientKey == client);
    }

    public static FlightCoverage Network(CharacterState state, FlightReferenceCatalogue catalogue) =>
        Network(state, catalogue.Flights, $"{catalogue.Flavor}/{catalogue.Version}/{catalogue.SourceBuild}", catalogue.ReviewedAt);

    // Assessment reads the frozen reference rows, never a generation activated mid-request.
    public static FlightCoverage Network(CharacterState state, GameDataSnapshot snapshot)
    {
        var rows = snapshot.Rows.Where(row => row.Dataset == "flights").Select(row => JsonNode.Parse(row.Json)!).ToList();
        var provenance = rows.FirstOrDefault()?["provenance"];
        var references = new List<FlightReference>();
        foreach (var row in rows)
        {
            if (row["data"] is not JsonObject data) continue;
            try
            {
                if (data.Deserialize<FlightReference>(Protocol.Json) is { } flight) references.Add(flight);
            }
            catch (JsonException) { /* An incomplete reference cannot establish coverage. */ }
        }
        var result = Network(state, references, provenance?["sourceClientKey"]?.ToString(), provenance?["observedAt"]?.GetValue<long>());
        return result with { UnresolvedEligibility = result.UnresolvedEligibility + rows.Count - references.Count };
    }

    private static FlightCoverage Network(CharacterState state, IEnumerable<FlightReference> references, string? source, long? reviewed)
    {
        if (source != null && GameProduct.RetailKey(source) != GameProduct.Retail(state))
            return new(null, null, [], [], [], [], 1);
        var character = state.Sections.GetValueOrDefault("character") is { Status: "available" or "partial", Data: { } data } ? data : null;
        var faction = character?["faction"]?.ToString();
        var token = character?["classToken"]?.ToString();
        var access = TravelEvidence.Merge(state).Flights.ToDictionary(f => f.Id);
        List<FlightReference> eligible = [], unlearned = [], unknown = [], ineligible = [];
        List<FlightObservation> learned = [];
        var unresolved = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in references)
        {
            if (string.IsNullOrWhiteSpace(row.Id) || !seen.Add(row.Id) || string.IsNullOrWhiteSpace(row.Faction))
            { unresolved++; continue; }
            // A Retail DB2 node alone never establishes eligibility. Keep the denominator unresolved.
            if (GameProduct.Retail(state) && row.Faction=="Unknown" &&
                access.GetValueOrDefault(row.Id) is { Undiscovered:false, Evidence:"TaxiWindow" or "TaxiQuote" } confirmed)
            {
                eligible.Add(row); learned.Add(confirmed); continue;
            }
            var any = row.Faction is "Any" or "Neutral";
            if (!any && row.Faction is not ("Alliance" or "Horde")) { unresolved++; continue; }
            if (!any && faction is not ("Alliance" or "Horde")) { unresolved++; continue; }
            if (!any && row.Faction != faction) { ineligible.Add(row); continue; }
            if (!string.IsNullOrEmpty(row.ClassToken) && row.ClassToken != "Any")
            {
                if (string.IsNullOrEmpty(token)) { unresolved++; continue; }
                if (!row.ClassToken.Equals(token, StringComparison.OrdinalIgnoreCase)) { ineligible.Add(row); continue; }
            }
            eligible.Add(row);
            var observation = access.GetValueOrDefault(row.Id);
            if (observation is { Undiscovered: false, Evidence: "TaxiWindow" or "TaxiQuote" }) learned.Add(observation);
            else if (observation?.Undiscovered == true) unlearned.Add(row);
            else unknown.Add(row);
        }
        if (GameProduct.Retail(state) || character is null || SqliteKnowledgeStore.ClientKey(state) is null) unresolved++;
        return new(source, reviewed, eligible, learned, unlearned, unknown, unresolved) { Ineligible = ineligible };
    }

    internal static ObjectiveEvidence? ConfirmNetwork(CharacterState state, string id, string sourceId, long since, long now)
    {
        if (SqliteKnowledgeStore.ClientKey(state) is not { } client ||
            state.Sections.GetValueOrDefault("travel") is not { Status: "available" or "partial" } section ||
            section.ObservedAt < since || section.ObservedAt > now + 300) return null;
        var catalogue = FlightReferences.For(state);
        var coverage = Network(state, catalogue);
        if (!coverage.Complete || coverage.Learned.Any(row => row.ObservedAt > section.ObservedAt)) return null;
        // Date the reconciliation separately. Each unlock keeps its original client and timestamp.
        var proof = new NetworkProof(coverage.SourceClient!, coverage.ReviewedAt!.Value, coverage.Learned)
        {
            RestrictionSources = catalogue.Flights.Select(row => row.RestrictionSourceClient).OfType<string>().Distinct().ToArray()
        };
        return new(id, client, state.SessionId, section.ObservedAt, sourceId,
            NavigationNetworks.Fingerprint(JsonSerializer.Serialize(proof, Protocol.Json))) { Network = proof };
    }

    internal static bool Expanded(CharacterState state, PlayerObjective item)
    {
        if (item.Status != ObjectiveStatus.Completed || item.CompletionSource != "Observed"
            || !item.Evidence.Any(e => e.Network is not null)) return false;
        var coverage = Network(state, FlightReferences.For(state));
        return coverage.UnresolvedEligibility == 0 && item.Evidence.Any(e => e.Network is { } past
            && coverage.Ids.Except(past.Nodes.Select(row => row.Id)).Any());
    }

    public static string Describe(CharacterState state)
    {
        var report = Network(state, FlightReferences.For(state));
        var visits = Visits(state).ToList();
        string Line(FlightReference row) => $"{row.Name} ({row.Id})";
        return string.Join(Environment.NewLine, new[]
        {
            "Flight network  •  " + report.SourceClient,
            $"{report.Learned.Count} of {report.Eligible.Count} eligible catalogue points learned",
            report.Complete ? "All eligible points in this catalogue learned." :
                $"{report.Unlearned.Count} confirmed unlearned · {report.Unknown.Count} unknown · {report.UnresolvedEligibility} eligibility unresolved",
            "Confirmed unlearned", string.Join(Environment.NewLine, report.Unlearned.Select(Line)),
            "Unknown access", string.Join(Environment.NewLine, report.Unknown.Select(Line)),
            "Learned", string.Join(Environment.NewLine, report.Eligible.Where(f => report.Learned.Any(l => l.Id == f.Id)).Select(Line)),
            "Ineligible for this character", string.Join(Environment.NewLine, report.Ineligible.Select(row => $"{Line(row)}  {row.Faction} {row.ClassToken}")),
            "", "Visit targets",
            string.Join(Environment.NewLine, state.Objectives.Items.Where(item => item.Status is ObjectiveStatus.Active or ObjectiveStatus.Blocked)
                .SelectMany(item => (item.Definition.Criteria ?? []).Where(c => c.Kind is "VisitMap" or "VisitSubzone")
                    .Select(c => $"{item.Definition.Title} · {c.Description} ({c.Target}) — " +
                        (item.Evidence.Any(e => e.CriterionId == c.Id) ? "Visited" : "Unconfirmed")))),
            "", $"Observed places  •  {visits.Select(v => v.MapId).Distinct().Count()} maps on this build",
            "A visit confirms presence only. Missing places may already have been visited.",
            string.Join(Environment.NewLine, visits.OrderBy(v => v.Name).ThenBy(v => v.Subzone)
                .Select(v => $"{v.Name} [{v.MapId}]  {v.Zone}  {v.Subzone}  ·  {DateTimeOffset.FromUnixTimeSeconds(v.ObservedAt).ToLocalTime():g}"))
        });
    }
}
