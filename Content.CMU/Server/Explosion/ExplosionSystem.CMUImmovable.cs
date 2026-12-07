using Content.Server.CMU14.Clothing.GlassesStrap;
using Content.Shared.CMU14.Explosion;

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionSystem
{
    private bool CMUIsExplosionImmovable(EntityUid uid)
    {
        if (HasComp<CMUExplosionImmovableComponent>(uid))
            return true;

        // glasses a blast just knocked off a face fly only as far as their own knock-off throw
        return TryComp(uid, out CMUGlassesKnockedOffComponent? knocked) && _timing.CurTime < knocked.Until;
    }
}
