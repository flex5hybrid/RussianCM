using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Intel;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUUndercoverIdentityComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Undercover;
}

public static class CMUUndercoverIdentity
{
    public static bool IsUndercover(this IEntityManager entities, EntityUid wearer)
    {
        return entities.TryGetComponent<CMUUndercoverIdentityComponent>(wearer, out var identity)
            && identity.Undercover;
    }
}
