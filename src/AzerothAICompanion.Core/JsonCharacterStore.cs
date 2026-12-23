using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AzerothAICompanion.Core;

public sealed class JsonCharacterStore(string directory) : ICharacterStore
{
    private string PathFor(string id) => Path.Combine(directory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))) + ".json");

    public async Task<CharacterState?> LoadAsync(string characterId, CancellationToken cancellationToken)
    {
        var path = PathFor(characterId);
        if (!File.Exists(path)) return null;
        await using var stream = File.OpenRead(path);
        var state = await JsonSerializer.DeserializeAsync<CharacterState>(stream, Protocol.Json, cancellationToken)
            ?? throw new ProtocolException("The local context file is empty or damaged.");
        if (state.CharacterId != characterId) throw new ProtocolException("Character identity mismatch.");
        PlayerObjectives.Validate(state);
        state.Preferences.Validate(); StrategicValidation.State(state);
        return CharacterResearch.Separate(ConversationHistory.Separate(state));
    }

    public async Task SaveAsync(CharacterState state, CancellationToken cancellationToken)
    {
        PlayerObjectives.Validate(state);
        state.Preferences.Validate(); StrategicValidation.State(state);
        state = CharacterResearch.Separate(ConversationHistory.Separate(state));
        Directory.CreateDirectory(directory);
        var path = PathFor(state.CharacterId);
        var temporary = path + ".tmp";
        await using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write,
            FileShare.None, 4096, FileOptions.WriteThrough))
        {
            await JsonSerializer.SerializeAsync(stream, state, Protocol.Json, cancellationToken);
            await stream.FlushAsync(cancellationToken);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: true);
    }
}
