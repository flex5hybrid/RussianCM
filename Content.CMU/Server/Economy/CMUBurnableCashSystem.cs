using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Stacks;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Economy;

[RegisterComponent]
public sealed partial class CMUBurnableCashComponent : Component
{
    [DataField]
    public TimeSpan BurnTime = TimeSpan.FromSeconds(5);

    public TimeSpan? BurnAt;
}

public sealed partial class CMUBurnableCashSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedStackSystem _stacks = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUBurnableCashComponent, IgnitedEvent>(OnIgnited);
    }

    private void OnIgnited(Entity<CMUBurnableCashComponent> ent, ref IgnitedEvent args)
    {
        ent.Comp.BurnAt = _timing.CurTime + ent.Comp.BurnTime;
    }

    private TimeSpan _nextCheck;
    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + TimeSpan.FromSeconds(0.5);
        var query = EntityQueryEnumerator<CMUBurnableCashComponent, FlammableComponent, StackComponent>();
        while (query.MoveNext(out var uid, out var cash, out var fire, out var stack))
        {
            if (cash.BurnAt is not { } due || due > _timing.CurTime)
                continue;

            cash.BurnAt = null;
            if (fire.OnFire)
                _stacks.TryUse((uid, stack), _stacks.GetCount((uid, stack)));
        }
    }
}
