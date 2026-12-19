using System.Numerics;
using Content.Shared._RMC14.Atmos;
using Content.Shared.CCVar;
using Content.Shared.Explosion.Components;
using Content.Shared.Projectiles;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using static Content.Client.CMU14.PlanetSky.CMUCombatParticles;

namespace Content.Client.CMU14.PlanetSky;

/// <summary>Client-only particles fed by existing PVS and prediction events.</summary>
public sealed partial class CMUCombatParticleSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    internal readonly CMUCombatParticles Particles = new();
    private bool _disableFlash;
    private bool _reducedMotion;
    private double _glowEnd;
    private float _glowStrength;
    private MapId _glowMap;

    internal float SkyGlow(MapId map) => _disableFlash || _reducedMotion || map != _glowMap
        ? 0 : _glowStrength * Math.Clamp((float) (_glowEnd - Now) / .36f, 0, 1);

    public override void Initialize()
    {
        base.Initialize();
        Subs.CVar(_cfg, CCVars.DisableFlashEffect, value => _disableFlash = value, true);
        Subs.CVar(_cfg, CCVars.ReducedMotion, value => _reducedMotion = value, true);
        SubscribeAllEvent<ImpactEffectEvent>(Impact);
        InitializeEmitters();
        _overlays.AddOverlay(new ParticleOverlay(this));
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<ParticleOverlay>();
        base.Shutdown();
    }

    private int ParticleQuality => Math.Clamp(_cfg.GetCVar(Content.Shared.CMU14.Particles.CMUParticleCVars.CMUParticleQuality), 0, 3);

    public void Smoke(EntityUid source, Vector2 offset, Vector2 direction, bool mortar = false, EntityUid? weapon = null)
    {
        var point = _transform.GetMapCoordinates(source);
        if (point.MapId == MapId.Nullspace || ParticleQuality == 0)
            return;

        var muzzle = new MapCoordinates(point.Position + offset, point.MapId);
        Particles.Wind = _wind.Velocity(muzzle);
        var velocity = weapon is { } uid && Transform(uid).GridUid is { } grid
            ? _physics.GetMapLinearVelocity(_transform.ToCoordinates(grid, muzzle))
            : Vector2.Zero;
        Particles.Muzzle(muzzle, direction, _timing.CurTime.TotalSeconds, mortar,
            mortar ? Ground(point) : CMUImpactSurface.None, velocity);
        if (NearEye(point, mortar ? 31 : 18))
            DisturbWildlife();
        if (weapon is { } gun && !mortar)
            HeatBarrel(gun, muzzle);
    }

    private void Impact(ImpactEffectEvent ev)
    {
        if (ParticleQuality == 0 || ev.Surface is CMUImpactSurface.None or CMUImpactSurface.Flesh || !TryGetEntity(ev.Coordinates.NetEntity, out var parent) || Deleted(parent))
            return;

        var point = _transform.ToMapCoordinates(GetCoordinates(ev.Coordinates));
        if (point.MapId == MapId.Nullspace || ParticleQuality == 0)
            return;

        Particles.Wind = _wind.Velocity(point);
        Particles.Impact(point, ev.Surface, ev.Heading, _timing.CurTime.TotalSeconds);
    }

    internal void Explosion(Entity<ExplosionVisualsComponent> ent)
    {
        // Explosion visuals are globally replicated. Keep far-away strikes out of the local pool.
        var center = ent.Comp.Epicenter;
        var eye = _eye.CurrentEye.Position;
        if (center.MapId == MapId.Nullspace || center.MapId != eye.MapId ||
            Vector2.DistanceSquared(center.Position, eye.Position) > 40f * 40f)
            return;

        var hot = ent.Comp.ExplosionType is not ("Cryo" or "Radioactive" or "XenoborgAntiStructureExplosion");
        var enclosed = _space.Enclosed(center);
        var distance = Vector2.Distance(center.Position, eye.Position);
        if (hot && !enclosed && distance > 12 && ent.Comp.Intensity.Count >= 4 && Now > _glowEnd + .42)
        {
            // Non-directional at long range: no precise target marker through walls.
            _glowEnd = Now + .36;
            _glowStrength = .18f * (1 - (distance - 12) / 28f);
            _glowMap = center.MapId;
        }
        DisturbWildlife();
        Particles.Wind = _wind.Velocity(center);
        Particles.Explosion(center, ent.Comp.Intensity.Count, _timing.CurTime.TotalSeconds,
            hot, Ground(center), enclosed);
    }

    private sealed class ParticleOverlay(CMUCombatParticleSystem system) : Overlay
    {
        public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities | OverlaySpace.WorldSpaceBelowFOV;
        private const int VertexLimit = (Capacity + 64 * 6) * 6;
        private readonly DrawVertexUV2DColor[] _vertices = new DrawVertexUV2DColor[VertexLimit];
        private ShaderInstance? _lit;
        private ShaderInstance? _hot;
        private int _split;

        protected override void Draw(in OverlayDrawArgs args)
        {
            var quality = system.ParticleQuality;
            if (quality == 0)
                return;

            var stride = 1 << (3 - quality);
            var now = system._timing.CurTime.TotalSeconds;
            var visible = args.WorldAABB.Enlarged(2f);
            // Pack lit quads from the front and emissive quads from the back.
            _split = 0;
            var end = VertexLimit;
            var floor = args.Space == OverlaySpace.WorldSpaceBelowEntities;
            for (var i = floor ? BurstSlots : 0; i < Capacity; i += stride)
            {
                if (system.Particles.OnGround(i) != floor)
                    continue;
                if (system.Particles.TrySample(i, now, args.MapId, out var sample) && visible.Contains(sample.Center))
                    Add(sample, ref end);
            }

            var fires = system.EntityManager.EntityQueryEnumerator<TileFireComponent, TransformComponent>();
            var remaining = floor ? 0 : 64;
            while (remaining > 0 && fires.MoveNext(out var uid, out _, out var xform))
            {
                if (xform.MapID != args.MapId)
                    continue;

                var center = system._transform.GetWorldPosition(xform);
                if (!visible.Contains(center))
                    continue;

                remaining--;
                var strength = system._appearance.TryGetData(uid, TileFireLayers.Base, out TileFireVisuals level)
                    ? 1 + (int) level
                    : 2;
                var breeze = system.FireWind(uid, new MapCoordinates(center, args.MapId));
                // TileFire is shared by fuel spills, chemical napalm and persistent fires.
                var fuel = system.TryComp(uid, out Robust.Client.GameObjects.PointLightComponent? light)
                    ? FlameTint(light.Color)
                    : FlameTint(Color.Orange);
                for (var i = 0; i < 6; i++)
                {
                    var sample = Fire(center, uid.GetHashCode(), i, strength, now);
                    var drift = i == 0 ? 1.5f : i < 4 ? .23f : .64f;
                    var tint = sample.Hot ? sample.Tint * fuel : sample.Tint;
                    Add(sample with { Center = sample.Center + breeze * (drift * sample.Phase), Tint = tint }, ref end);
                }
            }

            if (_split == 0 && end == VertexLimit)
                return;

            var handle = args.WorldHandle;
            handle.SetTransform(Matrix3x2.Identity);
            if (_split > 0)
            {
                handle.UseShader(_lit ??= system._prototypes.Index<ShaderPrototype>("CMUCombatDust").InstanceUnique());
                handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White, _vertices.AsSpan(0, _split));
            }
            if (end < VertexLimit)
            {
                handle.UseShader(_hot ??= system._prototypes.Index<ShaderPrototype>("CMUCombatHeat").InstanceUnique());
                handle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White, _vertices.AsSpan(end));
            }
            handle.UseShader(null);
        }

        private void Add(Sample sample, ref int end)
        {
            if (system._disableFlash && sample.Type == Shape.Flash ||
                system._reducedMotion && sample.Type is Shape.Streak or Shape.Chip or Shape.Pressure)
                return;

            var start = _split;
            if (sample.Hot)
                start = end -= 6;
            else
                _split += 6;

            var axis = new Vector2(MathF.Cos(sample.Rotation), MathF.Sin(sample.Rotation));
            var x = axis * (.5f * sample.Size.X);
            var y = new Vector2(-axis.Y, axis.X) * (.5f * sample.Size.Y);
            var tint = new Color(sample.Tint.X, sample.Tint.Y, sample.Tint.Z, sample.Tint.W);
            var data = new Vector2(sample.Phase, (int) sample.Type + sample.Seed / 1024f);
            var c = sample.Center;
            Vertex(c - x - y, new(0, 0));
            Vertex(c + x - y, new(1, 0));
            Vertex(c - x + y, new(0, 1));
            Vertex(c - x + y, new(0, 1));
            Vertex(c + x - y, new(1, 0));
            Vertex(c + x + y, new(1, 1));

            void Vertex(Vector2 p, Vector2 uv) => _vertices[start++] = new(p, uv, tint) { UV2 = data };
        }

        protected override void DisposeBehavior()
        {
            _lit?.Dispose();
            _hot?.Dispose();
            base.DisposeBehavior();
        }
    }
}
