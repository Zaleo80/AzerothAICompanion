using AzerothAICompanion.Core;

namespace AzerothAICompanion.Tests;

public sealed class ExchangeTests
{
    [Theory]
    [InlineData("AzerothAICompanionExport = \"{\\\"question\\\":\\\"hello\\\"}\"", "{\"question\":\"hello\"}")]
    [InlineData("AzerothAICompanionExport = \"caf\\195\\169\"", "café")]
    [InlineData("AzerothAICompanionExport = \"日本語 🧝\"", "日本語 🧝")]
    public void ReadsSerializedStringsWithoutExecutingLua(string lua, string expected) => Assert.Equal(expected, LuaExchange.ReadExport(lua));

    [Theory]
    [InlineData("AzerothAICompanionExport = os.execute('unsafe')")]
    [InlineData("AzerothAICompanionExport = \"unfinished")]
    [InlineData("AzerothAICompanionExport = \"\\999\"")]
    public void RejectsExecutableOrIncompleteExports(string lua) => Assert.Throws<ProtocolException>(() => LuaExchange.ReadExport(lua));

}
