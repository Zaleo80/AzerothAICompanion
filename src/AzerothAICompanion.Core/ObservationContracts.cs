namespace AzerothAICompanion.Core;

public interface ICharacterStore
{
    Task<CharacterState?> LoadAsync(string characterId, CancellationToken cancellationToken);
    Task SaveAsync(CharacterState state, CancellationToken cancellationToken);
}

public interface IAdvisor
{
    bool Available => true;
    Task<Recommendation> RecommendAsync(CharacterState context, ContextUpdate update,
        CancellationToken cancellationToken);
}

public interface INavigationRepairPolicy
{
    bool CanRepairNavigation(bool automatic);
}
