using Content.Shared._RMC14.Language.Components;
using Content.Shared.CMU14.Language;
using Robust.Client.Player;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._RMC14.UserInterface.Systems.Language;

public sealed class MaskVoiceCheckBox : CheckBox
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IEntityManager _entities = default!;

    public MaskVoiceCheckBox()
    {
        IoCManager.InjectDependencies(this);
        Text = Loc.GetString("cmu-mask-voice-toggle");
        ToolTip = Loc.GetString("cmu-mask-voice-tooltip");
        Disabled = true;
        OnToggled += args => _entities.EntityNetManager.SendSystemNetworkMessage(new SetMaskedVoiceEvent(args.Pressed));
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        var speaker = _player.LocalEntity;
        var voice = _entities.GetComponentOrNull<MaskedVoiceComponent>(speaker);
        Disabled = voice == null || !_entities.HasComponent<LanguageComponent>(speaker);
        Pressed = voice?.Enabled == true;
    }
}
