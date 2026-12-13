using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    // Full HUD is a session-only opt-in in Studio. Never silently persist it.
    public static readonly CVarDef<bool> CMUReplayEnabled =
        CVarDef.Create("cmu.replay_enabled", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<int> CMUReplayHeight =
        CVarDef.Create("cmu.replay_height", 360, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<int> CMUReplayFps =
        CVarDef.Create("cmu.replay_fps", 10, CVar.CLIENTONLY | CVar.ARCHIVE);
}
