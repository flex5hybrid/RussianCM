using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Xenonids.Heatshield;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Timing;

namespace Content.Server._RMC14.Atmos;

/// <summary>
/// Puts out Heatshield fire on corpses shortly after death instead of letting it burn for the full
/// fire-stack lifetime.
/// </summary>
public sealed partial class HeatshieldFireSystem : EntitySystem
{
    [Dependency] private SharedRMCFlammableSystem _flammable = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<HeatshieldBurnComponent, MobStateChangedEvent>(OnMobStateChanged);
    }

    private void OnMobStateChanged(Entity<HeatshieldBurnComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
        {
            ent.Comp.CorpseExpiresAt = _timing.CurTime + ent.Comp.CorpseBurnDuration;
            return;
        }

        ent.Comp.CorpseExpiresAt = TimeSpan.Zero;
    }

    public override void Update(float frameTime)
    {
        var time = _timing.CurTime;
        var query = EntityQueryEnumerator<HeatshieldBurnComponent>();
        while (query.MoveNext(out var uid, out var burn))
        {
            if (burn.CorpseExpiresAt == TimeSpan.Zero || time < burn.CorpseExpiresAt)
                continue;

            if (!_mobState.IsDead(uid))
            {
                burn.CorpseExpiresAt = TimeSpan.Zero;
                continue;
            }

            _flammable.Extinguish((uid, null));
            RemCompDeferred<HeatshieldBurnComponent>(uid);
        }
    }
}
