using System.Numerics;
using Content.Shared.StatusIcon.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.ZLevels.Core;

public sealed partial class CMUClientZLevelsSystem
{
    [Dependency] private EntityLookupSystem _hudLookup = default!;

    // Marine identifiers already require StatusIconComponent. The two overlays can
    // share their exact uncontained query and bounds, but never eligibility decisions.
    internal readonly record struct HudTarget(EntityUid Uid, SpriteComponent Sprite, Box2 Bounds, Vector2 Position);

    private readonly HashSet<Entity<StatusIconComponent>> _hudCandidates = new();
    private readonly List<HudTarget> _hudTargets = new();
    private IClydeViewport? _hudPass;
    private MapId _hudMap;
    private Box2 _hudBounds;

    internal List<HudTarget> HudTargets(in OverlayDrawArgs args)
    {
        if (ReferenceEquals(_hudPass, args.Viewport) && _hudMap == args.MapId && _hudBounds.Equals(args.WorldAABB))
            return _hudTargets;

        _hudPass = null;
        _hudTargets.Clear();
        _hudCandidates.Clear();
        _hudLookup.GetEntitiesIntersecting(args.MapId, args.WorldAABB, _hudCandidates, LookupFlags.Uncontained);

        var sprites = GetEntityQuery<SpriteComponent>();
        var transforms = GetEntityQuery<TransformComponent>();
        foreach (var (uid, icon) in _hudCandidates)
        {
            if (!transforms.TryComp(uid, out var xform) || xform.MapID != args.MapId ||
                !sprites.TryComp(uid, out var sprite))
                continue;

            var pos = _transform.GetWorldPosition(xform, transforms);
            var bounds = icon.Bounds ?? _sprite.GetLocalBounds((uid, sprite));
            if (bounds.Translated(pos).Intersects(args.WorldAABB))
                _hudTargets.Add(new HudTarget(uid, sprite, bounds, pos));
        }

        _hudCandidates.Clear();
        // Controls outside the synchronous viewport draw always get a fresh result.
        if (_renderingPresentation)
        {
            _hudMap = args.MapId;
            _hudBounds = args.WorldAABB;
            _hudPass = args.Viewport;
        }
        return _hudTargets;
    }
}
