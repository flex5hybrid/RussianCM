using Content.Server.CMU14.Audio;
using Content.Shared._RMC14.Weapons.Ranged;
using Content.Shared.CMU14.Vehicle;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Vehicle;

/// <summary>Rate-limit acoustic reports independently of the weapon's direct, predicted shot.</summary>
public sealed class CMUGunDistantSoundSystem : EntitySystem
{
    [Dependency] private CMUCombatReportSystem _reports = default!;
    [Dependency] private CMGunSystem _guns = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUGunDistantSoundComponent, GunShotEvent>(OnShot);
    }

    // Both integrated and removable suppressors shorten the modified shot's audible range.
    public static bool HasDistantReport(SoundSpecifier? shot) =>
        shot != null && shot.Params.MaxDistance >= SharedAudioSystem.DefaultSoundRange;

    private void OnShot(Entity<CMUGunDistantSoundComponent> ent, ref GunShotEvent args)
    {
        var now = _timing.CurTime;
        if (ent.Comp.MaxRange <= ent.Comp.MinRange || now < ent.Comp.NextShot ||
            !TryComp<GunComponent>(ent, out var gun) ||
            !HasDistantReport(gun.SoundGunshotModified))
            return;

        ent.Comp.NextShot = now + ent.Comp.MinInterval;
        _reports.Gun(_transform.GetMapCoordinates(ent.Owner), _guns.GetReportKind(ent.Owner),
            ent.Comp.MinRange, ent.Comp.MaxRange, ent.Comp.Sound);
    }
}
