// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared._RMC14.Chemistry.Reagent;
using Content.Shared.Body.Components;

using Content.Shared.Body.Systems;

namespace Content.Shared.CMU14.Particles;

public sealed partial class ParticleBloodColorSystem : EntitySystem
{
    [Dependency] private RMCReagentSystem _reagent = default!;
    [Dependency] private BloodstreamSystem _bloodstream = default!; // CMU14

    public bool TryGetBloodColor(EntityUid uid, out Color color)
    {
        if (TryComp(uid, out ParticleBloodColorComponent? blood))
        {
            color = blood.Color;
            return true;
        }

        if (TryComp(uid, out BloodstreamComponent? bloodstream) &&
            _bloodstream.TryGetPrimaryReferenceReagent((uid, bloodstream), out var bloodReagent) && // CMU14: newer bloodstream API
            _reagent.TryIndex(bloodReagent, out var reagent))
        {
            color = reagent.SubstanceColor;
            return true;
        }

        color = default;
        return false;
    }

    public bool TryGetHitBloodColor(EntityUid uid, out Color color)
    {
        if (TryComp(uid, out ParticleBloodColorComponent? blood) && !blood.SplatterOnHit)
        {
            color = default;
            return false;
        }

        return TryGetBloodColor(uid, out color);
    }
}
