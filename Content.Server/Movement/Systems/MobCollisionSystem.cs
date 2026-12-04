// CMU14: using System.Numerics;
using Content.Shared.CCVar;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
// CMU14: using Robust.Shared.Player;

namespace Content.Server.Movement.Systems;

public sealed partial class MobCollisionSystem : SharedMobCollisionSystem
{
    // CMU14: [Dependency] private EntityQuery<ActorComponent> _actorQuery = default!;

    /* CMU14: Player pushes are now calculated in Update.
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MobCollisionComponent, MobCollisionMessage>(OnServerMobCollision);
    }

    private void OnServerMobCollision(Entity<MobCollisionComponent> ent, ref MobCollisionMessage args)
    {
        MoveMob((ent.Owner, ent.Comp, Transform(ent.Owner)), args.Direction, args.SpeedModifier);
    }
    */

    public override void Update(float frameTime)
    {
        if (!CfgManager.GetCVar(CCVars.MovementMobPushing))
            return;

        var query = EntityQueryEnumerator<MobCollisionComponent>();

        while (query.MoveNext(out var uid, out var comp))
        {
            // CMU14: if (_actorQuery.HasComp(uid) || !PhysicsQuery.TryComp(uid, out var physics))
            // CMU14: The server resolves player contacts even when the owning client misses one.
            if (!PhysicsQuery.TryComp(uid, out var physics))
                continue;

            HandleCollisions((uid, comp, physics), frameTime);
        }

        base.Update(frameTime);
    }

    /* CMU14: Contact results are applied directly during simulation.
    protected override void RaiseCollisionEvent(EntityUid uid, Vector2 direction, float speedMod)
    {
        RaiseLocalEvent(uid, new MobCollisionMessage()
        {
            Direction = direction,
            SpeedModifier = speedMod,
        });
    }
    */
}
