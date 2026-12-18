namespace Content.Shared.CMU14.PlanetSky;

/// <summary>
/// Put on a ship's maps (through its game map's zLevelsComponentOverrides). When the round planet's
/// <see cref="CMUPlanetSkyComponent.OrbitParallax"/> is a key of <see cref="Orbits"/>, the map's backdrop becomes the
/// matching value; around any other planet the map keeps the parallax saved in its map file.
/// </summary>
[RegisterComponent]
public sealed partial class CMUOrbitParallaxComponent : Component
{
    /// <summary>Planet orbit parallax -> this map's parallax while orbiting that planet.</summary>
    [DataField]
    public Dictionary<string, string> Orbits = new();
}
