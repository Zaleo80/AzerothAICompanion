using System.Text.Json.Serialization;

namespace AzerothAICompanion.Core;

public sealed record BankAltPreference(bool HasBankAlt, string Name = "")
{
    public const int NameLimit = 100;
    public void Validate()
    {
        if (Name is null || Name.Length > NameLimit || Name.Any(char.IsControl) || Name != Name.Trim()
            || HasBankAlt != (Name.Length > 0))
            throw new ProtocolException("Choose a bank alt or enter its character name.");
    }
}

public sealed record CharacterPreferences(string SoloRole="Unspecified",string GroupRole="Unspecified",
    string GroupMode="Observed",bool AllowChallenging=false,
    int MaximumNextSteps=MainAdvice.MaximumSteps)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsBankAlt { get; init; }
    public bool LlmRequestsEnabled { get; init; } = true;
    public CharacterPlaystyle? Playstyle { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BankAltPreference? BankAlt { get; init; }
    public bool NeedsOnboarding { get; init; }
    public GoalPreferenceProfile GoalPreferences { get; init; } = new();

    // Read the former shared role without writing an ambiguous role back to storage or providers.
    [JsonPropertyName("role")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyRole
    {
        get => null;
        init
        {
            if (value is null) return;
            if (SoloRole == "Unspecified") SoloRole = value;
            if (GroupRole == "Unspecified") GroupRole = value;
        }
    }

    internal static IReadOnlyList<string> Roles { get; } = Array.AsReadOnly<string>(["Unspecified", "Healer", "Tank", "Damage"]);

    public void Validate()
    {
        if(!Roles.Contains(SoloRole) || !Roles.Contains(GroupRole)
            || GroupMode is not ("Solo" or "Group" or "Observed")
            || MaximumNextSteps is <1 or >10)
            throw new ProtocolException("Invalid character preferences.");
        Playstyle?.Validate();
        BankAlt?.Validate();
        if (IsBankAlt && BankAlt?.HasBankAlt == true)
            throw new ProtocolException("A bank alt cannot also use a bank alt.");
        AzerothAICompanion.Core.GoalPreferences.Validate(GoalPreferences);
        if (GoalPreferences.HardConstraints.Count > 32) throw new ProtocolException("A character profile supports at most 32 hard constraints.");
    }
}
