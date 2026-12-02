using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Weapons.TwoBore;

/// <summary>
///     CM13's two-bore rifle (/obj/item/weapon/gun/shotgun/double/twobore): brace for recoil first, or the shot
///     flings you back, throws the rifle out of your hands, knocks you down and may break your arm. Bracing lasts
///     until you move, let go of the rifle or fire it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUTwoBoreRecoilComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? BracedBy;

    [DataField]
    public TimeSpan BraceDelay = TimeSpan.FromSeconds(0.5);

    [DataField]
    public EntProtoId BraceActionId = "CMUActionTwoBoreBrace";

    [DataField, AutoNetworkedField]
    public EntityUid? BraceAction;

    /// <summary>Chance an unbraced shot fractures the arm holding the rifle.</summary>
    [DataField]
    public float FractureChance = 0.25f;

    /// <summary>Tiles the shooter is flung back by an unbraced shot, picked between these.</summary>
    [DataField]
    public float UserFlingMin = 2f;

    [DataField]
    public float UserFlingMax = 3f;

    /// <summary>Tiles the rifle flies back out of their hands.</summary>
    [DataField]
    public float GunThrow = 2f;

    [DataField]
    public TimeSpan KnockdownTime = TimeSpan.FromSeconds(2);
}

/// <summary>On the shooter while they're braced, so moving breaks the stance.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUTwoBoreBracedComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Gun;
}

public sealed partial class CMUTwoBoreBraceActionEvent : InstantActionEvent;

[Serializable, NetSerializable]
public sealed partial class CMUTwoBoreBraceDoAfterEvent : SimpleDoAfterEvent;
