using Content.Server.Chat.Systems;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe;
using Content.Shared.Actions;
using Content.Shared.Chat;
using Content.Shared.Chat.Prototypes;
using Content.Shared.Mobs;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using WorkingJoeVoiceActionEvent = Content.Shared.CMU14.Threats.Mobs.WorkingJoe.WorkingJoeVoiceActionEvent;
using WorkingJoeVoiceComponent = Content.Shared.CMU14.Threats.Mobs.WorkingJoe.WorkingJoeVoiceComponent;

namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe;

public sealed partial class WorkingJoeVoiceSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<WorkingJoeVoiceComponent, PlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<WorkingJoeVoiceComponent, PlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<WorkingJoeVoiceComponent, WorkingJoeVoiceActionEvent>(OnAction);
        SubscribeLocalEvent<WorkingJoeVoiceComponent, WorkingJoePlayLineMessage>(OnPlayLine);
        SubscribeLocalEvent<WorkingJoeVoiceComponent, MobStateChangedEvent>(OnMobStateChanged);
    }

    private void OnPlayerAttached(Entity<WorkingJoeVoiceComponent> ent, ref PlayerAttachedEvent args)
    {
        _actions.AddAction(ent.Owner, ref ent.Comp.ActionEntity, ent.Comp.Action);
    }

    private void OnPlayerDetached(Entity<WorkingJoeVoiceComponent> ent, ref PlayerDetachedEvent args)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.ActionEntity);
    }

    private void OnAction(Entity<WorkingJoeVoiceComponent> ent, ref WorkingJoeVoiceActionEvent args)
    {
        _ui.TryToggleUi(ent.Owner, WorkingJoeVoiceUiKey.Key, args.Performer);
        args.Handled = true;
    }

    private void OnPlayLine(Entity<WorkingJoeVoiceComponent> ent, ref WorkingJoePlayLineMessage args)
    {
        if (!_proto.TryIndex(args.EmoteId, out EmotePrototype? emote))
            return;

        // RuCM edit start
        if (emote.Whitelist?.Tags == null || !emote.Whitelist.Tags.Contains(ent.Comp.VoiceTag))
            return;

        string soundId = ent.Comp.SoundPrefix + args.EmoteId;
        if (!_proto.HasIndex<SoundCollectionPrototype>(soundId))
            return;
        // RuCM edit end

        if (emote.ChatMessages.Count > 0)
        {
            string msg = Loc.GetString(_random.Pick(emote.ChatMessages));
            _chat.TrySendInGameICMessage(ent.Owner,
                msg,
                InGameICChatType.Speak,
                ChatTransmitRange.Normal,
                nameOverride: null);
        }

        // string soundId = ent.Comp.SoundPrefix + args.EmoteId; // RuCM edit: moved above for validation
        var sound = new SoundCollectionSpecifier(soundId);
        _audio.PlayPvs(sound, ent.Owner);
    }

    private void OnMobStateChanged(Entity<WorkingJoeVoiceComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
            return;

        if (ent.Comp.DeathSounds.Count == 0)
            return;

        var soundId = _random.Pick(ent.Comp.DeathSounds);
        var sound = new SoundCollectionSpecifier(soundId, AudioParams.Default.WithVolume(6f));
        _audio.PlayPvs(sound, ent.Owner);
    }
}
