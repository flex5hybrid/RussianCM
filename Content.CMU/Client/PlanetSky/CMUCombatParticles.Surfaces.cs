using System.Numerics;
using Content.Shared.Projectiles;
using Robust.Shared.Map;

namespace Content.Client.CMU14.PlanetSky;

internal sealed partial class CMUCombatParticles
{
    public static Vector4 Dust(CMUImpactSurface ground) => ground switch
    {
        CMUImpactSurface.Metal => new(.49f, .52f, .55f, .38f),
        CMUImpactSurface.Wood => new(.56f, .39f, .23f, .62f),
        CMUImpactSurface.Stone => new(.59f, .56f, .52f, .66f),
        CMUImpactSurface.Snow => new(.86f, .93f, 1f, .82f),
        CMUImpactSurface.Water => new(.78f, .94f, 1, .72f),
        _ => Sand,
    };

    private bool SpecialImpact(MapCoordinates point, CMUImpactSurface surface, float forward, double now)
    {
        switch (surface)
        {
            case CMUImpactSurface.Water:
                Splash(point, now, .75f, false);
                return true;
            case CMUImpactSurface.Ricochet:
            case CMUImpactSurface.Armor:
                var reflected = surface == CMUImpactSurface.Ricochet;
                for (var i = 0; i < (reflected ? 9 : 4); i++)
                {
                    var angle = reflected ? forward + Rand(-.35f, .35f) : forward + MathF.PI + Rand(-1, 1);
                    Spark(point, false, now, Unit(angle) * Rand(2, reflected ? 10 : 4), Rand(.8f, 2));
                }
                return true;
            default:
                return false;
        }
    }

    private void Splash(MapCoordinates point, double now, float scale, bool large)
    {
        var tint = Dust(CMUImpactSurface.Water);
        for (var i = 0; i < 3; i++)
            Emit(point, large, Shape.Ripple, now + i * .14f, 1.15f, default, 0,
                new(.22f, .13f), new Vector2(2.4f, 1.36f) * scale, tint);
        for (var i = 0; i < (large ? 26 : 8); i++)
            Emit(point, large, Shape.Drop, now + Rand(0, .05f), .96f,
                Unit(i * 2.4f) * Rand(.66f, 3) * scale, 4, new(.09f, .18f), new(.06f),
                tint, Rand(1.7f, large ? 7.6f : 4), 16, Rand(-5, 5));
    }

    private void Aftermath(MapCoordinates point, double now, float scale, CMUImpactSurface ground)
    {
        Emit(point, true, Shape.Scorch, now + .17f, Rand(21, 32), default, 0,
            new(2.4f * scale), new(3.1f * scale), new(.08f, .065f, .05f, .79f));
        if (ground == CMUImpactSurface.Snow)
            return;

        for (var i = 0; i < 6; i++)
        {
            var offset = Unit(2.4f * i) * Rand(.28f, 1.38f) * scale;
            Emit(point, true, Shape.Ember, now + .32f, Rand(2.6f, 6), offset * 4, 4,
                new(.24f), new(.064f), Vector4.One);
            Emit(point, true, Shape.Cloud, now + .74f + i * .44f, Rand(3.1f, 4.6f), offset * 1.2f, 2,
                new(.27f), new(1.5f, 2.5f), new(.21f, .2f, .2f, .45f), .4f, spin: Rand(-.3f, .3f));
        }
    }

    private void CeilingDust(MapCoordinates point, double now, float scale)
    {
        for (var i = 0; i < 12; i++)
        {
            var pos = point.Position + Unit(i * 2.4f) * Rand(1.5f, 3.4f) * scale;
            var start = now + Rand(.12f, .88f);
            Emit(new MapCoordinates(pos + Vector2.UnitY, point.MapId), true, Shape.Chip, start, .37f,
                -Vector2.UnitY * 2.7f, 0, new(.08f, .16f), new(.09f), Dust(CMUImpactSurface.Stone), spin: 7);
            Emit(new MapCoordinates(pos, point.MapId), true, Shape.Cloud, start + .34f, .83f,
                default, 0, new(.2f), new(.74f), Dust(CMUImpactSurface.Stone), .14f);
        }
    }

    public void Puff(MapCoordinates point, double now, Vector2 speed, Vector4 tint, float size, float life)
        => Emit(point, false, Shape.Cloud, now, life, speed, 3, new(size * .14f),
            new(size, size * 1.16f), tint, Rand(.24f, .46f), spin: Rand(-1.1f, 1.1f));

    public void ShortCircuit(MapCoordinates point, double now)
    {
        for (var i = 0; i < 4; i++)
            Spark(point, false, now, Unit(i * 2.4f) * Rand(1.5f, 3), Rand(.75f, 2.25f));
    }

    public void Brass(MapCoordinates point, double now, Vector2 velocity)
    {
        var tint = new Vector4(.94f, .7f, .29f, .9f);
        Emit(point, false, Shape.Chip, now, .3f, velocity, 0, new(.075f, .16f), new(.075f, .16f),
            tint, 2.1f, 14, 21);
        var bounce = new MapCoordinates(point.Position + velocity * .3f, point.MapId);
        Emit(bounce, false, Shape.Chip, now + .3f, .16f, velocity * .37f, 2,
            new(.075f, .16f), new(.075f, .16f), tint, 1.12f, 14, -13);
        Puff(bounce, now + .32f, default, new(.76f, .8f, .84f, .28f), .39f, .8f);
    }
}
