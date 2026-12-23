namespace AzerothAICompanion.Core;

/// <summary>Player-written intentions, separate from observed character facts. Null in preferences means setup is unfinished.</summary>
public sealed record CharacterPlaystyle(string Experience = "", string PaceAndStory = "", string SoloPlay = "",
    string GroupPlay = "", string ContentInterests = "", string Goals = "", string OtherPreferences = "")
{
    public long SavedAt { get; init; }
    public bool UnifiedDescription { get; init; }
    public const int FieldLimit = 4000;
    public const int TotalLimit = 20000;
    // Room for separators when consolidating every valid legacy answer without truncation.
    public const int DescriptionLimit = TotalLimit + 256;

    public string Describe() => string.Join("\r\n\r\n",
        new[] { Goals, Experience, PaceAndStory, SoloPlay, GroupPlay, ContentInterests, OtherPreferences }
            .Where(answer => !string.IsNullOrWhiteSpace(answer)));

    public void Validate()
    {
        var answers = new[] { Experience, PaceAndStory, SoloPlay, GroupPlay, ContentInterests, Goals, OtherPreferences };
        if (SavedAt < 0 || answers.Any(answer => answer is null)
            || (UnifiedDescription ? Goals.Length > DescriptionLimit || answers.Where((_, index) => index != 5).Any(answer => answer.Length > FieldLimit)
                    || answers.Where((_, index) => index != 5).Any(answer => answer.Length > 0) && answers.Sum(answer => answer.Length) > TotalLimit
                : answers.Any(answer => answer.Length > FieldLimit) || answers.Sum(answer => answer.Length) > TotalLimit))
            throw new ProtocolException(UnifiedDescription ? "Keep the description within 20,256 characters."
                : "Playstyle answers allow 4,000 characters each and 20,000 characters in total.");
    }

}
