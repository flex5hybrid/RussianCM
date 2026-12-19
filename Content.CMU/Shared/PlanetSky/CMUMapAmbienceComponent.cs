using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.PlanetSky;

/// <summary>Map identity and authored ambience shared by all levels of a colony.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUMapAmbienceComponent : Component
{
    [DataField, AutoNetworkedField]
    public string ColonyMapId = string.Empty;

    [DataField, AutoNetworkedField]
    public bool TerrainSounds;

    [DataField, AutoNetworkedField]
    public bool DayCycle;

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
