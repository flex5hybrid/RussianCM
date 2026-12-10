using System.Numerics;
using Content.Shared.CMU14.ZLevels.Ordnance;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server.Explosion.EntitySystems;

/// <summary>
/// Explosion screenshake and far sound reach the other levels of a z-network: players above or below the blast, within
/// range of the same spot on their own level, feel it as well.
/// </summary>
public sealed partial class ExplosionSystem
{
    private readonly Dictionary<MapId, Vector2> _cmuShakeLevels = new();

    /// <summary>Adds players on the epicenter's other z-levels within <paramref name="range"/> to the filter.</summary>
    private void CMUAddZLevelShakeRecipients(Filter filter, MapCoordinates epicenter, float range)
    {
        _cmuShakeLevels.Clear();
        var levels = EntityManager.System<CMUTopDownOrdnanceSystem>().GetColumnLevels(epicenter);
        foreach (var level in levels)
            _cmuShakeLevels[level.MapId] = level.Position;

        for (var i = 1; i < levels.Count; i++)
            filter.AddInRange(levels[i], range, _playerManager, EntityManager);
    }

    /// <summary>
    /// Distance from the player to the epicenter, measured on the player's own level of the column.
    /// </summary>
    private float CMUShakeDistance(EntityUid player, MapCoordinates epicenter)
    {
        var playerPos = _transformSystem.GetMapCoordinates(player);
        var center = _cmuShakeLevels.TryGetValue(playerPos.MapId, out var level) ? level : epicenter.Position;
        return (playerPos.Position - center).Length();
    }

    /// <summary>
    /// Adds players on the epicenter's other z-levels who are within the far range but outside the near range
    /// to the far-sound filter.
    /// </summary>
    private void CMUAddZLevelFarRecipients(Filter filter, MapCoordinates epicenter, float farRange, float nearRange)
    {
        var levels = EntityManager.System<CMUTopDownOrdnanceSystem>().GetColumnLevels(epicenter);
        for (var i = 1; i < levels.Count; i++)
        {
            filter.AddInRange(levels[i], farRange, _playerManager, EntityManager);
            filter.RemoveInRange(levels[i], nearRange, EntityManager);
        }
    }
}
