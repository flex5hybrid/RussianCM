using Content.Shared.CMU14.Placement;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Placement;
using Robust.Shared.Player;

namespace Content.Server.CMU14.Placement;

/// <summary>
///     Remembers each player's spawn panel draw depth choice and stamps it onto the entities they place.
/// </summary>
public sealed partial class CMUPlacementDrawDepthSystem : EntitySystem
{
    [Dependency] private ISharedPlayerManager _players = default!;

    private readonly Dictionary<NetUserId, int> _depths = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<CMUSetPlacementDrawDepthEvent>(OnSetDrawDepth);
        SubscribeLocalEvent<PlacementEntityEvent>(OnPlacement);
        _players.PlayerStatusChanged += OnPlayerStatusChanged;
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _players.PlayerStatusChanged -= OnPlayerStatusChanged;
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus == SessionStatus.Disconnected)
            _depths.Remove(args.Session.UserId);
    }

    private void OnSetDrawDepth(CMUSetPlacementDrawDepthEvent ev, EntitySessionEventArgs args)
    {
        if (ev.DrawDepth is { } depth)
            _depths[args.SenderSession.UserId] = depth;
        else
            _depths.Remove(args.SenderSession.UserId);
    }

    private void OnPlacement(PlacementEntityEvent args)
    {
        if (args.PlacementEventAction != PlacementEventAction.Create ||
            args.PlacerNetUserId is not { } user ||
            !_depths.TryGetValue(user, out var depth))
        {
            return;
        }

        foreach (var change in args.Entities)
        {
            var comp = EnsureComp<CMUDrawDepthOverrideComponent>(change.Entity);
            comp.DrawDepth = depth;
            Dirty(change.Entity, comp);
        }
    }
}
