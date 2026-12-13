// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared.CMU14.Explosion;
using Content.Client._RMC14.Explosion;
using Content.Client.Explosion;
using Content.Client.CMU14.Timing;
using Content.Shared._RMC14.Explosion;
using Content.Shared.Explosion.Components;
using Robust.Client.Timing;

namespace Content.Client.CMU14.Explosion;

public sealed partial class CMUExplosionLightSystem : EntitySystem
{
    [Dependency] private SharedPointLightSystem _lights = default!;
    [Dependency] private IClientGameTiming _timing = default!;

    public override void FrameUpdate(float frameTime)
    {
        var time = _timing.LastRealTime();
        var query = EntityQueryEnumerator<ExplosionVisualsComponent, ExplosionVisualsTexturesComponent>();
        while (query.MoveNext(out var visuals, out var textures))
        {
            if (textures.CMUType is not { } type ||
                type.PowerPerIntensity <= 0 ||
                visuals.Intensity.Count == 0 ||
                !_lights.TryGetLight(textures.LightEntity, out var light))
            {
                continue;
            }

            var settings = type.Light;
            var power = CMUExplosionVisuals.EpicenterPower(visuals.Intensity, type.PowerPerIntensity);
            var peak = Math.Clamp(power / settings.PowerPerEnergy, settings.MinEnergy, settings.MaxEnergy);
            var elapsed = (time - visuals.CMUStartTime).TotalSeconds;
            var fadeEnd = CMUExplosionVisuals.SmokeEnd(type, visuals.Intensity);
            var flashSeconds = settings.FlashDuration.TotalSeconds;

            var flash = 1 + (settings.FlashMultiplier - 1) * (float) Math.Max(0, 1 - elapsed / flashSeconds);
            var fade = 1 - SmoothStep(flashSeconds, fadeEnd, elapsed);
            var grow = settings.StartRadiusMultiplier + (1 - settings.StartRadiusMultiplier) * (float) Math.Min(elapsed / flashSeconds, 1);

            _lights.SetEnergy(textures.LightEntity, peak * flash * fade, light);
            _lights.SetRadius(textures.LightEntity, visuals.Intensity.Count * grow, light);
        }
    }

    private static float SmoothStep(double from, double to, double value)
    {
        if (to <= from)
            return value >= to ? 1 : 0;

        var x = Math.Clamp((value - from) / (to - from), 0, 1);
        return (float) (x * x * (3 - 2 * x));
    }
}
