using Content.Shared.CMU14.ZLevels;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Robust.Shared.Configuration;

namespace Content.Client.CMU14.ZLevels.Core;

[CVarDefs]
public sealed class CMUZRenderSettings
{
    public static readonly CVarDef<bool> Crop =
        CVarDef.Create("cmu.zlevels.crop", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    // 0 follows the user's normal viewport, 1 adapts to crowds, 2 always uses one render pixel per art pixel.
    public static readonly CVarDef<int> CrowdScale =
        CVarDef.Create("cmu.zlevels.crowd_scale", 1, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> SplitRegions =
        CVarDef.Create("cmu.zlevels.split_regions", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> CacheScenery =
        CVarDef.Create("cmu.zlevels.cache_scenery", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> AdaptiveRefresh =
        CVarDef.Create("cmu.zlevels.adaptive_refresh", false, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<float> SecondaryScale =
        CVarDef.Create("cmu.zlevels.secondary_scale", 0.75f, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<int> ClientDepth =
        CVarDef.Create("cmu.zlevels.client_depth", CMUSharedZLevelsSystem.MaxZLevelsBelowRendering,
            CVar.CLIENTONLY | CVar.ARCHIVE);

    internal static float Scale(IConfigurationManager config)
    {
        var scale = config.GetCVar(SecondaryScale);
        return float.IsFinite(scale) ? Math.Clamp(scale, 0.5f, 1f) : 1f;
    }

    internal static int Depth(IConfigurationManager config)
        => Math.Min(Math.Clamp(config.GetCVar(CMUZLevelsCVars.MaxRenderDepth), 0,
                CMUSharedZLevelsSystem.MaxZLevelsBelowRendering),
            Math.Max(1, config.GetCVar(ClientDepth)));
}
