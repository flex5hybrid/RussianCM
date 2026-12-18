using Content.Client.CMU14.ThreeD.Scene;
using Content.Client.Viewport;
using Content.Shared.CMU14.Administration;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Network;

namespace Content.Client.Administration.Systems;

public sealed partial class AdminSystem
{
    [Dependency] private readonly IPlayerManager _players = default!;

    public void MuteLocalLooc()
    {
        var targets = new HashSet<NetUserId>();
        if (_players.LocalEntity is { } viewer)
        {
            foreach (var session in _players.Sessions)
            {
                if (session.AttachedEntity is not { } target || target == viewer ||
                    !TryComp(target, out SpriteComponent? sprite) || !sprite.AddToTree ||
                    (MetaData(target).Flags & MetaDataFlags.Detached) != 0)
                    continue;

                var visible = _eyeManager.MainViewport switch
                {
                    CMU3DSceneControl scene => scene.TryProjectHead(target, 0, out var point) &&
                                               scene.GlobalPixelRect.Contains(point.Floored()),
                    ScalingViewport viewport => viewport.IsPlayerOnScreen(viewer, (target, sprite)),
                    _ => false,
                };
                if (visible)
                    targets.Add(session.UserId);
            }
        }

        RaiseNetworkEvent(new CMULocalLoocMuteEvent(targets));
    }
}
