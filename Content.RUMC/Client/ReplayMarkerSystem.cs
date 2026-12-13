#if RUCM_REPLAY
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Robust.Client.Player;
using Robust.Shared.Timing;

namespace Content.Client._RuCM;

public sealed partial class ReplayMarkerSystem : EntitySystem
{
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DamageableComponent, DamageChangedEvent>(Damage);
        SubscribeLocalEvent<MobStateComponent, MobStateChangedEvent>(State);
    }

    private void Damage(Entity<DamageableComponent> ent, ref DamageChangedEvent ev)
    {
        if (ev.DamageIncreased && ent.Owner == _players.LocalEntity && _timing.IsFirstTimePredicted)
            Robust.Client.VideoReplay.Replay.Mark("Урон");
    }

    private void State(Entity<MobStateComponent> ent, ref MobStateChangedEvent ev)
    {
        if (ev.NewMobState == MobState.Dead && ent.Owner == _players.LocalEntity && _timing.IsFirstTimePredicted)
            Robust.Client.VideoReplay.Replay.Mark("Гибель");
    }
}
#endif
