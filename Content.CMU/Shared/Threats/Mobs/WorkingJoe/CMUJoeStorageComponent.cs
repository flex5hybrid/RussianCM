using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     A Synthetic Storage Unit with a Working Joe sealed inside, like CM13's /obj/structure/machinery/cryopod/joe.
///     The Joe is spawned in at map init and steps out when it moves, unzipping its bag; the unit then becomes
///     <see cref="Empty"/>.
/// </summary>
[RegisterComponent]
public sealed partial class CMUJoeStorageComponent : Component
{
    /// <summary>The Joe sealed inside at map init.</summary>
    [DataField(required: true)]
    public EntProtoId Spawn;

    /// <summary>The unit it turns into once the Joe has left, if any.</summary>
    [DataField]
    public EntProtoId? Empty;

    [DataField]
    public string ContainerId = "cmu_joe_storage";

    [DataField]
    public SoundSpecifier? ExitSound = new SoundPathSpecifier("/Audio/Items/zip.ogg", AudioParams.Default.WithVolume(-4));

    [ViewVariables]
    public bool Emptied;
}
