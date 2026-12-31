using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed class SelectedPoiView : UserControl
{
    private readonly RichTextBox text = new QuestBriefingText { Name = "SelectedPoiText", Dock = DockStyle.Fill,
        ReadOnly = true, DetectUrls = false, BorderStyle = BorderStyle.None, Font = QuestTypography.Body(), TabStop = true };
    private readonly ItemTextLinks links;
    private MapPoi? selected;
    private MapDefinition? selectedInstance;
    private string? selectedCharacter;
    internal IReadOnlyList<ExternalTextLink> ReferenceLinks { get; private set; } = [];
    internal event Action<int>? InstanceRequested;
    internal event Action<MapPoi>? DestinationRequested;
    internal event Action<MapPoi>? TravelMapRequested;
    private static string? MapAction(MapPoi pin, CharacterState? character) => GameProduct.Retail(character)
        ? pin.Category == "Flight" ? "Show flight connections."
            : RetailAtlas.For(character).WalksFrom(pin, character).Any() ? "Show crossings and travel connections."
            : RetailAtlas.For(character).TransfersFrom(pin).Any() ? "Show public transport connections." : null
        : pin.Category switch
    {
        "Flight" => "Show me where I can fly.",
        "Boat" or "Tram" => "Show me where I can travel.",
        _ => null
    };
    internal Func<IReadOnlyList<MapPoi>> PublicReferences=()=>[];

    internal SelectedPoiView(Action<Uri>? open = null)
    {
        var page = new QuestBriefingPage { Dock = DockStyle.Fill, Padding = new Padding(22, 20, 18, 18) };
        page.Controls.Add(new WowTextScrollPanel(text)); Controls.Add(page);
        links = new ItemTextLinks(text, open);
        text.KeyDown += (_, args) =>
        {
            if (args.KeyCode != Keys.Enter || !links.ActivateSelection()) return;
            args.Handled = true; args.SuppressKeyPress = true;
        };
        WowTheme.Apply(this);
        Clear();
    }

    internal void Clear()
    {
        selected = null; selectedInstance = null; selectedCharacter = null; ReferenceLinks = [];
        text.AccessibleDescription = "Select a point on the map to see its details.";
        MarkdownView.Set(text, "# Selected location\n\nSelect a point on the map to see its details.", questDialog: true);
        links.Refresh(ItemCatalog.Empty);
    }

    internal void RefreshContext(CharacterState? character)
    {
        if (selectedCharacter != character?.CharacterId) Clear();
        else if (selectedInstance is not null) DisplayInstance(selectedInstance, character);
        else if (selected is not null) Display(selected, character);
    }

    internal void Display(MapPoi pin, CharacterState? character)
    {
        selected = pin;
        selectedInstance = null;
        selectedCharacter = character?.CharacterId;
        var presentation = SelectedPoiContext.From(pin, character, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var destinations=TransportMapReferences.Destinations(pin,character,PublicReferences());
        var primary = presentation.References.FirstOrDefault();
        var references = presentation.References.Take(1).ToList();
        var instances = InstanceGuideLinks.ForPoi(pin, character);
        var kind = pin.Category != "Boss" && instances.Count == 1 ? instances[0].Instance!.Kind : pin.DisplayCategory;
        var body = new List<string>
        {
            "# " + presentation.Title + (primary is null ? "" : "\u00a0" + NextStepInformation.Icon),
            $"**{kind}** · {pin.X * 100:F1}, {pin.Y * 100:F1}"
        };
        if (pin.AdviceAvailability is { } availability && availability != AdviceLocationAvailability.Current)
            body.Add(MainAdvice.LocationLabel(availability, pin.Geometry == "Area"));
        if (pin.AdviceSourceMapId is { } sourceMap)
        {
            var source = MapCatalog.For(character).FirstOrDefault(map => map.Id == sourceMap)?.Name ?? "another map";
            body.Add($"Position projected from {source}. Availability can vary by map version.");
        }
        if (pin.AdviceSourceMapId is null && MapAction(pin, character) is { } prompt) body.Add(prompt);
        var guides = instances.Select(InstanceGuideLinks.For).OfType<Citation>().DistinctBy(g => g.Url).ToList();
        if (guides.Count > 0)
        {
            body.Add("## Guide\n\n" + string.Join("\n", guides.Select(g => g.Title + "\u00a0" + NextStepInformation.Icon)));
            references.AddRange(guides);
        }
        if (instances.Count > 1)
            body.Add("## Instances at this location\n\n" + string.Join("\n", instances.Select(m => m.Instance!.Name)));
        if (presentation.Context.Length > 0) body.Add("## In your journey\n\n" + presentation.Context);
        var action=destinations.Count==0?presentation.Action:"**Destinations from here:**\n\n"+string.Join("\n",destinations.Select(destination=>
            destination.Label+(destination.Via.Count==0?"":" (stay aboard via "+string.Join(", ",destination.Via)+")")))
            +(destinations.All(destination=>destination.CostCopper==0)?"\n\nFare: **free**.":"");
        if (action.Length > 0) body.Add("## " + (pin.Category == "Quest" ? "What to do here" : "At this location") + "\n\n" + action);
        if (presentation.Progression.Length > 0) body.Add("## " + (character is not null && BriefingPresentation.From(character.Advice, character).AwaitingAssessment
            ? "Previous guidance" : presentation.RelatedGuidance ? "Related quest guidance" : "Why it matters") + "\n\n" + presentation.Progression);
        if (presentation.Facts.Count > 0) body.Add("## Details\n\n" + string.Join("\n", presentation.Facts.Select(fact => "- " + fact)));
        if (presentation.References.Count > 1) body.Add("## References\n\n" + string.Join("\n", presentation.References.Skip(1)
            .Select(reference => reference.Title + "\u00a0" + NextStepInformation.Icon)));
        references.AddRange(presentation.References.Skip(1));
        Render(body, references, character, presentation.Title, presentation.Provenance, instances.Count > 1 ? instances : [],destinations);
    }

    internal void DisplayInstance(MapDefinition map, CharacterState? character)
    {
        if (map.Instance is not { } instance) return;
        selected = null; selectedInstance = map; selectedCharacter = character?.CharacterId;
        var references = new List<Citation> { new("Map reference", map.SourceUrl) };
        var body = new List<string> { "# " + instance.Name + "\u00a0" + NextStepInformation.Icon,
            "**" + instance.Kind + "**" + (InstanceMapCatalog.Floors(map).Skip(1).Any() ? " · " + instance.FloorName : "") };
        if (InstanceGuideLinks.For(map) is { } guide)
        {
            body.Add("## Guide\n\n" + guide.Title + "\u00a0" + NextStepInformation.Icon);
            references.Add(guide);
        }
        var detailTitle = InstanceMapCatalog.IsBundledOverview(map) ? "## On the overview" : "## On this floor";
        body.Add(detailTitle + "\n\n" + (map.Points.Count == 0 ? "No sourced boss positions are available for this floor."
            : string.Join("\n", map.Points.Select(pin => "- " + pin.Name))));
        if (instance.UnplacedBosses is { Count: > 0 } missing)
            body.Add("## Instance encounters with unknown floor\n\n" + string.Join(", ", missing));
        if (instance.SourceBuild is not null)
            body.Add("The current layout and available encounters may differ from this map.");
        Render(body, references, character, instance.Name, map.SourceUrl, []);
    }

    private void Render(List<string> body, List<Citation> references, CharacterState? character, string title, string provenance,
        IReadOnlyList<MapDefinition> choices,IReadOnlyList<TransportPoiDestination>? destinations=null)
    {
        MarkdownView.Set(text, string.Join("\n\n", body), questDialog: true);
        var offsets = text.Text.Select((value, index) => (value, index)).Where(item => item.value == NextStepInformation.Icon[0]).Select(item => item.index).ToList();
        ReferenceLinks = references.Zip(offsets).Select(pair =>
        {
            var heading = pair.Second < text.Text.IndexOf('\n');
            var start = pair.Second;
            var labelStart = start - pair.First.Title.Length - 1;
            if (!heading && labelStart >= 0 && text.Text.AsSpan(labelStart, pair.First.Title.Length).SequenceEqual(pair.First.Title)) start = labelStart;
            return new ExternalTextLink(start, pair.Second - start + NextStepInformation.Icon.Length,
                "Open " + (heading ? title : pair.First.Title), new Uri(pair.First.Url), Heading: heading, TextLabel: start != pair.Second);
        }).ToList();
        text.AccessibleDescription = provenance + (references.FirstOrDefault() is { } primary ? " · Title reference: " + primary.Url : "");
        var actions = new List<InlineTextAction>();
        if (selected is { } origin && MapAction(origin, character) is { } prompt)
        {
            var at = text.Text.IndexOf(prompt, StringComparison.Ordinal);
            if (at >= 0) actions.Add(new(at, prompt.Length, prompt, "travel-map:" + origin.Id,
                () => TravelMapRequested?.Invoke(origin), "Open the local travel map.",
                RowIcon: origin.Category == "Flight" ? MapPoiSymbol.Gryphon : MapPoiIcons.SymbolFor(origin)));
        }
        var searchAt = text.Text.IndexOf("Instances at this location", StringComparison.Ordinal);
        foreach (var map in choices)
        {
            var name = map.Instance!.Name;
            var start = searchAt < 0 ? -1 : text.Text.IndexOf(name, searchAt, StringComparison.Ordinal);
            if (start < 0) continue;
            actions.Add(new(start, name.Length, "Open " + name, "instance:" + map.Id, () => InstanceRequested?.Invoke(map.Id), "Open this instance map locally.", RowIcon: MapPoiSymbol.DungeonEntrance));
            searchAt = start + name.Length;
        }
        searchAt=text.Text.IndexOf("Destinations from here:",StringComparison.Ordinal);
        foreach(var destination in destinations??[])
        {
            var start=searchAt<0?-1:text.Text.IndexOf("\n"+destination.Label,searchAt,StringComparison.Ordinal);
            if(start<0)continue;
            start++;
            var end = text.Text.IndexOf('\n', start);
            actions.Add(new(start,(end < 0 ? text.TextLength : end) - start,"Open "+destination.Label,"transport:"+destination.Location.Id,
                ()=>DestinationRequested?.Invoke(destination.Location),"Open this destination on the map and show its POI details.",
                RowIcon: MapPoiIcons.SymbolFor(destination.Location)));
            searchAt = end;
        }
        var markdown = string.Join("\n", body);
        links.Refresh(ItemCatalog.From(character).WithNamedLinks(markdown), QuestCatalog.From(character).WithNamedLinks(markdown),
            MapCatalog.Destinations(character), ReferenceLinks, actions);
    }
}
