using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    public static readonly CVarDef<float> CMULobbyToneVolume =
        CVarDef.Create("cmu.lobby_tone_volume", 0.65f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> CMULobbyHum =
        CVarDef.Create("cmu.lobby_hum", false, CVar.CLIENTONLY | CVar.ARCHIVE);
}
