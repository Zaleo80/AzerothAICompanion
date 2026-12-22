using AIAssistant.Core;

namespace AIAssistant.Tests;

public sealed class ExchangeTests
{
    [Theory]
    [InlineData("AIAssistantExport = \"{\\\"question\\\":\\\"hello\\\"}\"", "{\"question\":\"hello\"}")]
    [InlineData("AIAssistantExport = \"caf\\195\\169\"", "café")]
    [InlineData("AIAssistantExport = \"日本語 🧝\"", "日本語 🧝")]
    public void ReadsSerializedStringsWithoutExecutingLua(string lua, string expected) => Assert.Equal(expected, LuaExchange.ReadExport(lua));

    [Theory]
    [InlineData("AIAssistantExport = os.execute('unsafe')")]
    [InlineData("AIAssistantExport = \"unfinished")]
    [InlineData("AIAssistantExport = \"\\999\"")]
    public void RejectsExecutableOrIncompleteExports(string lua) => Assert.Throws<ProtocolException>(() => LuaExchange.ReadExport(lua));

}
