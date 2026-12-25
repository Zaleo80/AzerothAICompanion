using System.Collections.Concurrent;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Bridge;

internal sealed partial class BridgeWorker
{
    private volatile Registration? registration;
    private Registration? lastRegistration;
    private bool hadProfiles;
    internal bool HasProfiles => Characters.Values.Any(s => s.CharacterId != ObservationEngine.GeneralChat
        && s.Preferences.Playstyle is not null);
    internal bool AllowDiscovery => registration is not null || !HasProfiles;
    private bool Accepts(string id) => !HasProfiles ||
        Characters.TryGetValue(id, out var state) && state.Preferences.Playstyle is not null;
    internal string[] ReceptionIds() => Characters.Keys.Union(registration?.Candidates.Keys ?? Array.Empty<string>()).ToArray();

    private bool IncludeBaseline(string json, Registration? enrollment)
    {
        try
        {
            var export = ObservationProtocol.Read(json);
            if (!settings.Current.Matches(export)) return false;
            if (Accepts(export.CharacterId)) return true;
            enrollment?.Observe(export);
            return enrollment is not null;
        }
        catch (Exception e) when (e is ProtocolException or System.Text.Json.JsonException) { return false; }
    }

    internal Registration BeginRegistration()
    {
        if (registration is not null) throw new InvalidOperationException("Character setup is already open.");
        return registration = new Registration(this);
    }

    // Only the explicit Add dialog may hold candidates. Saved data supplies a baseline,
    // never the identity of the current player. The receiver supplies that separately.
    internal sealed class Registration(BridgeWorker worker) : IDisposable
    {
        internal readonly ConcurrentDictionary<string,ObservationExport> Candidates = new();
        internal CharacterState? Draft { get; private set; }
        internal RuntimeSettings.VisibleClient? Client => worker.settings.Current.EnableVisualLocationCapture
            ? worker.settings.Visible : null;

        internal void InstallCollector(RuntimeSettings.VisibleClient target)
        {
            if (worker.registration != this || target != Client || !target.Missing || target.Product is null
                || BundledAssets.Product(target.Folder) != target.Product || BundledAssets.HasAddon(target.Folder))
                throw new InvalidOperationException("The visible game or addon changed. Check the game and try again.");
            BundledAssets.InstallAddon(target.Folder, worker.settings.Current.StateDirectory);
        }

        internal void Observe(ObservationExport export)
        {
            if (export.IsPartialChange || !GameProduct.IsPlayer(export.CharacterId)
                || !export.Sections.ContainsKey("character")) return;
            Candidates.AddOrUpdate(export.CharacterId,export,(_,old) => export.ObservedAt >= old.ObservedAt ? export : old);
        }

        internal async Task<CharacterState?> PrepareAsync(string activeId)
        {
            if (worker.registration != this || !Candidates.TryGetValue(activeId,out var candidate)) return null;
            var prior = await worker.engine.ReadAsync(activeId,CancellationToken.None);
            if (prior?.Preferences.Playstyle is not null) return null;
            return Draft = (prior ?? new CharacterState { CharacterId = activeId }) with
            {
                SessionId = candidate.SessionId, Sections = candidate.Sections.Where(p => p.Key is "character" or "client")
                    .ToDictionary(p => p.Key, p => p.Value)
            };
        }

        internal async Task SaveAsync(CharacterPreferences preferences)
        {
            if (worker.registration != this || Draft is null || preferences.Playstyle is null
                || !Candidates.TryGetValue(Draft.CharacterId,out var export) || !worker.settings.Current.Matches(export))
                throw new ProtocolException("Reopen Add new character to confirm the character.");
            preferences.Validate();
            await worker.engine.ImportAsync(export,CancellationToken.None);
            await worker.SaveCharacterPreferencesAsync(Draft.CharacterId,preferences);
        }

        public void Dispose()
        {
            if (worker.registration == this) worker.registration = null;
            Candidates.Clear();
            Draft = null;
        }
    }
}

internal sealed partial class MapForm
{
    private async Task AddCharacterAsync(Func<BridgeWorker.Registration> begin)
    {
        if (setupOpen || this.HasModalPage()) return;
        setupOpen = true;
        try
        {
            using var registration = begin();
            using var dialog = new Form { Text = "Add new character", ClientSize = new(570,340),
                Name = "AddCharacter", Font = new("Segoe UI", 10), StartPosition = FormStartPosition.CenterParent };
            var instructions = new Label { Dock=DockStyle.Fill, Padding=new Padding(18),
                Text="Log in as the character you want to add and keep WoW visible.\r\n\r\n" +
                    FirstCharacterTips.CharacterChecklist };
            var status = new Label { Dock=DockStyle.Bottom, Height=54, Padding=new Padding(18,4,18,4) };
            var buttons = new FlowLayoutPanel { Dock=DockStyle.Bottom, Height=55,
                FlowDirection=FlowDirection.RightToLeft, Padding=new Padding(10,4,10,4) };
            var next = new Button { Name="ConfirmCharacter", Text="Continue", AutoSize=true, Enabled=false };
            var cancel = new Button { Text="Cancel", AutoSize=true, DialogResult=DialogResult.Cancel };
            var install = new Button { Name="InstallCollector", AutoSize=true, Visible=false };
            buttons.Controls.AddRange([next,cancel,install]);
            dialog.CancelButton=cancel;
            dialog.Controls.AddRange([instructions,status,buttons]);
            WowTheme.Apply(dialog);
            using var poll = new System.Windows.Forms.Timer { Interval=300 };
            string? selected=null;
            RuntimeSettings.VisibleClient? offer=null;
            string? installed=null;
            void UpdateCandidate()
            {
                var id = readActiveCharacter?.Invoke();
                selected=null;
                next.Enabled=false;
                var client = registration.Client;
                offer = client is { Product: not null, Missing: true } && installed != client.Folder ? client : null;
                install.Visible=offer is not null;
                if (offer is not null)
                {
                    install.Text="Install " + offer.Product + " addon";
                    status.Text=$"WoW {offer.Product} detected. Install the missing addon here, then restart WoW.";
                    return;
                }
                if (client is { Product: null })
                {
                    status.Text=client.Folder.Length == 0 ? "Keep only the WoW window you want to set up visible."
                        : "Open live WoW Retail or Forever to add a character.";
                    return;
                }
                if (installed is not null && (client is null || client.Folder == installed) && id is null)
                {
                    status.Text="Addon installed. Restart WoW and log back in. Leave this dialog open.";
                    return;
                }
                if (client is not null && gameDirectory is not null &&
                    !client.Folder.Equals(Path.TrimEndingDirectorySeparator(gameDirectory()),StringComparison.OrdinalIgnoreCase))
                {
                    status.Text=$"WoW {client.Product} detected. If the connection does not switch, check the folder and account in WoW → Settings.";
                    return;
                }
                if (id is null)
                    status.Text=client is null ? "Log in and keep WoW visible so the companion can detect your game."
                        : $"WoW {client.Product} detected. Check that the addon is enabled and keep WoW visible.";
                else if (readStates().Any(s=>s.CharacterId==id && s.Preferences.Playstyle is not null))
                    status.Text="This character is already set up. Switch characters or use Preferences.";
                else if (registration.Candidates.TryGetValue(id,out var export))
                {
                    selected=id;
                    status.Text="Detected " + CharacterChoice.From(new() { CharacterId=id, Sections=export.Sections });
                }
                else status.Text="Waiting for character data. If needed, use /acc update in WoW.";
                next.Enabled=selected is not null;
            }
            install.Click += async (_,_) =>
            {
                if (offer is not { } target) return;
                poll.Stop();
                try
                {
                    if (await EmbeddedDialogs.NotifyAsync(dialog,
                        $"Install the Collector for WoW {target.Product} in {target.Folder}?\r\n\r\nNew characters use local export and a visible strip at 2 FPS.",
                        "Install addon", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                    registration.InstallCollector(target);
                    installed=target.Folder;
                }
                catch (Exception error) { await EmbeddedDialogs.NotifyAsync(dialog,error.Message,"Install addon"); }
                finally { if (!dialog.IsDisposed) { UpdateCandidate(); poll.Start(); } }
            };
            poll.Tick += (_,_) => UpdateCandidate();
            next.Click += (_,_) =>
            {
                var previous=selected;
                UpdateCandidate();
                if (selected is null || selected != previous) return;
                poll.Stop();
                dialog.DialogResult=DialogResult.OK;
                dialog.Close();
            };
            UpdateCandidate();
            poll.Start();
            if (await dialog.ShowInsideAsync(this)!=DialogResult.OK || selected is null) return;
            poll.Stop();
            var state=await registration.PrepareAsync(selected);
            if (state is null || selected!=readActiveCharacter?.Invoke())
            {
                await EmbeddedDialogs.NotifyAsync(this,"The active character changed. Open Add new character again.","Add new character");
                return;
            }
            using var wizard=new CharacterOnboardingWizard(state,registration.SaveAsync,
                discussCharacterSetup is null ? null : (text,draft)=>discussCharacterSetup(selected,text,draft),
                readStates().Where(s => GameProduct.Retail(s) == GameProduct.Retail(state)).Select(CharacterChoice.From),gameDirectory?.Invoke());
            if (await wizard.ShowInsideAsync(this)==DialogResult.OK && !IsDisposed) SelectCharacter(selected);
        }
        catch (Exception error)
        {
            if (!IsDisposed) await EmbeddedDialogs.NotifyAsync(this,error.Message,"Add new character");
        }
        finally { setupOpen=false; }
    }
}
