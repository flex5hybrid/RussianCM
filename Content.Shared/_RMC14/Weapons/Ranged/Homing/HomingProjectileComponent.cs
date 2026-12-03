using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Weapons.Ranged.Homing;

// CMU14: [RegisterComponent, NetworkedComponent, AutoGenerateComponentState()]
[RegisterComponent, NetworkedComponent]
public sealed partial class HomingProjectileComponent : Component
{
    /// <summary>
    ///     The target of the homing projectile.
    /// </summary>
    // CMU14: [DataField, AutoNetworkedField]
    [DataField]
    public EntityUid Target;

    /// <summary>
    ///     The speed of the homing projectile.
    /// </summary>
    // CMU14: [DataField, AutoNetworkedField]
    [DataField]
    public float ProjectileSpeed = 62;
}
