using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

[CollectionDefinition("Subscription process environment", DisableParallelization = true)]
public sealed class SubscriptionProcessEnvironmentCollection;

[Collection("Subscription process environment")]
public sealed class SubscriptionIdentityTests
{
    [Theory]
    [InlineData("codex_chatgpt_desktop")]
    [InlineData("codex_vscode")]
    [InlineData(null)]
    public void HelperDoesNotInheritAnOriginatorThatOverridesItsOwnClientIdentity(string? parentIdentity)
    {
        const string variable = "CODEX_INTERNAL_ORIGINATOR_OVERRIDE";
        var original = Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable, parentIdentity);
            var info = CodexRpcClient.StartInfo("codex-app-server.exe", Path.GetTempPath());

            Assert.False(info.Environment.ContainsKey(variable));
            Assert.Equal(parentIdentity, Environment.GetEnvironmentVariable(variable));
            Assert.EndsWith("codex-auth", info.Environment["CODEX_HOME"]);
            Assert.Contains("cli_auth_credentials_store=\"keyring\"", info.ArgumentList);
        }
        finally { Environment.SetEnvironmentVariable(variable, original); }
    }
}
