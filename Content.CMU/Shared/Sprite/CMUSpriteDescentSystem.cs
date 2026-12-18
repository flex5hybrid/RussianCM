// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.Sprite;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Sprite;

public sealed partial class CMUSpriteDescentSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUSpriteDescentComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<CMUSpriteDescentComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.StartTime = _timing.CurTime;
        Dirty(ent);
    }

    public TimeSpan GetDuration(EntProtoId? prototype)
    {
        if (prototype is { } id &&
            _prototypes.Index(id).TryGetComponent(out CMUSpriteDescentComponent? descent, EntityManager.ComponentFactory))
            return descent.Duration;

        return TimeSpan.Zero;
    }
}
