using Robust.Client.UserInterface;
using Robust.Shared.Audio.Components;

namespace Content.Client.CMU14.Replay;

/// <summary>Remember creation time only. Admission to a recording requires an audible source later.</summary>
public sealed partial class CMUReplayAudioSystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AudioComponent, ComponentInit>(OnInit);
    }

    private void OnInit(EntityUid uid, AudioComponent component, ComponentInit args)
    {
        _ui.GetUIController<CMUReplayUIController>().SoundStarted(uid);
    }
}
