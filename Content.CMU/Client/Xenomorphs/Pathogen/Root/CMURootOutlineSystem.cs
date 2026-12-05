using Content.Shared.CMU14.Xenomorphs.Pathogen.Root;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Xenomorphs.Pathogen.Root;

public sealed partial class CMURootOutlineSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private SpriteSystem _sprites = default!;
    private static readonly ProtoId<ShaderPrototype> Outline = "RMCAuraOutline";
    private const string Key = "CMURootReserve";

    public override void Initialize()
    {
        SubscribeLocalEvent<CMURootProtectionComponent, ComponentStartup>(OnStart);
        SubscribeLocalEvent<CMURootProtectionComponent, ComponentShutdown>(OnStop);
    }

    private void OnStart(Entity<CMURootProtectionComponent> ent, ref ComponentStartup args)
    {
        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        var shader = _prototypes.Index(Outline).InstanceUnique();
        shader.SetParameter("outline_color", Color.FromHex("#d287ff"));
        shader.SetParameter("outline_width", 2f);
        _sprites.SetPostShader(sprite, new SpriteComponent.PostShaderArgs(Key, shader));
    }

    private void OnStop(Entity<CMURootProtectionComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent) && TryComp<SpriteComponent>(ent, out var sprite))
            _sprites.RemovePostShader(sprite, Key);
    }
}
