using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace AzerothAICompanion.Bridge;

/// <summary>Embedded, process-private fonts shared by GDI+ and the native Rich Edit control.</summary>
internal static class QuestTypography
{
    private static readonly Lazy<FontAssets> assets = new(() => new());
    internal static Font Body(float size = 11, FontStyle style = FontStyle.Regular) => new(assets.Value.Body, size, style);
    internal static Font Heading(float size) => new(assets.Value.Heading, size, FontStyle.Regular);

    // Private font collections live for the process lifetime, like the embedded map catalog.
    private sealed class FontAssets
    {
        private readonly PrivateFontCollection bodyFonts = new();
        private readonly PrivateFontCollection headingFonts = new();
        internal FontFamily Body { get; }
        internal FontFamily Heading { get; }
        internal FontAssets()
        {
            foreach (var name in new[] { "Caudex-Regular.ttf", "Caudex-Bold.ttf", "Caudex-Italic.ttf",
                "Caudex-BoldItalic.ttf", "Metamorphous-Regular.ttf" })
            {
                using var stream = typeof(QuestTypography).Assembly.GetManifestResourceStream("QuestStyle." + name)
                    ?? throw new InvalidOperationException("The embedded quest font is missing: " + name);
                using var bytes = new MemoryStream();
                stream.CopyTo(bytes);
                var data = bytes.ToArray();
                var digest = SHA256.HashData(data);
                var directory = Path.Combine(Path.GetTempPath(), "AzerothAICompanion", "QuestFonts", Convert.ToHexString(digest));
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, name);
                if (!File.Exists(path) || !SHA256.HashData(File.ReadAllBytes(path)).AsSpan().SequenceEqual(digest))
                {
                    var candidate = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllBytes(candidate, data);
                    File.Move(candidate, path, true);
                }
                var license = name.StartsWith("Caudex", StringComparison.Ordinal) ? "caudex-OFL.txt" : "metamorphous-OFL.txt";
                using var notice = typeof(QuestTypography).Assembly.GetManifestResourceStream("QuestStyle." + license)!;
                var noticePath = Path.Combine(directory, license);
                if (!File.Exists(noticePath))
                {
                    var candidate = noticePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    using (var output = File.Create(candidate)) notice.CopyTo(output);
                    File.Move(candidate, noticePath, true);
                }
                // File-backed private registration works in both framework-dependent tests and the bundled runtime.
                if (AddFontResourceEx(path, 0x10, IntPtr.Zero) == 0) // FR_PRIVATE: no system installation.
                    throw new InvalidOperationException("The embedded quest font could not be loaded: " + name);
                (name.StartsWith("Caudex", StringComparison.Ordinal) ? bodyFonts : headingFonts).AddFontFile(path);
            }
            Body = bodyFonts.Families.Single(f => f.Name == "Caudex");
            Heading = headingFonts.Families.Single(f => f.Name == "Metamorphous");
        }
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int AddFontResourceEx(string path, uint flags, IntPtr reserved);
}
