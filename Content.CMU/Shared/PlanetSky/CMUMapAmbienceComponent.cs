using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.PlanetSky;

/// <summary>
/// On a map: its looping background sound. <see cref="Ambience"/> plays everywhere, full outdoors and quieter and
/// muffled indoors; <see cref="Outdoor"/> (wind) only plays near open sky. Both give way to a weather that has a sound
/// of its own and come back when it clears. They run beside the map's weather rather than as one, because setting a
/// weather removes every other.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUMapAmbienceComponent : Component
{
    /// <summary>The map's ambience, heard inside and out.</summary>
    [DataField, AutoNetworkedField]
    public SoundSpecifier? Ambience;

    /// <summary>Heard only outdoors, fading out as you go inside.</summary>
    [DataField, AutoNetworkedField]
    public SoundSpecifier? Outdoor;

    /// <summary>How loud <see cref="Ambience"/> is indoors, as a fraction of outdoors.</summary>
    [DataField, AutoNetworkedField]
    public float IndoorGain = 0.45f;

    /// <summary>Muffling applied to <see cref="Ambience"/> with no open sky nearby.</summary>
    [DataField, AutoNetworkedField]
    public float IndoorOcclusion = 1.5f;
}
