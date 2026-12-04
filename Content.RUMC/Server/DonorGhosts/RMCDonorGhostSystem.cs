using Content.Server._RMC14.LinkAccount;
using Content.Server.GameTicking;
using Content.Shared._RMC14.DonorCapes;
using Content.Shared._RMC14.DonorGhosts;
using Robust.Server.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server._RMC14.DonorGhosts;

/// <summary>
///     Picks the observer prototype for a player: their chosen sponsor ghost if their tier allows it, otherwise the
///     regular observer.
/// </summary>
public sealed class RMCDonorGhostSystem : EntitySystem
{
    [Dependency] private LinkAccountManager _linkAccount = default!;
    [Dependency] private INetConfigurationManager _netConfig = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    public EntProtoId GetObserverPrototype(NetUserId? user)
    {
        return TryGetSkin(user, out var skin) ? skin.Entity : GameTicker.ObserverPrototypeName;
    }

    public bool TryGetSkin(NetUserId? user, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out RMCDonorGhostPrototype? skin)
    {
        skin = null;
        if (!_netConfig.GetCVar(RMCDonorGhostCVars.Enabled))
            return false;

        if (user is not { } userId || !_player.TryGetSessionById(userId, out var session))
            return false;

        var id = _netConfig.GetClientCVar(session.Channel, RMCDonorGhostCVars.GhostSkin);
        if (string.IsNullOrWhiteSpace(id) || !_prototypes.TryIndex(id, out skin))
            return false;

        if (DonorCapeAccess.HasAccess(_linkAccount.GetConnectedPatron(userId)?.Tier, skin.RequiredPriority))
            return true;

        skin = null;
        return false;
    }
}
