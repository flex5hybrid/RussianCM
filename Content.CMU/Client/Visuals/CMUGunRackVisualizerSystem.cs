using System.Numerics;
using Content.Shared.CMU14.Visuals;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Containers;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Visuals;

public sealed partial class CMUGunRackVisualizerSystem : EntitySystem
{
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly CMUGunRackVisualLayers[] Layers = Enum.GetValues<CMUGunRackVisualLayers>();

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUGunRackVisualizerComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<CMUGunRackVisualizerComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<CMUGunRackVisualizerComponent, EntRemovedFromContainerMessage>(OnRemoved);
    }

    private void OnStartup(Entity<CMUGunRackVisualizerComponent> ent, ref ComponentStartup args)
    {
        if (!TryComp(ent, out SpriteComponent? sprite))
            return;

        ent.Comp.OpeningVisible = IsFrontFacing(_transform.GetWorldRotation(ent), _eye.CurrentEye.Rotation);
        for (var i = 0; i < Math.Min(ent.Comp.Slots.Count, Layers.Length); i++)
        {
            if (_container.TryGetContainer(ent, ent.Comp.Slots[i], out var container))
                UpdateSlot((ent.Owner, ent.Comp, sprite), i, container);
        }
    }

    private void OnInserted(Entity<CMUGunRackVisualizerComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        OnSlotChanged(ent, args.Container);
    }

    private void OnRemoved(Entity<CMUGunRackVisualizerComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        OnSlotChanged(ent, args.Container);
    }

    private void OnSlotChanged(Entity<CMUGunRackVisualizerComponent> ent, BaseContainer container)
    {
        var index = ent.Comp.Slots.IndexOf(container.ID);
        if (index >= 0 && index < Layers.Length && TryComp(ent, out SpriteComponent? sprite))
            UpdateSlot((ent.Owner, ent.Comp, sprite), index, container);
    }

    private void UpdateSlot(Entity<CMUGunRackVisualizerComponent, SpriteComponent> ent, int index, BaseContainer container)
    {
        var rack = ent.Comp1;
        Entity<SpriteComponent?> sprite = (ent.Owner, ent.Comp2);
        if (!_sprite.LayerMapTryGet(sprite, Layers[index], out var layer, false))
            return;

        if (container.ContainedEntities.Count == 0 ||
            !TryComp(container.ContainedEntities[0], out MetaDataComponent? meta) ||
            meta.EntityPrototype is not { } prototype)
        {
            _sprite.LayerSetTexture(sprite, layer, (Texture?) null);
            _sprite.LayerSetVisible(sprite, layer, false);
            return;
        }

        _sprite.LayerSetTexture(sprite, layer, _sprite.Frame0(new SpriteSpecifier.EntityPrototype(prototype.ID)));
        _sprite.LayerSetScale(sprite, layer, rack.Scale);
        _sprite.LayerSetRotation(sprite, layer, Angle.FromDegrees(90));
        _sprite.LayerSetOffset(sprite, layer, index < rack.Offsets.Count ? rack.Offsets[index] : Vector2.Zero);
        _sprite.LayerSetVisible(sprite, layer, rack.OpeningVisible);
    }

    public override void FrameUpdate(float frameTime)
    {
        var eyeRotation = _eye.CurrentEye.Rotation;
        var query = EntityQueryEnumerator<CMUGunRackVisualizerComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var rack, out var sprite, out var xform))
        {
            var visible = IsFrontFacing(_transform.GetWorldRotation(xform), eyeRotation);
            if (visible == rack.OpeningVisible)
                continue;

            rack.OpeningVisible = visible;
            for (var i = 0; i < Math.Min(rack.Slots.Count, Layers.Length); i++)
            {
                if (_sprite.LayerMapTryGet((uid, sprite), Layers[i], out var layer, false))
                    _sprite.LayerSetVisible((uid, sprite), layer, visible && sprite[layer].Texture != null);
            }
        }
    }

    private static bool IsFrontFacing(Angle worldRotation, Angle eyeRotation)
    {
        // Use the same diagonal bias as the four-direction cabinet sprite.
        var angle = (worldRotation + eyeRotation).Reduced().FlipPositive();
        return SpriteComponent.Layer.GetDirection(RsiDirectionType.Dir4, angle) == RsiDirection.South;
    }
}
