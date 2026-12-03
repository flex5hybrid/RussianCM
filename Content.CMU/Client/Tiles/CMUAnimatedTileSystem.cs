using Content.Shared.Maps;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Tiles;

/// <summary>Owns the <see cref="CMUAnimatedTileOverlay"/> that animates tiles such as Charon's Crucible lava.</summary>
public sealed partial class CMUAnimatedTileSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private ITileDefinitionManager _tileDefs = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    private CMUAnimatedTileOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlay = new CMUAnimatedTileOverlay(EntityManager, _tileDefs, _timing, _proto);
        _overlays.AddOverlay(_overlay);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay(_overlay);
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<ContentTileDefinition>() || args.WasModified<Content.Shared.CMU14.Tiles.CMUAutoTileSetPrototype>())
            _overlay.ClearCache();
    }
}
