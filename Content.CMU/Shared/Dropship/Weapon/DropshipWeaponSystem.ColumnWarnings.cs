using Robust.Shared.Map;
using Robust.Shared.Spawners;

namespace Content.Shared._RMC14.Dropship.Weapon;

/// <summary>
/// CAS target markers appear on every level of the strike's column: people on a roof above the target, or on a
/// floor below it, see where the strike will come down. Its sounds reach every level through
/// <c>ProjectOrdnanceAudioAcrossZ</c>.
/// </summary>
public abstract partial class SharedDropshipWeaponSystem
{
    private EntityUid CMUSpawnColumnWarning(EntityCoordinates target, int radius, float lifetime)
    {
        var marker = Spawn("CMUCasEffectAnchor", target);
        Configure(marker);
        var levels = _topDownOrdnance.GetColumnLevels(_transform.ToMapCoordinates(target));
        for (var i = 1; i < levels.Count; i++)
            Configure(Spawn("CMUCasEffectAnchor", levels[i]));
        return marker;

        void Configure(EntityUid uid)
        {
            var footprint = EnsureComp<CMUCasFootprintComponent>(uid);
            footprint.TileRadius = radius;
            Dirty(uid, footprint);
            EnsureComp<TimedDespawnComponent>(uid).Lifetime = lifetime;
        }
    }
}
