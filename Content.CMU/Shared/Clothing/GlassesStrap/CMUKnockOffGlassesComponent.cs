using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Clothing.GlassesStrap;

/// <summary>
///     Glasses worn in the eyes slot that an explosion throws off the wearer's face,
///     unless a glasses strap has been attached to them.
///     Goggles, visors, sights and gas masks sit tight and do not get this component.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedCMUGlassesStrapSystem))]
public sealed partial class CMUKnockOffGlassesComponent : Component
{
    /// <summary>
    ///     Whether a glasses strap is attached, which keeps the glasses on through explosions.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Strapped;

    /// <summary>
    ///     Explosion damage the wearer has to take in one blast before the glasses come off.
    /// </summary>
    [DataField]
    public FixedPoint2 MinimumDamage = 10;

    /// <summary>
    ///     Item given back when the strap is taken off the glasses.
    /// </summary>
    [DataField]
    public EntProtoId StrapPrototype = "CMUGlassesStrap";
}
