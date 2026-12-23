using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AzerothAICompanion.Core;

public sealed record SelectedPoiPresentation(string Title, string Context, string Action, string Progression,
    List<string> Facts, List<Citation> References, string Provenance, bool RelatedGuidance = false);

/// <summary>Projects existing observations and guidance for a selected marker; never requests advice or invents its value.</summary>
public static class SelectedPoiContext
{
    private static readonly Regex Links = new(@"\[(?<title>[^\]\r\n]{1,250})\]\((?<url>https?://[^\s)<>]{1,2048})\)");
    private static bool Mentions(string text, string name) => !string.IsNullOrWhiteSpace(name)
        && Regex.IsMatch(AdviceFormat.DisplayText(text), @"(?<![\p{L}\p{N}])" + Regex.Escape(name) + @"(?![\p{L}\p{N}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static bool Web(string? value, out Uri? uri) => Uri.TryCreate(value, UriKind.Absolute, out uri)
        && uri.Scheme is "https" or "http" && uri.UserInfo.Length == 0;
    private static JsonObject? Quest(ObservedSection? section, int? id) => id is > 0 && section
        is { Status: "available" or "partial", Data: { } data } && data["active"] is JsonArray rows
            ? rows.OfType<JsonObject>().FirstOrDefault(row => row["id"]?.ToString() == id?.ToString()) : null;

    public static SelectedPoiPresentation From(MapPoi pin, CharacterState? state, long now)
    {
        var assessment = QuestDifficulty.Assess(pin, state);
        var questId = pin.Category == "Quest" || pin.QuestId is > 0 ? assessment.QuestId : null;
        var quest = Quest(state?.Sections.GetValueOrDefault("quests"), questId);
        var assessedQuest = Quest(state?.AssessedSections.GetValueOrDefault("quests"), questId);
        var questName = quest?["title"]?.ToString()
            ?? assessedQuest?["title"]?.ToString()
            ?? state?.Plan.Steps.FirstOrDefault(step => step.QuestId == questId)?.Title
            ?? (questId is > 0 ? "Quest " + questId : null);
        var actions = state is null ? [] : MainAdvice.Actions(RequestedSteps.Text(state)).Where(action =>
            MainAdvice.DestinationPins(state, action.Number, action.Text, [pin]).Any()
            || state.Advice.StepCompletion?.Any(definition => definition.AdviceStep == action.Number
                && definition.Requirements.Any(requirement => requirement.QuestId == questId)) == true
            || state.NavigationNetwork is { } graph && graph.AdviceFingerprint == NavigationNetworks.Fingerprint(RequestedSteps.Text(state))
                && graph.Stops.Any(stop => stop.AdviceStep == action.Number && (stop.QuestId > 0 && stop.QuestId == questId
                    || graph.Nodes.Any(node => node.Id == stop.NodeId && node.Name == pin.Name)))
            || MainAdvice.MatchesDestination(action.Text, pin)
            || questName is not null && Mentions(action.Text, questName)).Take(3).ToList();
        var briefing = state is null ? null : BriefingPresentation.From(state.Advice, state);
        var pending = briefing?.AwaitingAssessment == true;
        var chat = state is null ? null : ChatMapAnnotations.Read(state, now).FirstOrDefault(entry => entry.Location.Id == pin.Id);
        var context = actions.Count > 0 ? string.Join("\n\n", actions.Select(action =>
                $"**{(pending ? "Previous next step" : "Next step")} {action.Number}:** {QuestActions.NeutralAdvice(action.Text, state)}"))
            : chat is not null ? ChatReason(state!, pin)
            : quest is not null ? $"[{questName}] is in your quest log. " + (state?.OpportunisticQuestIds.Contains(questId!.Value) == true
                ? "Your plan treats it as an opportunity alongside the main journey."
                : state?.SuggestedAbandonQuestIds.Contains(questId!.Value) == true
                    ? "The current advice has selected it for abandonment review."
                    : "It is outside the current numbered next steps.")
            : "";

        var exported = pin.Source.StartsWith("Exported game", StringComparison.Ordinal);
        var notes = exported && pin.Category is "Quest" or "Flight" ? "" : pin.Notes?.Trim() ?? "";
        var actionText = notes;
        var ready = QuestActions.Ready(quest);
        var latestTurnIn = state?.History.Where(entry => entry.Event.Kind == "quest_turned_in" && entry.Event.Key == questId?.ToString())
            .Select(entry => entry.Event.ObservedAt).DefaultIfEmpty(0).Max() ?? 0;
        var latestPickup = state?.History.Where(entry => entry.Event.Kind == "quest_accepted" && entry.Event.Key == questId?.ToString())
            .Select(entry => entry.Event.ObservedAt).DefaultIfEmpty(0).Max() ?? 0;
        var turnedIn = questId is > 0 && quest is null && latestTurnIn > 0 && latestTurnIn >= latestPickup;
        if (turnedIn)
        {
            context = $"[{questName}] has been turned in.";
            actionText = ""; notes = "";
        }
        else if (quest is null && assessedQuest is not null && state?.Sections.GetValueOrDefault("quests")?.Status == "available")
        {
            context = $"[{questName}] is no longer in your active quest log.";
            actionText = ""; notes = "";
        }
        if (quest is not null)
        {
            var observed = QuestActions.Failed(quest) ? $"**[{questName}] failed.**" : ready ? $"**[{questName}] is ready to turn in.**"
                : pin.QuestPhase == "Pickup" ? $"**[{questName}] is already in your quest log.**" : "";
            var objectives = !QuestActions.Failed(quest) && quest["objectives"] is JsonArray rows ? rows.OfType<JsonObject>()
                .Select(row => row["text"]?.ToString()).Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct().Take(12).Select(value => "- " + value).ToList() : [];
            if (ready && pin.QuestPhase == "Objective") notes = "";
            if (observed.Length > 0 || objectives.Count > 0)
                actionText = string.Join("\n\n", new[] { observed, string.Join("\n", objectives), notes }.Where(value => value.Length > 0));
        }

        var progression = briefing?.Advice is not { } shown ? "" : string.Join("\n\n", new[] { shown.Quests, shown.Professions, shown.Gear, shown.Inventory }
            .SelectMany(value => Regex.Split(value, @"\r?\n\s*\r?\n"))
            .Where(value => Mentions(value, pin.Name) || questName is not null && Mentions(value, questName)
                || questId is > 0 && Regex.IsMatch(value, @"(?:quest=|quest/)" + questId + @"(?!\d)"))
            .Select(value => QuestActions.NeutralAdvice(value.Trim(), state)).Where(value => value.Length > 0 && value != "[clear]")
            .Distinct().Take(3));
        // A game marker can have useful sourced context without sharing the researched marker's ID.
        // Keep this labelled as quest guidance, never as an assertion that another location is this point.
        Citation? relatedReference = null;
        if (notes.Length == 0 && state is not null && questId is > 0 && !turnedIn && !(ready && pin.QuestPhase == "Objective"))
        {
            var client = SqliteKnowledgeStore.ClientKey(state);
            var related = CharacterResearch.Read(state).Where(entry => entry.ClientKey == client && entry.ResearchedAt <= now
                && entry.ExpiresAt > now && entry.ExpiresAt <= entry.ResearchedAt + 7 * 86400 && entry.Location.Valid && !entry.Location.Personal
                && entry.Location.QuestId == questId && entry.Location.QuestPhase == pin.QuestPhase
                && entry.Location.MapId == pin.MapId && Web(entry.Location.SourceUrl, out _) && !string.IsNullOrWhiteSpace(entry.Location.Notes))
                .OrderByDescending(entry => entry.ResearchedAt).FirstOrDefault();
            if (related is not null && progression.Length == 0)
            {
                progression = related.Location.Notes!;
                relatedReference = new("Quest location research", related.Location.SourceUrl!);
            }
        }

        var facts = new List<string>();
        if (state is not null)
            facts.AddRange(actions.SelectMany(action => PlayerObjectives.StepGoals(state, action.Number)).Distinct().Select(title => "Supports your goal: " + title));
        var playerLevel = state?.Sections.GetValueOrDefault("character") is { Status: "available" or "partial", Data: { } identity }
            ? identity["level"]?.ToString() : null;
        if (questId is > 0 && assessment.Level is > 0) facts.Add("Quest level " + assessment.Level + (playerLevel is not null ? " · your level " + playerLevel : ""));
        if ((questId is > 0 || pin.GroupQuest == true) && assessment.RequiresGroup)
            facts.Add(pin.QuestPhase is "Pickup" or "TurnIn" ? "Quest includes group/elite objectives" : "Group/elite objective");
        if (pin.Faction is { Length: > 0 } faction && faction != "Any") facts.Add("Faction: " + faction);
        if (pin.ClassToken is { Length: > 0 } playerClass && playerClass is not ("Any" or "Neutral")) facts.Add("Class: " + playerClass);
        if (pin.MinimumLevel is > 0) facts.Add("Requires level " + pin.MinimumLevel);
        if (pin.MaximumLevel is > 0) facts.Add("Maximum level " + pin.MaximumLevel);
        if (pin.RequiredSkillId is > 0)
        {
            var skills = state?.Sections.GetValueOrDefault("professions")?.Data?["observedSkillLines"] as JsonArray;
            var skill = skills?.FirstOrDefault(row => row?["skillId"]?.ToString() == pin.RequiredSkillId.ToString());
            facts.Add(skill?["name"] is { } name ? "Profession: " + name + (skill["rank"] is { } rank ? " · rank " + rank : "")
                : "Requires the corresponding learned profession");
        }
        if (pin.GatheringRequiredSkill is > 0) facts.Add("Requires skill " + pin.GatheringRequiredSkill);
        if (pin.GatheringNoSkillUpAt is > 0) facts.Add("No further skill-ups from skill " + pin.GatheringNoSkillUpAt);
        if (pin.Category == "Flight")facts.Add(FlightDiscoveryDisplay.Description(pin,state));
        if (pin.Geometry == "Area") facts.Add("Search area; the marker is not an exact spawn location");

        var references = new List<Citation>();
        void Add(string title, string? url)
        {
            if (references.Count < 8 && Web(url, out var uri) && (state is null || !GameProduct.ConflictingSource(uri!, GameProduct.Retail(state))) && references.All(reference => reference.Url != uri!.AbsoluteUri))
                references.Add(new(title, uri!.AbsoluteUri));
        }
        Add("Location reference", pin.SourceUrl);
        if (questId is > 0) Add("Quest page", QuestCatalog.WowheadUrl(questId.Value, GameProduct.Retail(state)).AbsoluteUri);
        if (relatedReference is not null) Add(relatedReference.Title, relatedReference.Url);
        foreach (Match match in Links.Matches(string.Join("\n", pin.Notes, progression)))
            Add(AdviceFormat.DisplayText(match.Groups["title"].Value), match.Groups["url"].Value);
        return new(pin.Name, context, actionText, progression, facts, references, pin.Source, relatedReference is not null);
    }

    private static string ChatReason(CharacterState state, MapPoi pin)
    {
        var receipt = state.Receipts.Values.Select(entry => entry.Receipt).Where(receipt => receipt.Purpose == RequestPurpose.Chat
            && receipt.MapPins?.Any(marker => marker.Id == pin.Id) == true).OrderByDescending(receipt => receipt.GeneratedAt).FirstOrDefault();
        var turn = receipt is null ? null : ConversationHistory.Manual(state).LastOrDefault(turn => turn.Answer == receipt.Text);
        return turn is null ? "Added to the map for your Chat conversation." : "**Your Chat request:** " + turn.Question;
    }
}
