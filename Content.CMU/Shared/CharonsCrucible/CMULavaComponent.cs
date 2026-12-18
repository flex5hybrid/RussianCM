using Content.Shared.Whitelist;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>
/// Molten lava from LV-376 (cmss13-devs/cmss13#12741). Wading into it hisses, burns and can
/// briefly trap the victim. Damage and ignition come from the tile's DamageOverTime and
/// RMCIgniteOnCollide; this component adds the entry feedback and the chance to get stuck.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMULavaComponent : Component
{
    [DataField]
    public SoundSpecifier? BurnSound = new SoundPathSpecifier("/Audio/CMU14/CharonsCrucible/Ambience/lava_burn.ogg",
        AudioParams.Default.WithVolume(-3f).WithVariation(0.1f));

    [DataField]
    public LocId BurnPopup = "cmu-charons-crucible-lava-burn";

    /// <summary>
    /// Chance of only being warned about the drag of the lava. Rolled before <see cref="StuckChance"/>.
    /// </summary>
    [DataField]
    public float WarnChance = 0.1f;

    [DataField]
    public LocId WarnPopup = "cmu-charons-crucible-lava-slow";

    [DataField]
    public float StuckChance = 0.4f;

    [DataField]
    public LocId StuckPopup = "cmu-charons-crucible-lava-stuck";

    /// <summary>
    /// How long a stuck victim is rooted in place. CM13 adds 10 deciseconds to the next move delay.
    /// </summary>
    [DataField]
    public TimeSpan StuckTime = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Anchored entities on the same tile that make the lava safe to cross (catwalks).
    /// </summary>
    [DataField]
    public EntityWhitelist? Cover;

    /// <summary>
    /// How long an item left in the lava burns before it's gone. CM13 has no item burning; this is CMU's,
    /// modelled on acid melting items.
    /// </summary>
    [DataField]
    public TimeSpan ItemBurnTime = TimeSpan.FromSeconds(6);

    [DataField]
    public EntProtoId ItemBurnEffect = "CMUEffectLavaItemBurning";

    [DataField]
    public LocId ItemIgnitePopup = "cmu-charons-crucible-lava-item-ignite";

    [DataField]
    public LocId ItemMeltPopup = "cmu-charons-crucible-lava-item-melt";
}
