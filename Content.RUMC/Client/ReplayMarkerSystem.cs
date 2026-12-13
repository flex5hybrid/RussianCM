#if RUCM_REPLAY
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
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
        // YautjaCloakSystem owns DamageableComponent + DamageChangedEvent.
        // Damage is directed, so observe it through the target's mandatory transform.
        // MobStateChangedEvent is also broadcast and carries its own entity id.
        SubscribeLocalEvent<TransformComponent, DamageChangedEvent>(Damage);
        SubscribeLocalEvent<MobStateChangedEvent>(State);
    }

    private void Damage(Entity<TransformComponent> ent, ref DamageChangedEvent ev)
    {
        if (Robust.Client.VideoReplay.Replay.Active && ev.DamageIncreased && ent.Owner == _players.LocalEntity && _timing.IsFirstTimePredicted)
            Robust.Client.VideoReplay.Replay.Mark("Урон");
    }

    private void State(MobStateChangedEvent ev)
    {
        if (ev.NewMobState == MobState.Dead && ev.Target == _players.LocalEntity && _timing.IsFirstTimePredicted)
            Robust.Client.VideoReplay.Replay.Mark("Гибель");
    }
}
#endif
