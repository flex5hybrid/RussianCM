// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Client.CMU14.Particles;
using Content.Shared.Explosion;
using Content.Shared.Explosion.Components;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Utility;

// ReSharper disable CheckNamespace
namespace Content.Client.Explosion;

/// <summary>Particle explosions: their visual clock and their smoke and spark frames.</summary>
public sealed partial class ExplosionOverlaySystem
{
    [Dependency] private ParticleSystem _particles = default!;

    private static void CMUHandleState(ExplosionVisualsComponent component, ExplosionVisualsState state)
    {
        component.CMUStartTime = state.CMUStartTime;
        component.CMUParticlesOverride = state.CMUParticlesOverride;
        component.CMUDirection = state.CMUDirection;
    }

    private void CMUInitTextures(EntityUid uid, ExplosionVisualsTexturesComponent textures, ExplosionPrototype type)
    {
        textures.CMUType = type;
        textures.CMUSeed = uid.Id;
        if (type.PowerPerIntensity <= 0)
            return;

        AddAllFrames(textures.CMUSmokeFrames, type.TexturePath, type.SmokeStates);
        if (type.SparkTexturePath is { } sparkPath)
            AddAllFrames(textures.CMUSparkFrames, sparkPath, type.SparkStates);
    }

    /// <summary>Particle explosions stretch their smoke texture, so they get smooth frames.</summary>
    private Texture[] CMUFireFrames(ExplosionPrototype type, RSI rsi, RSI.State state)
    {
        var frames = state.GetFrames(RsiDirection.South);
        if (type.PowerPerIntensity <= 0)
            return frames;

        return _particles.GetSmoothFrames(type.TexturePath, state.StateId.Name ?? string.Empty, rsi.Size, frames.Length) ?? frames;
    }

    private void AddAllFrames(List<Texture> frames, ResPath path, List<string> states)
    {
        var rsi = _resCache.GetResource<RSIResource>(path).RSI;
        foreach (var state in rsi)
        {
            var name = state.StateId.Name ?? string.Empty;
            if (states.Count > 0 && !states.Contains(name))
                continue;

            var atlas = state.GetFrames(RsiDirection.South);
            frames.AddRange(_particles.GetSmoothFrames(path, name, rsi.Size, atlas.Length) ?? atlas);
        }
    }
}
