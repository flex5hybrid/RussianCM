using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Weapons.LaserBeam;

/// <summary>
/// Starlight-style laser beam visuals for a hitscan shot, ported from its antique laser: the beam grows from the
/// muzzle to the target at <see cref="Speed"/>, lingers, and the impact flash lands when it arrives. The beam lights
/// its surroundings, and scorches and sparks on walls and objects.
/// Visual only: damage and range are untouched.
/// </summary>
[RegisterComponent]
public sealed partial class CMULaserBeamComponent : Component
{
    /// <summary>
    /// How fast the beam extends, in Starlight's units: a beam takes distance / (speed / 5000) ms. Starlight uses 315
    /// (about 160 ms for 10 tiles); this is about three times faster.
    /// </summary>
    [DataField]
    public float Speed = 900f;

    /// <summary>Height of the beam sprites, where 1 is a full tile.</summary>
    [DataField]
    public float Thickness = 0.5f;

    /// <summary>Seconds the beam stays drawn after it reaches the target.</summary>
    [DataField]
    public float Linger = 0.1f;

    /// <summary>Colour of the light the beam gives off.</summary>
    [DataField]
    public Color LightColor = Color.FromHex("#ff3b3b");

    /// <summary>Radius of each light along the beam; 0 for no light.</summary>
    [DataField]
    public float LightRadius = 2.5f;

    /// <summary>Leave a scorch mark and a few sparks where the beam hits a wall or object.</summary>
    [DataField]
    public bool Scorch = true;
}

/// <summary>Sent with a hitscan's effects so the client can animate them as a <see cref="CMULaserBeamComponent"/> beam.</summary>
[Serializable, NetSerializable]
public readonly record struct CMULaserBeamVisuals(
    float Speed,
    float Thickness,
    float Linger,
    float Distance,
    int MuzzleIndex,
    int TravelIndex,
    int ImpactIndex,
    Vector2 From,
    Angle Angle,
    bool HitSolid,
    Color LightColor,
    float LightRadius,
    bool Scorch,
    NetEntity? PredictedBy = null);
