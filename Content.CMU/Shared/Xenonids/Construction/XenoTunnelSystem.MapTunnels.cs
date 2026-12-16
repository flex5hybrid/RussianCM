using Content.Shared._RMC14.Xenonids.Hive;

// ReSharper disable once CheckNamespace
namespace Content.Shared._RMC14.Xenonids.Construction.Tunnel;

public sealed partial class XenoTunnelSystem
{
    public void CMUTransferMapTunnel(EntityUid tunnel, EntityUid hive)
    {
        if (TerminatingOrDeleted(tunnel) || !TryComp<XenoTunnelComponent>(tunnel, out var component) ||
            _hive.GetHive(tunnel) is not { } old || old.Owner == hive ||
            !TryComp<HiveComponent>(hive, out var destination) ||
            !TryGetHiveTunnelName((tunnel, component), out var name))
            return;

        var unique = name;
        for (var i = 2; destination.HiveTunnels.ContainsKey(unique); i++)
            unique = $"{name} ({i})";

        old.Comp.HiveTunnels.Remove(name);
        _hive.SetHive(tunnel, hive);
        destination.HiveTunnels.Add(unique, tunnel);
    }
}
