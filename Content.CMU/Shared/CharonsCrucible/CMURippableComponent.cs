using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>
/// Cloth decoration (ruined banners) that any blade tears down in one stroke.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMURippableComponent : Component
{
    [DataField]
    public SoundSpecifier? Sound = new SoundPathSpecifier("/Audio/CMU14/Effects/cloth_rip.ogg",
        AudioParams.Default.WithVolume(-4f).WithVariation(0.1f));

    [DataField]
    public LocId Popup = "cmu-charons-crucible-rip";
}
