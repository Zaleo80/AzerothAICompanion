using System.Diagnostics;

namespace AzerothAICompanion.Bridge;

internal static class HelpLinks
{
    internal const string Support = "https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/help-support";
    internal const string Sponsors = "https://github.com/sponsors/Zaleo80";
    internal const string Feedback = "https://github.com/Zaleo80/AzerothAICompanion/issues/new?template=feedback.yml";
    internal const string BugReport = "https://github.com/Zaleo80/AzerothAICompanion/issues/new?template=bug.yml";

    internal static void Open(Control owner, string url, Action<string>? openBrowser)
    {
        try
        {
            if (openBrowser is not null) openBrowser(url);
            else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception)
        {
            _ = EmbeddedDialogs.NotifyAsync(owner, $"Could not open the link. Open it in your browser:\n{url}");
        }
    }
}
