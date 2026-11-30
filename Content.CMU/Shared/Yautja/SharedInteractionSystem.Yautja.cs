using Content.Shared.CMU14.Yautja;
using Content.Shared.Mobs.Systems;

namespace Content.Shared.Interaction;

public abstract partial class SharedInteractionSystem
{
    [Dependency] private MobStateSystem _yautjaMobState = default!;
    [Dependency] private YautjaPowerSystem _yautjaPower = default!;

    private bool CanUseCriticalYautjaAudioPanel(BoundUserInterfaceMessageAttempt ev)
    {
        return ev.UiKey is YautjaAudioPanelUIKey.Key
            && ev.Message is OpenBoundInterfaceMessage or YautjaAudioPanelEmoteMsg
            && HasComp<YautjaComponent>(ev.Actor)
            && _yautjaMobState.IsCritical(ev.Actor)
            && _yautjaPower.TryGetWornBracer(ev.Actor, out var bracer)
            && bracer.Owner == ev.Target
            && _actionBlockerSystem.CanEmote(ev.Actor);
    }
}
