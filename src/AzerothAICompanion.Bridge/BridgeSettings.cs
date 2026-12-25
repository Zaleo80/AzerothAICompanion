using System.Text.Json;
using AzerothAICompanion.Core;
namespace AzerothAICompanion.Bridge;
internal sealed record BridgeSettings
{
    public string SavedVariablesPath { get; init; } = "";
    public string GameDirectory { get; init; } = "";
    public bool? InstallationSetupCompleted { get; init; }
    // Older settings have no completion flag. A finished character profile is evidence of prior setup.
    internal bool NeedsInstallationSetup(bool hasProfiles) => !(InstallationSetupCompleted ?? hasProfiles);
    public Dictionary<string, string> GameFolders { get; init; } = new();
    public Dictionary<string, string> AccountFiles { get; init; } = new();
    internal BridgeSettings WithGame(string path, string export)
    {
        var folders = new Dictionary<string, string>(GameFolders);
        var accounts = new Dictionary<string, string>(AccountFiles);
        void Remember(string folder, string file)
        {
            if (BundledAssets.Product(folder) is not { } product) return;
            folders[product] = folder;
            accounts[product] = file;
        }
        Remember(GameDirectory, SavedVariablesPath);
        Remember(path, export);
        return this with { GameDirectory = path, SavedVariablesPath = export, GameFolders = folders, AccountFiles = accounts };
    }
    internal bool Matches(ObservationExport export)
    {
        if (GameDirectory.Length > 0 && !MatchesId(export.CharacterId, BundledAssets.Product(GameDirectory))) return false;
        if (export.IsPartialChange && !export.Sections.ContainsKey("client")) return true;
        var client = export.Sections.GetValueOrDefault("client")?.Data;
        if (export.IsPartialChange && GameProduct.RetailId(export.CharacterId))
            return client?["flavor"]?.ToString() == "Retail";
        return GameProduct.Valid(export.CharacterId, client, export.Sections.GetValueOrDefault("character")?.Data);
    }
    internal static bool MatchesId(string id, string? product) => product == (GameProduct.RetailId(id) ? "Retail" : "Forever");
    public int ModelSelectionVersion => 1;
    public string Model { get; init; } = SubscriptionModels.Automatic;
    public string AdviceEffort { get; init; } = SubscriptionModels.Automatic;
    public string NavigationEffort { get; init; } = SubscriptionModels.Automatic;
    public string NavigationModel { get; init; } = SubscriptionModels.Automatic;
    public string CodexExecutable { get; init; } = "";
    public string AuthenticationDirectory { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public string CodexWorkspace => Path.Combine(AuthenticationDirectory.Length > 0 ? AuthenticationDirectory : StateDirectory, "codex-workspace");
    // Runtime gates for isolated receivers and workers. Production always enables all three.
    internal bool AutomaticAdvice { get; init; }
    internal bool EnableVisualLocationCapture { get; init; }
    internal bool EnableVisualContextImport { get; init; }
    public string StateDirectory { get; init; } = Path.Combine(AppContext.BaseDirectory, "Data");
    internal BridgeSettings WithCompanionEnabled() => this with
        { AutomaticAdvice = true, EnableVisualLocationCapture = true, EnableVisualContextImport = true };
    public static BridgeSettings Load(string path)
    {
        if (!File.Exists(path)) return new BridgeSettings().WithCompanionEnabled();
        var json = File.ReadAllText(path);
        var settings = JsonSerializer.Deserialize<BridgeSettings>(json, Protocol.Json)
            ?? throw new InvalidOperationException("Invalid application settings.");
        settings = settings.WithCompanionEnabled();
        using var document = JsonDocument.Parse(json);
        var retiredProvider = document.RootElement.TryGetProperty("authentication", out var authentication)
            && authentication.GetString() != "chatgpt";
        var oldDefaults = !document.RootElement.TryGetProperty("modelSelectionVersion", out _)
            && settings is { Model: "gpt-6.1-terra", NavigationModel: "gpt-6.2-sol" };
        if (retiredProvider || oldDefaults)
        {
            // Replace the former bundled pair once, without reinterpreting later manual selections.
            settings = settings with { Model = SubscriptionModels.Automatic, NavigationModel = SubscriptionModels.Automatic };
            settings.Save(path);
        }
        else if (document.RootElement.EnumerateObject().Any(property => property.Name is
            "authentication" or "modelDefaultsVersion" or "allowContextSharing" or "automaticAdvice"
            or "enableVisualLocationCapture" or "enableVisualContextImport" or "inboxPath")) settings.Save(path);
        return settings;
    }
    public void Save(string path)
    {
        Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(this, new JsonSerializerOptions(Protocol.Json) { WriteIndented = true }));
        File.Move(path + ".tmp", path, true);
    }
    public void Validate()
    {
        if (!Path.IsPathFullyQualified(StateDirectory) || string.IsNullOrWhiteSpace(Model) || string.IsNullOrWhiteSpace(NavigationModel))
            throw new InvalidOperationException("Choose a data folder and ChatGPT models.");
        if (SavedVariablesPath.Length > 0 && (!Path.IsPathFullyQualified(SavedVariablesPath)
            || !BundledAssets.IsExport(SavedVariablesPath)))
            throw new InvalidOperationException("Select the collector export file, or leave it empty for general chat.");
    }
}
