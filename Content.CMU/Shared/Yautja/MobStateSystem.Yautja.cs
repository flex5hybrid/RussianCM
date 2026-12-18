using Content.Shared.CMU14.Yautja;
using Content.Shared.Emoting;
using Content.Shared.Mobs.Components;

namespace Content.Shared.Mobs.Systems;

public partial class MobStateSystem
{
    private void OnEmoteAttempt(EntityUid uid, MobStateComponent component, EmoteAttemptEvent args)
    {
        if (IsCritical(uid, component) && HasComp<YautjaComponent>(uid))
            return;

        CheckAct(uid, component, args);
    }
}
