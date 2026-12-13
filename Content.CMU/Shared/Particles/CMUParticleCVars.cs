// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Shared.Configuration;

namespace Content.Shared.CMU14.Particles;

[CVarDefs]
public sealed class CMUParticleCVars
{
    /// <summary>
    /// Particle effect quality. 0=Off, 1=Low (25%), 2=Medium (50%), 3=High (100%).
    /// IgnoreQualitySettings particles always render at full quality.
    /// </summary>
    public static readonly CVarDef<int> CMUParticleQuality =
        CVarDef.Create("cmu.particles_quality", 3, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>Maximum live particles across all emitters. Overridden by ParticleQuality presets.</summary>
    public static readonly CVarDef<int> CMUParticleGlobalBudget =
        CVarDef.Create("cmu.particles_global_budget", 8000, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>Max IgnoreQualitySettings emitters allowed while ParticleQuality is off.</summary>
    public static readonly CVarDef<int> CMUParticleIgnoreQualityMaxEmitters =
        CVarDef.Create("cmu.particles_ignore_quality_max_emitters", 8, CVar.CLIENTONLY | CVar.ARCHIVE);
}
