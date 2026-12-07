using Content.Server.CMU14.Fob;

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionSystem
{
    /// <summary>
    ///     RMC14 attributes explosion damage to the user who caused it. FOB rockets keep the projectile as the damage
    ///     origin instead, because their per-rocket T3 damage cap finds the blast by its rocket UID.
    /// </summary>
    private EntityUid? GetCMUExplosionUser(EntityUid? cause, EntityUid? user)
    {
        return HasComp<CMUFobMissileComponent>(cause) ? null : user;
    }
}
