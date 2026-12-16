using Content.Shared.CMU14.ZLevels;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.Shared.IoC;

namespace Content.Client.CMU14.ZLevels.Core;

[CVarDefs]
public sealed class CMUZRenderSettings
{
    public static readonly CVarDef<bool> Crop =
        CVarDef.Create("cmu.zlevels.crop", true, CVar.CLIENTONLY | CVar.ARCHIVE);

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

public sealed partial class CMUZQualityCommand : IConsoleCommand
{
    [Dependency] private IConfigurationManager _config = default!;

    public string Command => "cmu_zquality";
    public string Description => "Change client multi-Z rendering quality.";
    public string Help => "cmu_zquality performance|balanced|ultra";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 1 || args[0] is not ("performance" or "balanced" or "ultra"))
        {
            shell.WriteLine(Help);
            return;
        }

        var (depth, scale, lights) = args[0] switch
        {
            "performance" => (2, 0.5f, 8),
            "balanced" => (3, 0.75f, 16),
            _ => (8, 1f, 16),
        };
        _config.SetCVar(CMUZRenderSettings.AdaptiveRefresh, args[0] == "performance");
        _config.SetCVar(CMUZRenderSettings.ClientDepth, depth);
        _config.SetCVar(CMUZRenderSettings.SecondaryScale, scale);
        _config.SetCVar(CMUZLevelsCVars.MaxProjectedLightsPerLevel, lights);
        _config.SetCVar(CMUZLevelsCVars.BlurEnabled, args[0] != "performance");
        _config.SetCVar(CMUZLevelsCVars.WeatherLowerLayers, args[0] != "performance");
        shell.WriteLine($"Multi-Z {args[0]} uses up to {CMUZRenderSettings.Depth(_config)} lower floors and {scale:P0} secondary resolution.");
    }
}
