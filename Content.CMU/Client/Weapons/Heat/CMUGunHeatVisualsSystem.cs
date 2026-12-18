using System.Linq;
using Content.Client.Items;
using Content.Client.Items.Systems;
using Content.Client.Weapons.Ranged.Components;
using Content.Client.Weapons.Ranged.Systems;
using Content.Shared.CMU14.Weapons.Heat;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations;

namespace Content.Client.CMU14.Weapons.Heat;

/// <summary>
/// Makes hot guns glow, on the ground and in hand, shows a heat gauge under the ammo counter and the vent bar under
/// the cursor (<see cref="CMUGunHeatCursorOverlay"/>), and loops the cooling sound while a gun is overheated.
/// The glow is ported from Starlight's GunHeat (https://github.com/ss14Starlight/space-station-14).
/// </summary>
/// <remarks>
/// In hand, the glow is painted rather than worked out: an in-hand state <c>X</c> with a sibling state
/// <c>X-heat</c> in the same RSI gets that mask drawn over it, unshaded, in the glow colour, fading in with heat.
/// White pixels glow fully at the hottest; dimmer or more transparent ones glow less.
/// </remarks>
public sealed partial class CMUGunHeatVisualsSystem : EntitySystem
{
    [Dependency] private CMUGunHeatSystem _heat = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IPrototypeManager _prototype = default!;
    [Dependency] private IResourceCache _resource = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SpriteSystem _sprite = default!;

    private static readonly ProtoId<ShaderPrototype> HeatShader = "CMUGunHeat";
    private const string MaskSuffix = "-heat";
    private const string LayerSuffix = "-cmuheat";

    // Dull red when it first glows, bright orange at its hottest (the colours Starlight's shader blends between).
    private static readonly Color CoolGlow = new(0.75f, 0.08f, 0.02f);
    private static readonly Color HotGlow = new(1f, 0.55f, 0.15f);

    private readonly Dictionary<EntityUid, (ShaderInstance Instance, ShaderInstance? Shader, string? Prototype)> _glowing = new();
    private readonly Dictionary<EntityUid, (EntityUid Holder, string[] Layers)> _held = new();
    private readonly Dictionary<EntityUid, CMUGunHeatStatusControl> _statusControls = new();
    private readonly Dictionary<EntityUid, EntityUid> _overheatLoops = new();
    private readonly List<EntityUid> _stoppedLoops = new();

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUGunHeatComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CMUGunHeatComponent, ItemStatusCollectMessage>(OnItemStatus, after: [typeof(GunSystem)]);
        SubscribeLocalEvent<CMUGunHeatComponent, GetInhandVisualsEvent>(OnGetInhandVisuals, after: [typeof(ItemSystem)]);
        SubscribeLocalEvent<CMUGunHeatComponent, HeldVisualsUpdatedEvent>(OnHeldVisualsUpdated);

        _overlays.AddOverlay(new CMUGunHeatCursorOverlay());
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _overlays.RemoveOverlay<CMUGunHeatCursorOverlay>();
        foreach (var loop in _overheatLoops.Values)
        {
            _audio.Stop(loop);
        }

        _overheatLoops.Clear();
    }

    private void OnShutdown(Entity<CMUGunHeatComponent> ent, ref ComponentShutdown args)
    {
        _glowing.Remove(ent);
        _held.Remove(ent);
        _statusControls.Remove(ent);
        if (_overheatLoops.Remove(ent, out var loop))
            _audio.Stop(loop);
    }

    private void OnItemStatus(Entity<CMUGunHeatComponent> ent, ref ItemStatusCollectMessage args)
    {
        var control = new CMUGunHeatStatusControl();
        control.Update(_heat.GetHeat(ent.Comp), _heat.IsOverheated(ent.Comp));
        _statusControls[ent] = control;
        args.Controls.Add(control);
    }

    /// <summary>Adds the painted heat mask over each in-hand layer that has one, hidden until the gun warms up.</summary>
    private void OnGetInhandVisuals(Entity<CMUGunHeatComponent> ent, ref GetInhandVisualsEvent args)
    {
        var masks = new List<(string, PrototypeLayerData)>();
        foreach (var (key, layer) in args.Layers)
        {
            if (layer.RsiPath == null || layer.State == null)
                continue;

            var state = layer.State + MaskSuffix;
            var rsi = _resource.GetResource<RSIResource>(SpriteSpecifierSerializer.TextureRoot / layer.RsiPath).RSI;
            if (!rsi.TryGetState(state, out _))
                continue;

            masks.Add((key + LayerSuffix, new PrototypeLayerData
            {
                RsiPath = layer.RsiPath,
                State = state,
                Shader = "unshaded",
                Color = Color.Transparent,
                Visible = false,
            }));
        }

        args.Layers.AddRange(masks);
    }

    private void OnHeldVisualsUpdated(Entity<CMUGunHeatComponent> ent, ref HeldVisualsUpdatedEvent args)
    {
        var layers = args.RevealedLayers.Where(key => key.EndsWith(LayerSuffix)).ToArray();
        if (layers.Length == 0)
        {
            if (args.RevealedLayers.Count > 0 || !_hands.IsHolding(args.User, ent))
                _held.Remove(ent);

            return;
        }

        _held[ent] = (args.User, layers);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        // Heat falls off continuously, so the glow and gauge follow it every frame.
        var query = EntityQueryEnumerator<CMUGunHeatComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            var heat = _heat.GetHeat(comp);
            var overheated = _heat.IsOverheated(comp);
            var glow = CMUGunHeatSystem.GetGlow(comp, heat);
            UpdateItemGlow((uid, comp), glow);
            UpdateInhandGlow(uid, glow);
            UpdateOverheatLoop((uid, comp), overheated);

            if (_statusControls.TryGetValue(uid, out var control))
                control.Update(heat, overheated);
        }

        // guns that left view or lost the component
        _stoppedLoops.Clear();
        foreach (var gun in _overheatLoops.Keys)
        {
            if (!TryComp<CMUGunHeatComponent>(gun, out var comp) || !_heat.IsOverheated(comp))
                _stoppedLoops.Add(gun);
        }

        foreach (var gun in _stoppedLoops)
        {
            if (_overheatLoops.Remove(gun, out var loop))
                _audio.Stop(loop);
        }
    }

    private void UpdateOverheatLoop(Entity<CMUGunHeatComponent> ent, bool overheated)
    {
        if (!overheated || _overheatLoops.ContainsKey(ent))
            return;

        var sound = ent.Comp.OverheatLoopSound;
        if (_audio.PlayEntity(sound, Filter.Local(), ent, false, sound.Params.WithLoop(true)) is { } stream)
            _overheatLoops[ent] = stream.Entity;
    }

    private void UpdateItemGlow(Entity<CMUGunHeatComponent> ent, float glow)
    {
        if (!TryComp<SpriteComponent>(ent, out var sprite))
            return;

        if (!_sprite.LayerMapTryGet((ent.Owner, sprite), GunVisualLayers.Base, out var layerIndex, false))
            layerIndex = 0;

        if (layerIndex >= sprite.AllLayers.Count() || sprite[layerIndex] is not SpriteComponent.Layer layer)
            return;

        if (glow <= 0f)
        {
            if (_glowing.Remove(ent, out var saved))
                sprite.LayerSetShader(layerIndex, saved.Shader, saved.Prototype);
            return;
        }

        if (!_glowing.TryGetValue(ent, out var state))
        {
            state = (_prototype.Index(HeatShader).InstanceUnique(), layer.Shader, layer.ShaderPrototype?.Id);
            _glowing[ent] = state;
            sprite.LayerSetShader(layerIndex, state.Instance, HeatShader);
        }

        state.Instance.SetParameter("heat", glow);
    }

    private void UpdateInhandGlow(EntityUid gun, float glow)
    {
        if (!_held.TryGetValue(gun, out var held) || !TryComp<SpriteComponent>(held.Holder, out var sprite))
            return;

        // Fades in from a faint dull red to full bright orange.
        var color = Color.InterpolateBetween(CoolGlow, HotGlow, glow).WithAlpha(0.45f + 0.55f * glow);
        foreach (var key in held.Layers)
        {
            if (!_sprite.LayerMapTryGet((held.Holder, sprite), key, out var index, false))
                continue;

            _sprite.LayerSetVisible((held.Holder, sprite), index, glow > 0f);
            _sprite.LayerSetColor((held.Holder, sprite), index, color);
        }
    }
}
