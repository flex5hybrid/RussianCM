using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    /// <summary>
    /// Enables the camera map UI. Disabled until map geometry is distributed without remote-grid PVS subscriptions.
    /// </summary>
    public static readonly CVarDef<bool> CMUCameraMapEnabled =
        CVarDef.Create("cmu.camera.map_enabled", false, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Enables runtime camera-network editing. Disabled until editing is scoped and separately authorized.
    /// </summary>
    public static readonly CVarDef<bool> CMUCameraEditorEnabled =
        CVarDef.Create("cmu.camera.editor_enabled", false, CVar.SERVERONLY | CVar.ARCHIVE);

    /// <summary>
    /// Client: recompute eye offset and rotation only for the local player's eye and the eye currently being rendered,
    /// instead of every eye the client knows about. Every offset source (cursor, scope, recoil, screenshake, zoom) only
    /// matters for a rendered eye. Off by default until measured on a live client.
    /// </summary>
    public static readonly CVarDef<bool> CMUClientEyeUpdateViewedOnly =
        CVarDef.Create("cmu.camera.client_eye_update_viewed_only", false, CVar.CLIENTONLY);
}
