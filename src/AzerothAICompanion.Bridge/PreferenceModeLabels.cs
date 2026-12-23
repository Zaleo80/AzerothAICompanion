using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal static class PreferenceModeLabels
{
    internal static void Apply(ComboBox box)
    {
        box.FormattingEnabled = true;
        box.Format += (_, e) => e.Value = e.ListItem switch
        {
            CompanionMode.OnDemand => "On demand", PreferenceAdaptation.AutomaticUnlocked => "Automatic — unlocked weights only",
            var value => value?.ToString() ?? ""
        };
    }
}
