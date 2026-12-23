namespace AzerothAICompanion.Bridge;

internal static class ApplicationArtwork
{
    // Keep the shared icon alive for every themed window, including single-file deployments.
    internal static Icon Icon { get; } = LoadIcon();

    private static Icon LoadIcon()
    {
        using var stream = typeof(ApplicationArtwork).Assembly.GetManifestResourceStream("Artwork.AppIcon.ico")
            ?? throw new InvalidOperationException("The application icon is missing from the bundle.");
        using var icon = new Icon(stream);
        return (Icon)icon.Clone();
    }
}
