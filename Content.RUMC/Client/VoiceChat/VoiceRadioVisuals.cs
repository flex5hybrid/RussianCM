using Content.Shared.CMU14.Radio;
using Robust.Client.GameObjects;
using Robust.Shared.Utility;

namespace Content.Client._RuCM.VoiceChat;

public sealed class VoiceRadioVisuals : EntitySystem
{
    [Dependency] private SpriteSystem _sprites = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUVoiceRadioComponent, ComponentStartup>(OnStartup);
    }

    private void OnStartup(Entity<CMUVoiceRadioComponent> radio, ref ComponentStartup args)
    {
        // Legacy role variants keep their identifiers and keys, but appear as portable radios.
        if (!radio.Comp.ReplaceHeadsetSprite || !TryComp(radio, out SpriteComponent? sprite)
            || !_sprites.LayerExists((radio.Owner, sprite), 0))
            return;

        var sheet = radio.Comp.Military
            ? "_RMC14/Objects/Devices/communication.rsi"
            : "_RMC14/Objects/Devices/radio.rsi";
        var entity = (radio.Owner, sprite);
        _sprites.LayerSetRsi(entity, 0, new ResPath(sheet), "walkietalkie");
    }
}
