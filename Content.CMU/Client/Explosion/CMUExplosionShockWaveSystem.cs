using Robust.Client.Graphics;

namespace Content.Client.CMU14.Explosion;

/// <summary>Registers the particle-explosion shockwave overlay.</summary>
public sealed partial class CMUExplosionShockWaveSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new CMUExplosionShockWaveOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<CMUExplosionShockWaveOverlay>();
    }
}
