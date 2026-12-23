using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>One context-driven presentation policy; race changes expression, never gameplay reasoning.</summary>
public static class CharacterVoice
{

    /// <summary>Repeat supplied identity and separate roles even when the gameplay delta omits character data.</summary>
    public static JsonObject Context(CharacterState state)
    {
        var result = new JsonObject { ["soloRole"] = state.Preferences.SoloRole, ["groupRole"] = state.Preferences.GroupRole };
        var data = state.Sections.GetValueOrDefault("character")?.Data;
        foreach (var field in new[] { "race", "raceToken", "class", "classToken", "gender", "pronouns" })
            if (data?[field] is JsonValue value) result[field] = value.DeepClone();
        return result;
    }

}
