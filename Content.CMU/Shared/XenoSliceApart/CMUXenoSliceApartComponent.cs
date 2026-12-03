using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.XenoSliceApart;

/// <summary>
/// A xeno's slash or tail stab breaks this apart in one hit, running its Destructible behaviours (so it still drops
/// its materials), like CM13's metal ore boxes and containers (/obj/structure/ore_box/alt/attack_alien).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUXenoSliceApartComponent : Component
{
    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/_RMC14/Structures/metalhit.ogg");

    [DataField]
    public LocId Popup = "cmu-xeno-slice-apart";
}
