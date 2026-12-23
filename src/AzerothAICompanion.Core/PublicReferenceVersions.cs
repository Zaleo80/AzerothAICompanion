namespace AzerothAICompanion.Core;

/// <summary>Public map versions inform the player; client build changes do not disable local reference data.</summary>
public static class PublicReferenceVersions
{
    private static Version? VersionOf(string? value)=>Version.TryParse(value,out var version)?version:null;
    public static bool CanUse(CharacterState? state,string sourceClient)
    {
        var source=sourceClient.Split('/');
        return !GameProduct.Retail(state) && source.Length==3&&source[0]=="Forever"&&VersionOf(source[1]) is not null
            &&state?.Sections.GetValueOrDefault("client") is {Status:"available",Data:{} client}
            &&client["flavor"]?.ToString()==source[0]&&VersionOf(client["version"]?.ToString()) is not null;
    }
    public static string MapNotice(CharacterState? state,string sourceClient)
    {
        if(!CanUse(state,sourceClient))return "";
        var source=VersionOf(sourceClient.Split('/')[1])!;
        var game=VersionOf(state!.Sections["client"].Data!["version"]!.ToString())!;
        return game.Major==source.Major&&game.Minor==source.Minor?""
            :$"Public map data needs updating · game {game.Major}.{game.Minor}, reference {source.Major}.{source.Minor}";
    }
}
