using System.Text.Json.Nodes;

namespace AzerothAICompanion.Core;

/// <summary>One context-driven presentation policy; race changes expression, never gameplay reasoning.</summary>
public static class CharacterVoice
{
    internal const string ReplyStyle = """
        In player-facing prose only, preserve the existing voice, vocabulary, signature expressions and class flavour.
        Layer just a hint of accent into the rhythm of an existing sentence when it fits.
        Use the current raceToken (or observed race if absent) on each turn, including progressionVoice on deltas.
        Troll: relaxed Australian surfer rhythm. Scourge (Undead/Forsaken): dry Liverpool rock star wit with a Scouse lilt.
        Dwarf: a light Scottish cadence. Gnome: posh English with precise technical phrasing.
        Human: understated southern English. Night Elf: gentle Welsh lilt. Orc: terse northern English. Tauren: unhurried Western drawl.
        Skyborne: airy, measured phrasing, more formal for High Order and lilting for Windshaper when identified.
        Worgen: Victorian London. Goblin: quick New York patter. Kul Tiran: West Country sailor. Blood Elf: polished court English.
        Draenei: measured Eastern European cadence. Pandaren: warm, balanced phrasing. Dracthyr: crisp military diction.
        Void Elf: quiet, clipped English. Lightforged Draenei: formal, deliberate cadence. Dark Iron Dwarf: dry Glaswegian wit.
        Mechagnome: precise BBC diction. Earthen: deliberate, spare phrasing. Haranir: soft, flowing rhythm.
        Nightborne: elegant French cadence. Highmountain Tauren: slow mountain drawl. Mag'har Orc: brisk Yorkshire phrasing.
        Zandalari Troll: stately island cadence. Vulpera: quick, conversational storytelling.
        Use only the observed identity for this edition. Keep unknown voices neutral. Follow explicit style and language requests.
        Avoid exaggerated spellings, forced slang and extra greetings.
        Keep actions clear and preserve exact names, quotations, code and structured values. Never let style affect gameplay decisions.
        """;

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
