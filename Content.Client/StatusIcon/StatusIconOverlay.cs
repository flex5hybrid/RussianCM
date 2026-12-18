using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using System.Numerics;
using Content.Shared._RMC14.CrashLand;
using Content.Shared.ParaDrop;

namespace Content.Client.StatusIcon;

public sealed partial class StatusIconOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> UnshadedShader = "unshaded";
    private static readonly ProtoId<ShaderPrototype> ShadedShader = "shaded"; // CMU14: HUD lighting.

    [Dependency] private IEntityManager _entity = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly SpriteSystem _sprite;
    // CMU14: The viewport supplies geometry.
    // private readonly TransformSystem _transform;
    private readonly StatusIconSystem _statusIcon;
    private readonly ShaderInstance _unshadedShader;
    private readonly ShaderInstance _shadedShader; // CMU14: HUD lighting.
    private readonly List<StatusIconData> _icons = new();
    // CMU14: Reuse icon frames only within this draw.
    // private readonly EntityLookupSystem _lookup;
    // private readonly HashSet<Entity<StatusIconComponent>> _statusCandidates = new();
    private readonly Dictionary<Robust.Shared.Utility.SpriteSpecifier, Texture> _cmuFrames = new();

    // CMU14: medical HUD icons must be covered by foliage like the mobs they identify.
    public override OverlaySpace Space => OverlaySpace.WorldSpaceEntities;

    internal StatusIconOverlay()
    {
        IoCManager.InjectDependencies(this);

        ZIndex = (int) Content.Shared.DrawDepth.DrawDepth.OverMobs; // CMU14: below foliage.

        _sprite = _entity.System<SpriteSystem>();
        // CMU14: The viewport supplies geometry.
        // _transform = _entity.System<TransformSystem>();
        _statusIcon = _entity.System<StatusIconSystem>();
        // CMU14: The viewport supplies geometry.
        // _lookup = _entity.System<EntityLookupSystem>();
        _unshadedShader = _prototype.Index(UnshadedShader).Instance();
        _shadedShader = _prototype.Index(ShadedShader).Instance(); // CMU14: HUD lighting.
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var handle = args.WorldHandle;

        var eyeRot = args.Viewport.Eye?.Rotation ?? default;

        // CMU14: The shared status list provides sprites and positions.
        // var xformQuery = _entity.GetEntityQuery<TransformComponent>();
        // var spriteQuery = _entity.GetEntityQuery<SpriteComponent>();
        var metaQuery = _entity.GetEntityQuery<MetaDataComponent>();
        var scaleMatrix = Matrix3Helpers.CreateScale(new Vector2(1, 1));
        var rotationMatrix = Matrix3Helpers.CreateRotation(-eyeRot);
        var curTime = _timing.RealTime;

        // CMU14: Share exact bounds for this draw while checking icon visibility independently.
        // _statusCandidates.Clear();
        // _lookup.GetEntitiesIntersecting(
        //     args.MapId,
        //     args.WorldAABB,
        //     _statusCandidates,
        //     LookupFlags.Uncontained);

        // foreach (var candidate in _statusCandidates)
        // {
        //     var uid = candidate.Owner;
        //     var comp = candidate.Comp;
        //     if (!spriteQuery.TryGetComponent(uid, out var sprite) ||
        //         !xformQuery.TryGetComponent(uid, out var xform) ||
        //         !metaQuery.TryGetComponent(uid, out var meta))
        //     {
        //         continue;
        //     }

        //     if (xform.MapID != args.MapId || !sprite.Visible)
        //         continue;

        //     var bounds = comp.Bounds ?? _sprite.GetLocalBounds((uid, sprite));

        //     var worldPos = _transform.GetWorldPosition(xform, xformQuery);

        //     if (!bounds.Translated(worldPos).Intersects(args.WorldAABB))
        //         continue;
        _cmuFrames.Clear();
        var hud = _entity.System<Content.Client.CMU14.ZLevels.Core.CMUClientZLevelsSystem>();
        foreach (var (uid, sprite, bounds, worldPos) in hud.HudTargets(args))
        {
            if (!sprite.Visible || !metaQuery.TryGetComponent(uid, out var meta))
                continue;

            _statusIcon.GetStatusIcons(uid, _icons, meta);
            if (_icons.Count == 0)
                continue;

            var worldMatrix = Matrix3Helpers.CreateTranslation(worldPos);
            var scaledWorld = Matrix3x2.Multiply(scaleMatrix, worldMatrix);
            var matty = Matrix3x2.Multiply(rotationMatrix, scaledWorld);
            handle.SetTransform(matty);

            var countL = 0;
            var countR = 0;
            var accOffsetL = 0;
            var accOffsetR = 0;
            var fitHeightPx = bounds.Height * EyeManager.PixelsPerMeter;
            var crashOrParaDrop = _entity.HasComponent<CrashLandingComponent>(uid)
                || _entity.HasComponent<ParaDroppingComponent>(uid);
            foreach (var proto in _icons)
            {
                if (!_statusIcon.IsVisible((uid, meta), proto))
                    continue;

                // CMU14: Resolve a shared icon once at this timestamp.
                // var texture = _sprite.GetFrame(proto.Icon, curTime);
                if (!_cmuFrames.TryGetValue(proto.Icon, out var texture))
                    _cmuFrames[proto.Icon] = texture = _sprite.GetFrame(proto.Icon, curTime);

                float yOffset;
                float xOffset;

                // the icons are ordered left to right, top to bottom.
                // extra icons that don't fit are just cut off.
                if (proto.LocationPreference == StatusIconLocationPreference.Left ||
                    proto.LocationPreference == StatusIconLocationPreference.None && countL <= countR)
                {
                    if (accOffsetL + texture.Height > fitHeightPx)
                        break;
                    if (proto.Layer == StatusIconLayer.Base)
                    {
                        accOffsetL += texture.Height;
                        countL++;
                    }
                    yOffset = sprite.Offset.Y + bounds.Height / 2f - (float)(accOffsetL - proto.Offset) / EyeManager.PixelsPerMeter;
                    xOffset = sprite.Offset.X - bounds.Width / 2f + (float)proto.OffsetHorizontal / EyeManager.PixelsPerMeter;

                    if (crashOrParaDrop)
                        yOffset = 0.25f + sprite.Offset.Y;
                }
                else
                {
                    if (accOffsetR + texture.Height > fitHeightPx)
                        break;
                    if (proto.Layer == StatusIconLayer.Base)
                    {
                        accOffsetR += texture.Height;
                        countR++;
                    }
                    yOffset = sprite.Offset.Y + bounds.Height / 2f - (float)(accOffsetR - proto.Offset) / EyeManager.PixelsPerMeter;
                    xOffset = sprite.Offset.X + bounds.Width / 2f - (float)(texture.Width - proto.OffsetHorizontal) / EyeManager.PixelsPerMeter;

                    if (crashOrParaDrop)
                        yOffset = 0.25f + sprite.Offset.Y;
                }

                if (proto.IsShaded)
                    handle.UseShader(_shadedShader); // CMU14: HUD lighting.
                else
                    handle.UseShader(_unshadedShader);

                var position = new Vector2(xOffset, yOffset);
                handle.DrawTexture(texture, position);
            }

            handle.UseShader(null);
            handle.SetTransform(Matrix3x2.Identity);
        }
    }
}
