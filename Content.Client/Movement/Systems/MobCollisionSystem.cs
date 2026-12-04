// CMU14: using System.Numerics;
using Content.Shared.CCVar;
using Content.Shared.Movement.Systems;
using Robust.Client.Player;
// CMU14: using Robust.Shared.Timing;

namespace Content.Client.Movement.Systems;

public sealed partial class MobCollisionSystem : SharedMobCollisionSystem
{
    // CMU14: [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;

    public override void Update(float frameTime)
    {
        if (!CfgManager.GetCVar(CCVars.MovementMobPushing))
            return;

        // CMU14: Recompute the local push when replaying movement after a server correction.
        // if (_timing.IsFirstTimePredicted)
        // {
        var player = _player.LocalEntity;
        if (MobQuery.TryComp(player, out var comp) && PhysicsQuery.TryComp(player, out var physics))
        {
            HandleCollisions((player.Value, comp, physics), frameTime);
        }
        // } CMU14

        base.Update(frameTime);
    }

    /* CMU14: Contact results are applied directly during simulation.
    protected override void RaiseCollisionEvent(EntityUid uid, Vector2 direction, float speedMod)
    {
        RaisePredictiveEvent(new MobCollisionMessage()
        {
            Direction = direction,
            SpeedModifier = speedMod,
        });
    }
    */
}
