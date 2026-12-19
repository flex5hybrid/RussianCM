using System.Numerics;
using Content.Shared.Projectiles;
using Robust.Shared.Map;

namespace Content.Client.CMU14.PlanetSky;

internal sealed partial class CMUCombatParticles
{
    /// <summary>Brief expanding exhaust cone behind the tube, then slower rolling smoke and ground wash.</summary>
    public void Backblast(MapCoordinates origin, Vector2 rear, float reach, double now, CMUImpactSurface ground, bool hot)
    {
        var side = new Vector2(-rear.Y, rear.X);
        var start = Math.Min(.4f, reach * .28f);
        var run = reach - start;
        var nozzle = new MapCoordinates(origin.Position + rear * start, origin.MapId);
        var wash = new MapCoordinates(origin.Position + rear * (reach * .68f), origin.MapId);
        if (hot)
        {
            Emit(nozzle, true, Shape.Flash, now, .092f, default, 0, new(.65f), new(1.63f), Vector4.One);
            for (var i = 0; i < 9; i++)
            {
                var t = (i + 1) / 9f;
                var axis = rear + side * Rand(-.145f, .145f);
                Emit(nozzle, true, Shape.Blast, now + .035f * t, .17f + .075f * t,
                    axis * (t * run * 8), 8, new(.23f), new(.47f + t * .81f), Vector4.One);
            }

            for (var i = 0; i < 11; i++)
            {
                var axis = rear + side * Rand(-.37f, .37f);
                Emit(nozzle, true, Shape.Streak, now + Rand(0, .048f), Rand(.14f, .32f),
                    axis * (Rand(3.5f, 6.6f) * run), 6, new(.082f, .42f), new(.033f, .075f),
                    Vector4.One, .34f, 2);
            }

            Emit(wash, true, Shape.Pressure, now + .07, .22f, default, 0, new(.25f), new(.9f * reach),
                new(1f, .83f, .61f, .39f));
        }

        for (var i = 0; i < 13; i++)
        {
            var t = Rand(.21f, 1);
            var axis = rear + side * Rand(-.41f, .41f);
            Emit(nozzle, true, Shape.Cloud, now + Rand(.032f, .17f), Rand(1.42f, 2.58f),
                axis * (run * t * 5), 5, new(.26f), new(.84f + t * 1.18f),
                new(.7f, .69f, .65f, .76f), Rand(.19f, .49f), spin: Rand(-1.25f, 1.25f));
        }

        if (ground == CMUImpactSurface.Water)
            Splash(wash, now + .1, .92f, false);
        else if (ground != CMUImpactSurface.None)
        {
            // Dust fans sideways where the plume strikes the ground.
            for (var i = 0; i < 8; i++)
            {
                var spread = side * ((i % 2 == 0 ? 1 : -1) * Rand(1.6f, 4.3f));
                Emit(wash, true, Shape.Cloud, now + Rand(.08f, .21f), Rand(.63f, 1.24f),
                    spread + rear * (.48f * reach), 3.1f, new(.21f), new(1.3f, .73f), Dust(ground), .08f);
            }
        }
    }
}
