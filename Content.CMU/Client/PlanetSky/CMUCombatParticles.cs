using System;
using System.Numerics;
using Content.Shared.Projectiles;
using Robust.Shared.Map;

namespace Content.Client.CMU14.PlanetSky;

/// <summary>Transient particles evaluated at render time. No per-frame integration or replicated entities.</summary>
internal sealed partial class CMUCombatParticles
{
    // Shape indices also select the field in combat_particles.swsl.
    internal enum Shape : byte { Cloud, Chip, Pressure, Flame, Blast, Streak, Flash, Ripple, Scorch, Drop, Ember }
    internal readonly record struct Sample(Shape Type, Vector2 Center, Vector2 Size, Vector4 Tint,
        float Rotation, float Phase, int Seed)
    {
        public bool Hot => Type is Shape.Flame or Shape.Blast or Shape.Streak or Shape.Flash or Shape.Ember;
    }

    private struct Particle
    {
        public Shape Type;
        public MapCoordinates Origin;
        public double Birth;
        public float Life, Drag, Spin, Gravity;
        public Vector2 Velocity, Start, End, Wind;
        public Vector4 Tint;
        public int Seed;
        public float Lift;
    }

    // Protect the slow blast plumes from automatic fire and the muzzle effects from artillery barrages.
    internal const int BurstSlots = 768;
    internal const int Capacity = BurstSlots + 144;
    private int _residue;

    // Capture wind at emission, so new gusts never teleport existing clouds or carry indoor dust.
    public Vector2 Wind;
    private const int SmallPool = 384;
    private readonly Particle[] _particles = new Particle[Capacity];
    private int _small, _large;
    private uint _state = 0x41c64e6d;
    private static readonly Vector4 Smoke = new(.76f, .79f, .80f, .58f);
    private static readonly Vector4 Soot = new(.13f, .125f, .12f, .91f);
    private static readonly Vector4 Sand = new(.79f, .64f, .45f, .74f);

    private float Rand(float lo, float hi)
    {
        _state ^= _state << 13;
        _state ^= _state >> 17;
        _state ^= _state << 5;
        return lo + (hi - lo) * ((_state & 0xffffff) / 16777216f);
    }

    private static Vector2 Unit(float angle) => new(MathF.Cos(angle), MathF.Sin(angle));

    private void Emit(MapCoordinates point, bool large, Shape type, double birth, float life, Vector2 velocity,
        float drag, Vector2 start, Vector2 end, Vector4 color, float lift = 0, float gravity = 0, float spin = 0)
    {
        var index = large ? SmallPool + _large : _small;
        if (type is Shape.Scorch or Shape.Ember || life > 3)
        {
            index = BurstSlots + _residue;
            _residue = (_residue + 1) % (Capacity - BurstSlots);
        }
        else if (large)
            _large = (_large + 1) % (BurstSlots - SmallPool);
        else
            _small = (_small + 1) % SmallPool;

        _particles[index] = new Particle
        {
            Origin = point, Type = type, Birth = birth, Life = life, Velocity = velocity, Drag = drag,
            Start = start, End = end, Tint = color, Lift = lift, Gravity = gravity, Spin = spin,
            Seed = (int) Rand(0, 256),
            Wind = type switch
            {
                Shape.Cloud => Wind,
                Shape.Streak or Shape.Drop => Wind * .16f,
                _ => Vector2.Zero,
            },
        };
    }

    public void Muzzle(MapCoordinates point, Vector2 direction, double now, bool mortar,
        CMUImpactSurface ground = CMUImpactSurface.Dust, Vector2 platformVelocity = default)
    {
        var angle = MathF.Atan2(direction.Y, direction.X);
        if (mortar)
        {
            Emit(point, true, Shape.Flash, now, .115f, default, 0, new(1.25f), new(2.3f), Vector4.One);
            GroundWash(point, now, .62f, 9, Dust(ground));
        }

        // Short high-pressure jet followed by slower vapour escaping from the moving muzzle.
        var count = mortar ? 14 : 6;
        for (var i = 0; i < count; i++)
        {
            var p = (float) i / count;
            var axis = Unit(angle + Rand(-.32f, .32f));
            var velocity = axis * ((1 - p) * (mortar ? 9 : 4.8f)) + Unit(Rand(0, MathF.Tau)) * (mortar ? 1.3f : .46f);
            var width = (mortar ? 2.05f : .75f) * Rand(.74f, 1.23f);
            var delay = p * (mortar ? .34f : .18f);
            var origin = new MapCoordinates(point.Position + platformVelocity * delay, point.MapId);
            Emit(origin, mortar, Shape.Cloud, now + delay,
                (mortar ? 2.14f : .86f) * Rand(.72f, 1.16f), velocity + platformVelocity, mortar ? 4 : 6,
                new(width * (mortar ? .32f : .21f)), new(width, width * 1.18f),
                Smoke, Rand(.19f, .45f), spin: Rand(-1.6f, 1.6f));
        }
    }

    public void Impact(MapCoordinates point, CMUImpactSurface surface, byte heading, double now)
    {
        if (surface == CMUImpactSurface.None)
            return;

        var forward = heading * (MathF.Tau / 256);
        if (SpecialImpact(point, surface, forward, now))
            return;

        var reverse = MathF.PI + forward;
        Emit(point, false, Shape.Scorch, now, Rand(9, 18), default, 0, new(.19f), new(.16f),
            new(.07f, .055f, .04f, .83f));
        var color = surface switch
        {
            CMUImpactSurface.Metal => new Vector4(.52f, .55f, .56f, .45f),
            CMUImpactSurface.Glass => new Vector4(.64f, .88f, .95f, .55f),
            CMUImpactSurface.Wood => new Vector4(.63f, .41f, .22f, .75f),
            CMUImpactSurface.Stone => new Vector4(.58f, .57f, .54f, .86f),
            CMUImpactSurface.Snow => new Vector4(.86f, .94f, 1, .83f),
            _ => Sand,
        };
        var metal = surface == CMUImpactSurface.Metal;
        for (var i = 0; i < (metal ? 2 : 5); i++)
        {
            var velocity = Unit(reverse + Rand(-1.36f, 1.36f)) * Rand(.48f, 2.4f);
            Emit(point, false, Shape.Cloud, now + i * .012f, Rand(.36f, .7f), velocity, 4,
                new(.22f), new(Rand(.65f, 1.21f)), color, .25f, spin: Rand(-1.5f, 1.5f));
        }

        if (metal)
            Emit(point, false, Shape.Flash, now, .079f, default, 0, new(.67f), new(.23f), Vector4.One);

        var length = surface == CMUImpactSurface.Wood ? .18f : .085f;
        for (var i = 0; i < (metal ? 8 : 5); i++)
        {
            var velocity = Unit(reverse + Rand(-1.48f, 1.48f)) * Rand(1.4f, metal ? 8 : 4);
            if (metal)
                Spark(point, false, now, velocity, Rand(.6f, 2.6f));
            else
                Emit(point, false, Shape.Chip, now, .68f, velocity, 2.4f, new(.06f, length), new(.045f, length * .63f),
                    color, Rand(1.1f, 3), 12, Rand(-15, 15));
            if (surface == CMUImpactSurface.Glass && i < 2)
                Emit(point, false, Shape.Chip, now + .29f, Rand(6, 11), velocity * .61f, 3f,
                    new(.08f, .19f), new(.08f, .19f), new(.68f, .92f, .98f, .76f));
        }
    }

    private void Spark(MapCoordinates point, bool large, double now, Vector2 velocity, float lift)
    {
        Emit(point, large, Shape.Streak, now + Rand(0, .04f), Rand(.26f, .64f),
            velocity, 2.2f, new(.125f, .44f), new(.062f, .05f), Vector4.One, lift, 11);
    }

    private void GroundWash(MapCoordinates point, double now, float scale, int count, Vector4 tint)
    {
        for (var i = 0; i < count; i++)
        {
            var direction = Unit((i + Rand(-.2f, .2f)) * MathF.Tau / count) * new Vector2(1, .74f);
            Emit(point, true, Shape.Cloud, now + Rand(.01f, .08f), Rand(.68f, 1.2f),
                direction * Rand(6, 9) * scale, 3.9f, new(.34f), new Vector2(1.83f, .95f) * scale, tint, .06f);
        }
    }

    public void Explosion(MapCoordinates point, int iterations, double now, bool hot,
        CMUImpactSurface ground = CMUImpactSurface.Dust, bool enclosed = false)
    {
        if (iterations <= 0)
            return;

        var scale = Math.Clamp(.45f + iterations * .092f, .6f, 1.62f);
        var wet = ground == CMUImpactSurface.Water;
        if (wet)
            Splash(point, now, scale * 2.4f, true);
        else
        {
            GroundWash(point, now, scale, 12, Dust(ground));
            if (hot)
                Aftermath(point, now, scale, ground);
        }
        if (enclosed)
            CeilingDust(point, now, scale);
        Emit(point, true, Shape.Pressure, now, .29f, default, 0, new(.57f), new Vector2(6, 4.8f) * scale,
            new(.97f, .85f, .65f, .47f));
        if (hot)
        {
            Emit(point, true, Shape.Flash, now, .14f, default, 0, new(2 * scale), new(5.3f * scale), Vector4.One);
            for (var i = 0; i < 8; i++)
            {
                var v = Unit(i * 2.4f) * (i == 0 ? 0 : Rand(2.6f, 5.4f)) * scale;
                Emit(point, true, Shape.Blast, now + i * .017f, Rand(.41f, .78f), v, 5.1f,
                    new(.38f * scale), new(Rand(1.55f, 2.5f) * scale), Vector4.One, Rand(.85f, 1.8f) * scale);
            }
        }

        for (var i = 0; i < 10; i++)
        {
            var v = Unit(i * 2.4f) * Rand(2.2f, 5.3f) * scale;
            Emit(point, true, Shape.Cloud, now + .13f + .034f * i, Rand(1.45f, 2.61f),
                v, 4.4f, new(.72f), new(Rand(2.14f, 2.95f) * scale), hot && !wet ? Soot : Smoke,
                Rand(.45f, 1.26f), spin: Rand(-.79f, .79f));
        }
        if (wet)
            return;
        for (var i = 0; i < 24; i++)
        {
            var v = Unit(i * 2.4f) * Rand(2.2f, 9.6f) * scale;
            if (hot && i % 3 != 0)
                Spark(point, true, now, v, Rand(2, 5));
            else
                Emit(point, true, Shape.Chip, now, 1.5f, v, 2.3f, new(.15f, .18f), new(.08f, .1f),
                    Soot, Rand(2.6f, 5.4f), 12, Rand(-14, 14));
        }
    }

    public bool OnGround(int index) => _particles[index].Type is Shape.Scorch or Shape.Ember ||
        _particles[index].Type == Shape.Chip && index >= BurstSlots;

    public bool TrySample(int index, double now, MapId map, out Sample sample)
    {
        ref readonly var p = ref _particles[index];
        sample = default;
        var age = (float) (now - p.Birth);
        if (p.Origin.MapId != map || age < 0 || age >= p.Life)
            return false;

        var t = age / p.Life;
        var drag = MathF.Exp(-p.Drag * age);
        var pos = p.Origin.Position + p.Velocity * (p.Drag > 0 ? (1 - drag) / p.Drag : age);
        var height = age * (p.Lift - .5f * p.Gravity * age);
        if (height < 0)
            return false;

        pos.Y += height * .8f;
        pos += p.Wind * (age - (1 - MathF.Exp(-age * 3)) / 3);
        var alpha = 1 - t * t;
        var rotation = p.Spin * age;
        var growth = p.Type is Shape.Blast or Shape.Pressure ? 1 - (1 - t) * (1 - t) * (1 - t) : t;
        var size = Vector2.Lerp(p.Start, p.End, growth);
        if (p.Type == Shape.Streak)
        {
            var tangent = p.Velocity * drag + Vector2.UnitY * ((p.Lift - p.Gravity * age) * .8f);
            rotation = MathF.Atan2(tangent.Y, tangent.X) - MathF.PI * .5f;
            size.Y = Math.Clamp(tangent.Length() * .061f, .06f, .57f);
        }
        if (p.Type == Shape.Cloud)
        {
            pos.X += MathF.Min(age, 1) * .11f * MathF.Sin(p.Seed + age * 3);
            alpha *= MathF.Min(1, 10 * t) * (1 - .56f * t);
        }

        if (p.Type == Shape.Ember)
            alpha *= .7f + .28f * MathF.Sin(p.Seed + age * 11f);
        if (p.Type == Shape.Scorch)
            rotation = p.Seed;
        var tint = p.Tint;
        tint.W *= alpha;
        sample = new(p.Type, pos, size, tint, rotation, t, p.Seed);
        return true;
    }

    internal static Vector4 FlameTint(Color color)
    {
        var peak = Math.Max(.01f, Math.Max(color.R, Math.Max(color.G, color.B)));
        return new(.08f + .92f * color.R / peak, .08f + .92f * color.G / peak, .08f + .92f * color.B / peak, 1);
    }

    // Continuous emitters don't consume burst slots. Staggering the tongues prevents synchronized fire tiles.
    public static Sample Fire(Vector2 center, int seed, int i, int intensity, double now)
    {
        var variant = unchecked(seed * 17 + i * 97) & 255;
        var k = .52f + .16f * intensity;
        var speed = i == 0 ? .46 : i < 4 ? 1.42 : .87;
        var t = (float) ((now * (speed + variant * .0007) + variant * .239) % 1);
        var alpha = MathF.Sin(t * MathF.PI);
        if (i >= 4)
            alpha *= .72f * MathF.Max(0, MathF.Sin(variant * 9 + (float) now * 2.4f));
        var drift = MathF.Sin(variant + t * 4);
        if (i == 0)
            return new(Shape.Cloud, center + new Vector2(.23f * drift, .41f + 1.24f * t) * k,
                new Vector2(.55f + t * 1.06f) * k, new(.16f, .15f, .14f, alpha * .42f), t, t, variant);
        if (i < 4)
            return new(Shape.Flame, center + new Vector2((i - 2) * .215f + drift * .08f, .16f + t * .36f) * k,
                new Vector2(.72f - t * .22f, 1.05f + drift * .23f + .37f * alpha) * k,
                new(1, 1, 1, alpha * .78f), drift * .21f, t, variant);
        return new(Shape.Streak, center + new Vector2(.31f * drift, .28f + t * 1.22f) * k,
            new(.052f, .087f), new(1, 1, 1, alpha), -.5f * drift, t, variant);
    }
}
