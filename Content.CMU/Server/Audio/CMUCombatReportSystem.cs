using Content.Server.CMU14.ZLevels.Core;
using Content.Shared.CMU14.Audio;
using Content.Shared.CMU14.ZLevels.Ordnance;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;

namespace Content.Server.CMU14.Audio;

/// <summary>Only clients within earshot receive a report. Its origin never depends on seeing the firing entity.</summary>
public sealed partial class CMUCombatReportSystem : EntitySystem
{
    [Dependency] private CMUZLevelsSystem _levels = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private CMUAcousticSpaceSystem _space = default!;
    [Dependency] private CMUTopDownOrdnanceSystem _ordnance = default!;

    public void Gun(MapCoordinates position, CMUReportKind kind, float near, float range, SoundSpecifier sound)
    {
        if (position.MapId == MapId.Nullspace || near >= range)
            return;

        SendColumn(position, kind, near, range, _space.Enclosed(position),
            kind == CMUReportKind.Rifle ? _audio.ResolveSound(sound) : null);
    }

    public void Explosion(MapCoordinates position, bool small, float near, float range, SoundSpecifier sound)
    {
        var enclosed = _space.Enclosed(position);
        var kind = small ? CMUReportKind.Blast : CMUReportKind.Shell;
        // Retain authored cannon reports in the middle distance.
        var custom = sound is SoundCollectionSpecifier collection &&
            collection.Collection?.ToString() is "ExplosionFar" or "ExplosionSmallFar"
            ? null
            : _audio.ResolveSound(sound);
        SendColumn(position, kind, near, range, enclosed, custom);
    }

    private void SendColumn(MapCoordinates position, CMUReportKind kind, float near, float range,
        bool enclosed, ResolvedSoundSpecifier? custom)
    {
        if (!_maps.TryGetMap(position.MapId, out var source) || source == null)
            return;

        foreach (var level in _ordnance.GetColumnLevels(position))
        {
            if (level.MapId != position.MapId && !_levels.CrossFloorReportsEnabled ||
                !_maps.TryGetMap(level.MapId, out var map) || map == null)
                continue;

            var audience = Filter.Empty().AddInRange(level, range);
            if (audience.Count == 0)
                continue;

            var (depth, barriers) = _levels.AudioPath(source.Value, map.Value, position.Position);
            var blast = kind is CMUReportKind.Blast or CMUReportKind.Shell;
            if (depth > (blast ? 5 : 3))
                continue;

            // Only adjacent open decks have the dry near-field voice. Walls, floors and
            // deeper levels receive one filtered report even directly above the shot.
            var direct = depth > 1 || barriers > 0 ? 0f : near;
            var origin = GetNetCoordinates(new EntityCoordinates(map.Value, position.Position));
            RaiseNetworkEvent(new CMUCombatReportEvent(origin, kind, direct, range, enclosed,
                depth, barriers, custom), audience);
        }
    }
}
