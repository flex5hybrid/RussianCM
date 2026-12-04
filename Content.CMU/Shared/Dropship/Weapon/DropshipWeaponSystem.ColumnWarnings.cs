using Content.Shared.Coordinates;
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
    /// <summary>Spawns the target marker on every other level of the column, despawning after its lifetime.</summary>
    private void CMUSpawnColumnMarkers(EntityCoordinates target, float lifetime)
    {
        if (_net.IsClient || lifetime <= 0)
            return;

        var levels = _topDownOrdnance.GetColumnLevels(_transform.ToMapCoordinates(target));
        for (var i = 1; i < levels.Count; i++)
        {
            var marker = Spawn(DropshipTargetMarker, levels[i]);
            EnsureComp<TimedDespawnComponent>(marker).Lifetime = lifetime;
        }
    }
}
