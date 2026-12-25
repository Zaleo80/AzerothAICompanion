using System.Text.Json.Nodes;
using System.Windows.Forms;
using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;
public sealed class PortableRegressionTests
{
    [Theory]
    [InlineData(null, false, true)]
    [InlineData(null, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    public void ExistingSettingsOnlySkipTheGuideWithEvidenceOfCompletedSetup(
        bool? setupCompleted, bool hasProfile, bool needsGuide)
    {
        var root = Path.Combine(Path.GetTempPath(), "installation-settings-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "Settings.json");
            if (setupCompleted is null)
                File.WriteAllText(path, "{}");
            else
                new BridgeSettings { StateDirectory = root, InstallationSetupCompleted = setupCompleted }.Save(path);

            var settings = BridgeSettings.Load(path);
            Assert.Equal(needsGuide, settings.NeedsInstallationSetup(hasProfile));
            (settings with { InstallationSetupCompleted = true }).Save(path);
            Assert.False(BridgeSettings.Load(path).NeedsInstallationSetup(hasProfiles: false));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void GuidedInstallationWaitsForAnImportedCharacterAfterExplicitLoginInstallAndLaunch(bool useForever, bool useRetail)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var root = Path.Combine(Path.GetTempPath(), "installation-" + Guid.NewGuid().ToString("N"));
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, true);
                var game = Directory.CreateDirectory(Path.Combine(root, "_forever_")).FullName;
                File.WriteAllText(Path.Combine(game, ".flavor.info"), "wowf");
                var retail = Directory.CreateDirectory(Path.Combine(root, "_retail_")).FullName;
                File.WriteAllText(Path.Combine(retail, ".flavor.info"), "wow");
                File.WriteAllText(Path.Combine(retail, "Wow.exe"), "");
                File.WriteAllText(Path.Combine(game, "Wow.exe"), "");
                var toc = Path.Combine(game, "Interface", "AddOns", "AzerothAICompanion_Collector", "AzerothAICompanion_Collector.toc");
                var settings = new BridgeSettings { GameDirectory = game, StateDirectory = root, CodexExecutable = Environment.ProcessPath! };
                var rpc = new FakeRpc { SearchAvailable = false };
                var launches = 0;
                Uri? opened = null;
                string? imported = null;
                BridgeSettings? saved = null;
                using var form = new InstallationWizard(settings, value => saved = value, () => imported,
                    () => rpc, url => opened = url, () => launches++, games: []) { Opacity = 0, ShowInTaskbar = false };
                var next = (Button)form.Controls.Find("SetupNext", true).Single();
                var heading = (Label)form.Controls.Find("SetupHeading", true).Single();
                var pages = new List<string>();
                using var timer = new System.Windows.Forms.Timer { Interval = 60 };
                var start = DateTime.UtcNow;
                var waited = 0;
                timer.Tick += (_, _) =>
                {
                    try
                    {
                        if (DateTime.UtcNow - start > TimeSpan.FromSeconds(15)) throw new TimeoutException(heading.Text);
                        if (!next.Enabled) return;
                        if (next.Text == "Check again")
                        {
                            Assert.Contains("Web search is unavailable", form.Controls.Find("SetupStatus", true).Single().Text);
                            Assert.False(File.Exists(toc));
                            Assert.False(rpc.SearchAvailable);
                            rpc.SearchAvailable = true;
                            next.PerformClick();
                            return;
                        }
                        if (!next.Visible && ++waited > 1)
                        {
                            if (waited >= 12) imported = "first";
                            return;
                        }
                        pages.Add(heading.Text);
                        if (pages.Count == 1)
                        {
                            var choice = (CheckBox)form.Controls.Find("SetupRetail", true).Single();
                            var first = (CheckBox)form.Controls.Find("SetupForever", true).Single();
                            Assert.True(choice.Visible && choice.Checked && first.Checked);
                            Assert.Contains(retail, form.Controls.Find("SetupStatus", true).Single().Text);
                            first.Checked = choice.Checked = false;
                            Assert.False(next.Enabled);
                            first.Checked = useForever;
                            choice.Checked = useRetail;
                        }
                        if (pages.Count == 3)
                        {
                            Assert.Equal(useForever ? game : retail, saved?.GameDirectory);
                            Assert.Contains("entire strip visible", form.Controls.Find("SetupInstructions", true).Single().Text);
                            Assert.Equal(useForever, ((CheckBox)form.Controls.Find("SetupForever", true).Single()).Checked);
                            Assert.Equal(useRetail, ((CheckBox)form.Controls.Find("SetupRetail", true).Single()).Checked);
                            if (useForever && useRetail) Assert.Contains("both", next.Text);
                        }
                        if (!next.Visible)
                        {
                            var tips = (Label)form.Controls.Find("SetupInstructions", true).Single();
                            var reload = (Label)form.Controls.Find("SetupReload", true).Single();
                            Assert.Contains("recipe list", tips.Text);
                            Assert.Contains("bank", tips.Text);
                            Assert.Contains("Flight Map", tips.Text);
                            Assert.Contains("skip", tips.Text);
                            Assert.True(reload.Visible && reload.Top >= tips.Bottom);
                            Assert.Equal("/acc update", reload.Text);
                            Assert.True(reload.Bottom <= reload.Parent!.ClientSize.Height);
                        }
                        var actions = next.Parent!.Controls.OfType<Button>().Where(button => button.Visible).ToList();
                        Assert.Single(actions.Select(button => button.Height).Distinct());
                        if (next.Visible)
                        {
                            Assert.Equal(WowTheme.Gold, next.BackColor);
                            Assert.All(actions.Where(button => button != next), button => Assert.NotEqual(next.BackColor, button.BackColor));
                        }
                        if (Environment.GetEnvironmentVariable("AZEROTHAICOMPANION_ONBOARDING_PREVIEW") is { } folder)
                        {
                            Directory.CreateDirectory(folder);
                            using var image = new System.Drawing.Bitmap(form.Width, form.Height);
                            form.DrawToBitmap(image, new(System.Drawing.Point.Empty, image.Size));
                            image.Save(Path.Combine(folder, $"install-{pages.Count}.png"));
                        }
                        if (pages.Count <= 3) Assert.False(File.Exists(toc) || BundledAssets.HasAddon(retail));
                        if (pages.Count == 4) { Assert.Equal(useForever, File.Exists(toc)); Assert.Equal(0, launches); }
                        if (next.Visible) next.PerformClick();
                    }
                    catch (Exception error) { failure = error; timer.Stop(); form.Close(); }
                };
                timer.Start();
                using var shell = new Form { Opacity = 0, ShowInTaskbar = false, ClientSize = new(1100, 750) };
                shell.Show();
                var setup = form.ShowInsideAsync(shell);
                Assert.False(form.TopLevel);
                Assert.Same(shell, form.TopLevelControl);
                Assert.Empty(shell.OwnedForms);
                while (!setup.IsCompleted && DateTime.UtcNow - start < TimeSpan.FromSeconds(18))
                {
                    Application.DoEvents();
                    Thread.Sleep(5);
                }
                Assert.True(setup.IsCompleted);
                Assert.Empty(shell.Dialogs());
                var result = setup.GetAwaiter().GetResult();
                timer.Stop();
                if (failure is not null) return;
                Assert.Equal(DialogResult.OK, result);
                Assert.Equal(5, pages.Count);
                Assert.True(rpc.SearchAvailable);
                Assert.Single(rpc.Methods, method => method == "account/login/start");
                Assert.Contains("model/list", rpc.Methods);
                Assert.DoesNotContain("turn/start", rpc.Methods);
                Assert.Contains("Waiting for your character", pages.Last());
                Assert.Equal("first", form.CharacterId);
                Assert.Equal("auth.openai.com", opened?.Host);
                Assert.Equal(1, launches);
                Assert.Equal(useForever ? game : retail, saved?.GameDirectory);
                Assert.Equal(useRetail, BundledAssets.HasAddon(retail));
                if (useRetail) Assert.Equal(retail, saved!.GameFolders["Retail"]);
                if (useForever) Assert.Equal(game, saved!.GameFolders["Forever"]);
            }
            catch (Exception error) { failure = error; }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(25)));
        Assert.Null(failure);
    }

    [Fact]
    public void RunningExecutableLeasePreventsRenameAndOverwriteUntilReleased()
    {
        var root = Path.Combine(Path.GetTempPath(), "AzerothAICompanion-lease-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "AzerothAICompanion.exe");
        var moved = Path.Combine(root, "old.exe");
        File.WriteAllText(path, "test bundle");
        try
        {
            using (ExecutableLease.Acquire(path))
            {
                Assert.Throws<IOException>(() => File.Move(path, moved));
                Assert.Throws<IOException>(() => File.WriteAllText(path, "replacement"));
                Assert.Equal("test bundle", File.ReadAllText(path));
            }
            File.Move(path, moved);
            Assert.Equal("test bundle", File.ReadAllText(moved));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void SignInButtonInvokesManagedOAuthAndOpensReturnedBrowserUrl()
    {
        var rpc = new FakeRpc();
        Uri? opened = null;
        var status = RunButton(rpc, "Sign in with ChatGPT", "Signed in with ChatGPT subscription", url => opened = url);
        Assert.Contains("Signed in with ChatGPT subscription", status);
        Assert.NotNull(opened);
        Assert.Equal("auth.openai.com", opened!.Host);
        Assert.Contains("account/login/start", rpc.Methods);
    }

    [Fact]
    public void CheckAccountButtonShowsSignedOutWithoutOpeningBrowser()
    {
        var rpc = new FakeRpc();
        var status = RunButton(rpc, "Check account", "Signed out.", _ => throw new InvalidOperationException("Browser should not open."));
        Assert.Contains("Signed out", status);
        Assert.DoesNotContain("account/login/start", rpc.Methods);
    }

    [Theory]
    [InlineData(true, "Signed in with ChatGPT subscription")]
    [InlineData(false, "Sign-in was not completed")]
    public void SwitchAccountWaitsForItsOwnBrowserLoginEvenWhenAlreadySignedIn(bool success, string expected)
    {
        var rpc = new FakeRpc { SignedIn = true, LoginSuccess = success };
        Uri? opened = null;
        var status = RunButton(rpc, "Switch account", expected, url => opened = url);
        Assert.StartsWith(expected, status);
        Assert.Equal("auth.openai.com", opened?.Host);
        Assert.Equal(success ? new[] { "account/login/start", "account/read", "modelProvider/capabilities/read", "model/list" }
            : new[] { "account/login/start" }, rpc.Methods.SkipWhile(method => method != "account/login/start"));
    }

    [Fact]
    public void SwitchAccountCancelsPendingLoginWhenBrowserCannotOpen()
    {
        var rpc = new FakeRpc { SignedIn = true, Pending = true };
        RunButton(rpc, "Switch account", "Account check failed", _ => throw new InvalidOperationException());
        Assert.Equal(new[] { "account/read", "modelProvider/capabilities/read", "model/list", "account/login/start", "account/login/cancel" }, rpc.Methods);
        Assert.Equal("current", rpc.CancelledLogin);
    }

    private static string RunButton(FakeRpc rpc, string caption, string expected, Action<Uri> browser)
    {
        Exception? failure = null;
        string result = "";
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new SettingsDialog(new BridgeSettings { CodexExecutable = Environment.ProcessPath! },
                    rpc, browser) { Opacity = 0, ShowInTaskbar = false };
                static IEnumerable<Control> Descendants(Control parent) =>
                    parent.Controls.Cast<Control>().SelectMany(child => Descendants(child).Prepend(child));
                var button = Descendants(form).OfType<Button>().Single(b => b.Text == caption);
                using var timer = new System.Windows.Forms.Timer { Interval = 25 };
                var started = DateTime.UtcNow;
                timer.Tick += (_, _) =>
                {
                    var status = Descendants(form).OfType<Label>().Select(l => l.Text).FirstOrDefault(text =>
                        text.StartsWith(expected, StringComparison.Ordinal));
                    if (status is not null) { result = status; form.Close(); }
                    else if (DateTime.UtcNow - started > TimeSpan.FromSeconds(10))
                    {
                        failure = new TimeoutException("Settings account button did not finish."); form.Close();
                    }
                };
                form.Shown += (_, _) => { timer.Start(); button.PerformClick(); };
                Application.Run(form);
                Assert.True(button.IsDisposed || !form.Visible);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "Account button test did not stop.");
        Assert.Null(failure);
        return result;
    }

    private sealed class FakeRpc : ICodexRpc
    {
        public List<string> Methods { get; } = [];
        public bool Pending { get; init; }
        public string? CancelledLogin { get; private set; }
        public bool SignedIn { get; set; }
        public bool SearchAvailable { get; set; } = true;
        public bool LoginSuccess { get; init; } = true;
        private readonly CodexNotifications events = new();
        public CodexNotificationSubscription SubscribeAccountNotifications() => events.Subscribe(null);
        public Task<JsonObject> RequestAsync(string method, object parameters, CancellationToken token)
        {
            Methods.Add(method);
            if (method == "account/read")
                return Task.FromResult(new JsonObject { ["account"] = new JsonObject { ["type"] = SignedIn ? "chatgpt" : "signedOut" } });
            if (method == "modelProvider/capabilities/read") return Task.FromResult(new JsonObject { ["webSearch"] = SearchAvailable });
            if (method == "model/list") return Task.FromResult(JsonNode.Parse("""{"data":[{"model":"fixture"},{"model":"another-model"}]}""")!.AsObject());
            if (method == "account/login/cancel")
            {
                CancelledLogin = System.Text.Json.JsonSerializer.SerializeToNode(parameters)?["loginId"]?.GetValue<string>();
                return Task.FromResult(new JsonObject());
            }
            if (method == "account/login/start")
            {
                void Complete(string id, bool success) => events.Publish(new JsonObject
                {
                    ["method"] = "account/login/completed",
                    ["params"] = new JsonObject { ["loginId"] = id, ["success"] = success }
                });
                Complete("unrelated", !LoginSuccess);
                if (!Pending)
                {
                    SignedIn |= LoginSuccess;
                    Complete("current", LoginSuccess);
                }
                return Task.FromResult(new JsonObject { ["type"] = "chatgpt", ["loginId"] = "current", ["authUrl"] = "https://auth.openai.com/authorize?test=1" });
            }
            throw new NotSupportedException(method);
        }
        public IAsyncEnumerable<JsonObject> Notifications(CancellationToken token) => throw new NotSupportedException();
    }
}
