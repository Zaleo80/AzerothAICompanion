using AzerothAICompanion.Bridge;
using AzerothAICompanion.Core;
using System.Text.Json;

namespace AzerothAICompanion.Tests;

public sealed class ModelSettingsTests
{
    [Fact]
    public void EmbeddedChatSettingsFitWithoutGameControlsOrScrolling()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var shell = new System.Windows.Forms.Form
                    { ClientSize = new(1100, 900), Opacity = 0, ShowInTaskbar = false };
                shell.Show();
                using var form = new SettingsDialog(new BridgeSettings { CodexExecutable = Environment.ProcessPath! },
                    new ChatGptAdvisorTests.FakeRpc());
                _ = form.ShowInsideAsync(shell);
                Assert.Empty(form.Controls.Find("AdvancedConnection", true));
                Assert.Equal(System.Drawing.Point.Empty, form.Location);
                var viewport = Assert.IsType<System.Windows.Forms.Panel>(form.Parent);
                Assert.False(viewport.VerticalScroll.Visible);
                Assert.False(viewport.HorizontalScroll.Visible);
                var layout = Assert.IsType<System.Windows.Forms.TableLayoutPanel>(form.Controls[0]);
                Assert.False(layout.VerticalScroll.Visible);
                Assert.False(layout.HorizontalScroll.Visible);
                form.Close();
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        Assert.Null(failure);
    }

    [Fact]
    public void FormerDefaultsMigrateOnceAndCanBeSelectedExplicitlyAfterwards()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "Settings.json");
            File.WriteAllText(path, """{"model":"gpt-6.1-terra","navigationModel":"gpt-6.2-sol"}""");
            var migrated = BridgeSettings.Load(path);
            Assert.Equal("auto", migrated.Model);
            Assert.Equal("auto", migrated.NavigationModel);
            (migrated with { Model = "gpt-6.1-terra", NavigationModel = "gpt-6.2-sol" }).Save(path);
            Assert.Equal("gpt-6.1-terra", BridgeSettings.Load(path).Model);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void SettingsSaveButtonKeepsTheTwoModelSelectionsIndependent()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new SettingsDialog(new BridgeSettings { CodexExecutable = Environment.ProcessPath! }, new ChatGptAdvisorTests.FakeRpc()) { Opacity = 0, ShowInTaskbar = false };
                static IEnumerable<System.Windows.Forms.Control> Descendants(System.Windows.Forms.Control parent) =>
                    parent.Controls.Cast<System.Windows.Forms.Control>().SelectMany(child => Descendants(child).Prepend(child));
                form.Shown += (_, _) =>
                {
                    var controls = Descendants(form).ToList();
                    var pickers = controls.OfType<System.Windows.Forms.ComboBox>().ToArray();
                    var boxes = pickers.Where(box => !box.Name.EndsWith("Effort")).ToArray();
                    var advice = pickers.Single(box => box.Name == "AdviceEffort");
                    var navigation = pickers.Single(box => box.Name == "NavigationEffort");
                    Assert.Equal("Auto", advice.Text);
                    Assert.Equal("Auto", navigation.Text);
                    Assert.Equal(2, boxes.Length);
                    Assert.All(boxes, box => {
                        Assert.Equal(System.Windows.Forms.ComboBoxStyle.DropDownList, box.DropDownStyle);
                        Assert.Equal("Automatic (gpt-6.2-sol)", box.Text);
                    });
                    Assert.DoesNotContain(controls.OfType<System.Windows.Forms.TextBox>(), box => box.UseSystemPasswordChar);
                    Assert.Contains(controls.OfType<System.Windows.Forms.Label>(), label => label.Text.Contains("ChatGPT subscription"));
                    advice.SelectedItem = "low";
                    boxes[0].SelectedItem = "gpt-6.1-terra";
                    boxes[1].SelectedItem = "gpt-6.2-sol";
                    Assert.Equal("Auto", advice.Text);
                    advice.SelectedItem = "high";
                    navigation.SelectedItem = "low";
                    controls.OfType<System.Windows.Forms.Button>().Single(button => button.Text == "Save settings").PerformClick();
                    form.Close();
                };
                System.Windows.Forms.Application.Run(form);
                Assert.Equal("high", form.Settings.AdviceEffort);
                Assert.Equal("low", form.Settings.NavigationEffort);
                Assert.Equal("gpt-6.1-terra", form.Settings.Model);
                Assert.Equal("gpt-6.2-sol", form.Settings.NavigationModel);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        Assert.Null(failure);
    }

    [Theory]
    [InlineData("openai-api", false, true)]
    [InlineData("gemini-api", false, false)]
    [InlineData("openai-api", true, false)]
    [InlineData("gemini-api", true, true)]
    [InlineData("unknown-provider", true, true)]
    public void MigrationRemovesRetiredSelectionAndAppliesSubscriptionDefaultsOnce(string provider, bool hasDefaultsVersion, bool consent)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "Settings.json");
        try
        {
            var json = JsonSerializer.SerializeToNode(new BridgeSettings
            {
                Model = "previous-model", NavigationModel = "previous-navigation", StateDirectory = directory,
                AuthenticationDirectory = Path.Combine(directory, "existing-profile"), GameDirectory = "existing-game",
                AutomaticAdvice = consent, EnableVisualContextImport = consent, EnableVisualLocationCapture = consent
            }, Protocol.Json)!.AsObject();
            json["authentication"] = provider;
            foreach (var key in new[] { "automaticAdvice", "enableVisualContextImport", "enableVisualLocationCapture" })
                json[key] = consent;
            if (hasDefaultsVersion) json["modelDefaultsVersion"] = 1;
            else json.Remove("navigationModel");
            File.WriteAllText(path, json.ToJsonString());
            var settings = BridgeSettings.Load(path);
            Assert.True(settings.AutomaticAdvice);
            Assert.True(settings.EnableVisualContextImport);
            Assert.True(settings.EnableVisualLocationCapture);
            Assert.Equal(Path.Combine(directory, "existing-profile"), settings.AuthenticationDirectory);
            Assert.Equal("existing-game", settings.GameDirectory);
            Assert.Equal(directory, settings.StateDirectory);
            Assert.Equal("auto", settings.Model);
            Assert.Equal("auto", settings.NavigationModel);
            Assert.False(JsonDocument.Parse(File.ReadAllText(path)).RootElement.TryGetProperty("authentication", out _));
            (settings with { Model = "chosen-advice", NavigationModel = "chosen-navigation" }).Save(path);
            var reloaded = BridgeSettings.Load(path);
            Assert.Equal("chosen-advice", reloaded.Model);
            Assert.Equal("chosen-navigation", reloaded.NavigationModel);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void ExistingSubscriptionModelChoicesSurviveRemovalOfTheLegacySelector(bool legacySelector, bool hasDefaultsVersion)
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "Settings.json");
            var json = JsonSerializer.SerializeToNode(new BridgeSettings
                { Model = "chosen-advice", NavigationModel = "chosen-navigation", StateDirectory = directory }, Protocol.Json)!.AsObject();
            if (legacySelector) json["authentication"] = "chatgpt";
            if (hasDefaultsVersion) json["modelDefaultsVersion"] = 1;
            json["enableVisualContextImport"] = false;
            File.WriteAllText(path, json.ToJsonString());
            var settings = BridgeSettings.Load(path);
            Assert.Equal("chosen-advice", settings.Model);
            Assert.Equal("chosen-navigation", settings.NavigationModel);
            Assert.False(JsonDocument.Parse(File.ReadAllText(path)).RootElement.TryGetProperty("authentication", out _));
            var migrated = File.ReadAllText(path);
            Assert.DoesNotContain("modelDefaultsVersion", migrated);
            Assert.DoesNotContain("enableVisualContextImport", migrated);
            Assert.Equal("chosen-advice", BridgeSettings.Load(path).Model);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SettingsSaveEnablesCompanionAndRemovesRetiredChoices(bool capture, bool import)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                using var form = new SettingsDialog(new BridgeSettings
                {
                    EnableVisualLocationCapture = capture, EnableVisualContextImport = import
                }) { Opacity = 0, ShowInTaskbar = false };
                static IEnumerable<System.Windows.Forms.Control> Descendants(System.Windows.Forms.Control parent) =>
                    parent.Controls.Cast<System.Windows.Forms.Control>().SelectMany(child => Descendants(child).Prepend(child));
                form.Shown += (_, _) =>
                {
                    Descendants(form).OfType<System.Windows.Forms.Button>().Single(button => button.Text == "Save settings").PerformClick();
                    form.Close();
                };
                System.Windows.Forms.Application.Run(form);
                Assert.True(form.Settings.EnableVisualLocationCapture);
                Assert.True(form.Settings.EnableVisualContextImport);
                Assert.True(form.Settings.AutomaticAdvice);
            }
            catch (Exception error) { failure = error; }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)));
        Assert.Null(failure);
    }
}
