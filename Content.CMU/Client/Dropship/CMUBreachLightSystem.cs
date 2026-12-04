using System.Numerics;
using Content.Shared.CMU14.ZLevels.Roof;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Dropship;

public sealed class CMUBreachLightSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private IResourceCache _resources = default!;
    private readonly AtlasTexture?[] _frames = new AtlasTexture?[27];

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUBreachLightComponent, AfterAutoHandleStateEvent>(OnState);
    }

    private void OnState(Entity<CMUBreachLightComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        var variant = ent.Comp.Variant;
        if (variant >= _frames.Length || !TryComp<SpriteComponent>(ent, out var sprite))
            return;
        var frame = _frames[variant] ??= new AtlasTexture(
            _resources.GetResource<TextureResource>(new ResPath("/Textures/CMU14/Tiles/Roofs/cas_light.png")).Texture,
            UIBox2.FromDimensions(new Vector2(variant * 32, 0), new Vector2(32, 32)));
        _sprites.LayerSetTexture((ent, sprite), 0, frame);
    }
}
