// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using System.Numerics;
using Content.Shared.CMU14.Particles;
using Robust.Shared.Prototypes;

// ReSharper disable CheckNamespace
namespace Content.Shared.Explosion.Components;

public sealed partial class ExplosionVisualsComponent
{
    public TimeSpan CMUStartTime;
    public EntProtoId<ExplosionParticlesComponent>? CMUParticlesOverride;
    public Vector2? CMUDirection;
}
