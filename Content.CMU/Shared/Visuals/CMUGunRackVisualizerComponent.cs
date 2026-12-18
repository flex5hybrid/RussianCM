using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Visuals;

/// <summary>
/// Displays the prototype icons of items held in a gun rack's item-slot containers.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUGunRackVisualizerComponent : Component
{
    [DataField(required: true)]
    public List<string> Slots = new();

    [DataField(required: true)]
    public List<Vector2> Offsets = new();

    [DataField]
    public Vector2 Scale = Vector2.One;

    // Client-side presentation cache for the current camera and rack orientation.
    public bool OpeningVisible;
}

public enum CMUGunRackVisualLayers : byte
{
    Gun1,
    Gun2,
    Gun3,
    Gun4,
    Gun5,
    Gun6,
    Gun7,
    Gun8,
}
