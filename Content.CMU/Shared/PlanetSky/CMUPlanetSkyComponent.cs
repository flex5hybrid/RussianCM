using Robust.Shared.Audio;

namespace Content.Shared.CMU14.PlanetSky;

/// <summary>
/// Put on a planet's map prototype (the entity with RMCPlanetMapPrototype). While that planet is the round's
/// planet, the GOVFOR and OPFOR ships in orbit use <see cref="OrbitParallax"/> as their backdrop, and its
/// levels get the planet's ambience.
/// </summary>
[RegisterComponent]
public sealed partial class CMUPlanetSkyComponent : Component
{
    /// <summary>Mix in local wildlife or traffic according to the exposed terrain.</summary>
    [DataField]
    public bool TerrainSounds;

    /// <summary>Parallax prototype for ships in orbit, or null to keep the ship map's own.</summary>
    [DataField]
    public string? OrbitParallax;

    /// <summary>Looping ambience heard everywhere on the planet; see <see cref="CMUMapAmbienceComponent"/>.</summary>
    [DataField]
    public SoundSpecifier? AmbienceSound;

    /// <summary>Looping sound heard only outdoors on the planet; see <see cref="CMUMapAmbienceComponent"/>.</summary>
    [DataField]
    public SoundSpecifier? OutdoorSound;
}
