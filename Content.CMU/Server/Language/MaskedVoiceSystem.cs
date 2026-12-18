using Content.Server._RMC14.Marines.Roles.Ranks;
using Content.Server.CMU14.Callsigns;
using Content.Server.CMU14.Radio;
using Content.Shared._RMC14.Language.Components;
using Content.Shared.Chat;
using Content.Shared.CMU14.Language;
using Content.Shared.IdentityManagement;
using Content.Shared.IdentityManagement.Components;

namespace Content.Server.CMU14.Language;

public sealed partial class MaskedVoiceSystem : EntitySystem
{
    [Dependency] private IdentitySystem _identity = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<IdentityComponent, FaceCoverageUpdatedEvent>(OnCoverageUpdated);
        SubscribeNetworkEvent<SetMaskedVoiceEvent>(OnSetMaskedVoice);
        SubscribeLocalEvent<MaskedVoiceComponent, TransformSpeakerNameEvent>(OnSpeakerName,
            after: [typeof(RankSystem)], before: [typeof(AU14CallsignSystem), typeof(ANPRCRadioSystem)]);
    }

    private void OnCoverageUpdated(Entity<IdentityComponent> ent, ref FaceCoverageUpdatedEvent args)
    {
        if (args.Hidden)
            EnsureComp<MaskedVoiceComponent>(ent);
        else
            RemComp<MaskedVoiceComponent>(ent);
    }

    private void OnSetMaskedVoice(SetMaskedVoiceEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } speaker ||
            !TryComp<MaskedVoiceComponent>(speaker, out var voice) || voice.Enabled == message.Enabled ||
            !HasComp<LanguageComponent>(speaker) || message.Enabled && !_identity.GetIdentityVisibility(speaker).Cancelled)
            return;

        voice.Enabled = message.Enabled;
        Dirty(speaker, voice);
    }

    public string? GetMaskedName(EntityUid speaker)
    {
        if (CompOrNull<MaskedVoiceComponent>(speaker) is not { Enabled: true } ||
            !_identity.GetIdentityVisibility(speaker).Cancelled)
            return null;

        return Loc.GetString("cmu-masked-voice-name");
    }

    private void OnSpeakerName(Entity<MaskedVoiceComponent> ent, ref TransformSpeakerNameEvent args)
    {
        if (GetMaskedName(ent) is { } name)
            args.VoiceName = name;
    }
}
