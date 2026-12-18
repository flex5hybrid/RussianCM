using System.Linq;
using Content.Shared.CMU14.Threats;
using Content.Shared.CMU14.util;
using Robust.Shared.Map;

namespace Content.Server.CMU14.Ops.ThirdParty;

public sealed partial class ThirdPartySystem
{
    /// <summary>
    ///     Whether a ground spawn of this party would find a marker for every body type it needs. Mirrors the
    ///     ground resolver: the same map choice (first insert marker, else first third-party marker), and markers
    ///     of the matching type and ID that are third-party and not walled in. Distance from living players is
    ///     ignored, since the resolver falls back to nearby markers rather than aborting.
    /// </summary>
    private bool HasUsableGroundMarkers(PartySpawnPrototype spawnProto)
    {
        if (GetGroundMarkerMap() is not { } mapId)
            return false;

        foreach (var type in ThreatMarkerTypes)
        {
            var bodies = type switch
            {
                ThreatMarkerType.Leader => spawnProto.LeadersToSpawn,
                ThreatMarkerType.Member => spawnProto.GruntsToSpawn,
                ThreatMarkerType.Entity => spawnProto.EntitiesToSpawn,
                _ => null,
            };

            if (bodies == null || GetSpawnBodies(type, bodies).Values.Sum() == 0)
                continue;

            var markerId = spawnProto.Markers.TryGetValue(type, out var id) ? id : string.Empty;
            if (!HasUsableMarker(mapId, type, markerId))
                return false;
        }

        return true;
    }

    private MapId? GetGroundMarkerMap()
    {
        var inserts = EntityQueryEnumerator<AuInsertMarkerComponent, TransformComponent>();
        if (inserts.MoveNext(out _, out _, out var insertXform))
            return insertXform.MapID;

        var markers = EntityQueryEnumerator<ThreatSpawnMarkerComponent, TransformComponent>();
        while (markers.MoveNext(out _, out var marker, out var xform))
        {
            if (marker.ThirdParty)
                return xform.MapID;
        }

        return null;
    }

    private bool HasUsableMarker(MapId mapId, ThreatMarkerType type, string markerId)
    {
        var markers = EntityQueryEnumerator<ThreatSpawnMarkerComponent, TransformComponent>();
        while (markers.MoveNext(out var uid, out var marker, out var xform))
        {
            if (xform.MapID == mapId
                && marker.ThirdParty
                && marker.ThreatMarkerType == type
                && marker.ID == markerId
                && !IsMarkerBlockedByWalls(uid))
                return true;
        }

        return false;
    }
}
