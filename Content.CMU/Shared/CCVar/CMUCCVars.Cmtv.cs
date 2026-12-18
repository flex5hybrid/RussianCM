using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    public static readonly CVarDef<string> CmtvCamera =
        CVarDef.Create("cmu.cmtv_camera", "", CVar.SERVERONLY);

    public static readonly CVarDef<string> CmtvStreamUrl =
        CVarDef.Create("cmu.cmtv_stream_url", "", CVar.SERVERONLY);

    public static readonly CVarDef<string> CmtvApiToken =
        CVarDef.Create("cmu.cmtv_api_token", "", CVar.SERVERONLY | CVar.CONFIDENTIAL);
}
