using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.StabFragile;

/// <summary>
/// Destroyed outright by stabbing it with a blade (a weapon that deals slash or piercing damage), like CM13's
/// strange black goo containers (/obj/structure/blackgoocontainer/attackby).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUStabFragileComponent : Component
{
    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/_RMC14/Xeno/burrowoff.ogg",
        AudioParams.Default.WithVolume(-6f).WithVariation(0.05f));

    [DataField]
    public LocId Popup = "cmu-stab-fragile-stab";
}
