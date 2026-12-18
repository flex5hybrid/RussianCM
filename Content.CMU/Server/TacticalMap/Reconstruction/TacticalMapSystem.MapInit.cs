using Content.Shared._RMC14.TacticalMap;

namespace Content.Server._RMC14.TacticalMap;

public sealed partial class TacticalMapSystem
{
    // Tracked entities on a planet that initializes after load start up before their map does, so the startup
    // pass skips them. Structures that never move or change (sensor towers) would then never get a blip.
    private void InitializeTrackedMapInit()
    {
        SubscribeLocalEvent<TacticalMapTrackedComponent, MapInitEvent>(OnTrackedMapInit);
    }

    private void OnTrackedMapInit(Entity<TacticalMapTrackedComponent> ent, ref MapInitEvent args)
    {
        _toInit.Add(ent);
    }
}
