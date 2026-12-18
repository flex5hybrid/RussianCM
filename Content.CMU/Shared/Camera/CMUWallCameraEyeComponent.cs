using System.Numerics;

namespace Content.Shared.CMU14.Camera;

/// <summary>
/// A camera mounted on a wall tile. A camera console views from the camera's own position, and an eye inside a wall's
/// occluder sees nothing, so the client moves this camera's eye just past the wall, on the side it faces.
/// </summary>
[RegisterComponent]
public sealed partial class CMUWallCameraEyeComponent : Component
{
    /// <summary>The way the camera looks before its rotation is applied. Wall cameras hang on the south face.</summary>
    [DataField]
    public Vector2 Facing = new(0, -1);

    /// <summary>How far past the wall tile's edge the eye sits.</summary>
    [DataField]
    public float Clearance = 0.05f;
}
