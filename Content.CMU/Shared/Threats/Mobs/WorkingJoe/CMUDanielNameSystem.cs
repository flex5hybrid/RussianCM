using Robust.Shared.Network;
using Robust.Shared.Random;
using Content.Shared._RMC14.Random.Names;

namespace Content.Shared.CMU14.Threats.Mobs.WorkingJoe;

public sealed partial class CMUDanielNameSystem : EntitySystem
{
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IRobustRandom _random = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUDanielNameComponent, MapInitEvent>(OnMapInit,
            after: new[] { typeof(RMCRandomNameSystem) });
    }

    private void OnMapInit(Entity<CMUDanielNameComponent> ent, ref MapInitEvent args)
    {
        if (_net.IsClient)
            return;

        var letters = new string(new[]
        {
            (char) ('A' + _random.Next(26)),
            (char) ('A' + _random.Next(26)),
            (char) ('A' + _random.Next(26))
        });
        var number = _random.Next(100);
        _metaData.SetEntityName(ent, $"Даниэль {letters}/{number:00}");
    }
}
