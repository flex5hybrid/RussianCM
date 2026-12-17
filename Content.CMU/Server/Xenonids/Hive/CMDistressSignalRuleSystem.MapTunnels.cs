using Content.Server.CMU14.Round;
using Content.Server.CMU14.Threats;

// ReSharper disable once CheckNamespace
namespace Content.Server._RMC14.Rules;

public sealed partial class CMDistressSignalRuleSystem
{
    private readonly List<(EntityUid Tunnel, EntityUid PathogenHive)> _cmuPendingTunnels = new();

    private void CMUOnTunnelThreatSelected(ref ThreatSelectedEvent args)
    {
        CMUAssignMapTunnels();
    }

    // Some presets finish their threat vote after map setup. Keep only the original
    // map entrances pending so a later threat can never take player-built tunnels.
    private void CMUAssignMapTunnels()
    {
        if (_cmuPendingTunnels.Count == 0 ||
            EntityManager.System<AuRoundSystem>().SelectedThreat is not { } threat)
            return;

        if (threat.ID is "NeomorphsThreat" or "NeomorphsThreatCF")
        {
            foreach (var (tunnel, hive) in _cmuPendingTunnels)
                _xenoTunnel.CMUTransferMapTunnel(tunnel, hive);
        }

        _cmuPendingTunnels.Clear();
    }
}
