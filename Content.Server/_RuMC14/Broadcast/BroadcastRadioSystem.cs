using System.Linq;
using Content.Server.Administration;
using Content.Server.Chat.Managers;
using Content.Shared.ActionBlocker;
using Content.Shared.Audio.Jukebox;
using Content.Shared.Chat;
using Content.Shared.GameTicking;
using Content.Shared.Interaction;
using Content.Shared.Radio;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Content.Shared._RuMC14.Broadcast;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._RuMC14.Broadcast;

public sealed partial class BroadcastRadioSystem : EntitySystem
{
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private QuickDialogSystem _dialogs = default!;
    [Dependency] private IChatManager _chat = default!;

    private static readonly ProtoId<RadioChannelPrototype>[] Channels = ["RuCMBroadcastNews", "RuCMBroadcastMusic", "RuCMBroadcastCommunity"];
    private static readonly float[] Gains = [-18, -9, 0];
    private readonly Dictionary<NetUserId, Playback> _playback = new();
    private TimeSpan _nextUpdate;

    private readonly record struct Playback(EntityUid Station, TimeSpan Started, int Volume, EntityUid Audio);
    internal readonly record struct Reception(EntityUid Station, BroadcastRadioComponent Radio, int Volume);

    public override void Initialize()
    {
        SubscribeLocalEvent<BroadcastRadioComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeLocalEvent<BroadcastRadioComponent, AnchorStateChangedEvent>(OnAnchorChanged);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => StopBroadcasts());
    }

    private void OnAnchorChanged(Entity<BroadcastRadioComponent> radio, ref AnchorStateChangedEvent args)
    {
        if (!Transform(radio).Anchored && !radio.Comp.Portable)
            radio.Comp.Enabled = false;
    }

    private void OnVerbs(Entity<BroadcastRadioComponent> radio, ref GetVerbsEvent<Verb> args)
    {
        if (!args.CanAccess || !args.CanInteract || (!radio.Comp.Portable && !Transform(radio).Anchored))
            return;

        var device = radio.Comp;
        var user = args.User;
        var verbs = args.Verbs;
        var toggle = device.Mode == BroadcastRadioMode.Transmitter
            ? device.Enabled ? "rumc-broadcast-stop" : "rumc-broadcast-start"
            : device.Enabled ? "rumc-broadcast-disable" : "rumc-broadcast-enable";
        verbs.Add(new Verb { Text = Loc.GetString(toggle), Act = () => ChangePower(radio) });
        foreach (var id in Channels)
        {
            var channel = ProtoMan.Index(id);
            verbs.Add(new Verb
            {
                Text = Loc.GetString("rumc-broadcast-tune", ("channel", channel.LocalizedName), ("frequency", channel.Frequency.ToString())),
                Disabled = device.Channel == id,
                Act = () =>
                {
                    device.Channel = id;
                    if (device.Mode == BroadcastRadioMode.Transmitter)
                        device.Enabled = false;
                },
            });
        }

        switch (device.Mode)
        {
            case BroadcastRadioMode.Receiver:
                verbs.Add(new Verb
                {
                    Text = Loc.GetString("rumc-broadcast-volume", ("percent", (device.VolumeIndex + 1) * 100 / Gains.Length)),
                    Act = () => device.VolumeIndex = (device.VolumeIndex + 1) % Gains.Length,
                });
                break;
            case BroadcastRadioMode.Transmitter:
                verbs.Add(new Verb
                {
                    Text = Loc.GetString("rumc-broadcast-text"),
                    Disabled = !device.Enabled,
                    Act = () => OpenAnnouncement(radio, user),
                });
                verbs.Add(new Verb
                {
                    Text = Loc.GetString("rumc-broadcast-text-only"),
                    Disabled = device.Track == null,
                    Act = () => SelectTrack(radio, null),
                });
                foreach (var track in device.Catalog)
                {
                    verbs.Add(new Verb
                    {
                        Text = Loc.GetString("rumc-broadcast-track", ("track", ProtoMan.Index(track).Name)),
                        Disabled = track == device.Track,
                        Act = () => SelectTrack(radio, track),
                    });
                }
                break;
        }
    }

    private void SelectTrack(Entity<BroadcastRadioComponent> radio, ProtoId<JukeboxPrototype>? track)
    {
        radio.Comp.Track = track;
        if (radio.Comp.Enabled)
            StartPlayback(radio.Comp);
    }

    private void ChangePower(Entity<BroadcastRadioComponent> radio)
    {
        if (radio.Comp.Mode == BroadcastRadioMode.Transmitter && !radio.Comp.Enabled)
        {
            var query = EntityQueryEnumerator<BroadcastRadioComponent>();
            while (query.MoveNext(out var uid, out var other))
            {
                if (other.Mode == BroadcastRadioMode.Transmitter && other.Enabled && other.Channel == radio.Comp.Channel &&
                    Nearby(uid, radio, Math.Max(other.Range, radio.Comp.Range)))
                    return;
            }

            StartPlayback(radio.Comp);
        }

        radio.Comp.Enabled = !radio.Comp.Enabled;
    }

    private void StartPlayback(BroadcastRadioComponent radio)
    {
        radio.StartedAt = _timing.CurTime;
        radio.EndsAt = radio.Track is {} id
            ? radio.StartedAt + _audio.GetAudioLength(_audio.ResolveSound(ProtoMan.Index(id).Path))
            : null;
    }

    private void OpenAnnouncement(Entity<BroadcastRadioComponent> radio, EntityUid user)
    {
        if (!_players.TryGetSessionByEntity(user, out var session))
            return;

        _dialogs.OpenDialog<string>(session, Loc.GetString("rumc-broadcast-text"), Loc.GetString("rumc-broadcast-text-label"), input =>
        {
            if (TerminatingOrDeleted(radio) || session.AttachedEntity != user || !radio.Comp.Enabled ||
                !Transform(radio).Anchored || !_blocker.CanInteract(user, radio) ||
                !_interaction.InRangeUnobstructed(user, radio.Owner) || _timing.CurTime < radio.Comp.NextAnnouncement)
                return;

            var message = input.Trim();
            if (message.Length is 0 or > 240 || message.Any(char.IsControl))
                return;

            radio.Comp.NextAnnouncement = _timing.CurTime + TimeSpan.FromSeconds(12);
            var channel = ProtoMan.Index(radio.Comp.Channel);
            var line = Loc.GetString("rumc-broadcast-announcement", ("channel", channel.LocalizedName),
                ("message", message));
            var listeners = GatherReception(radio.Owner);
            foreach (var player in _players.Sessions)
            {
                if (listeners.ContainsKey(player.UserId))
                    _chat.ChatMessageToOne(ChatChannel.Radio, line, FormattedMessage.EscapeText(line), user, false, player.Channel, author: session.UserId);
            }
        });
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextUpdate)
            return;
        _nextUpdate = _timing.CurTime + TimeSpan.FromSeconds(0.5);

        var reception = GatherReception();
        foreach (var (userId, old) in _playback.ToArray())
        {
            if (reception.TryGetValue(userId, out var current) && current.Station == old.Station &&
                current.Radio.Track != null && current.Radio.StartedAt == old.Started && current.Volume == old.Volume && Exists(old.Audio))
                continue;

            _audio.Stop(old.Audio);
            _playback.Remove(userId);
        }

        foreach (var player in _players.Sessions)
        {
            if (_playback.ContainsKey(player.UserId) || !reception.TryGetValue(player.UserId, out var signal) ||
                signal.Radio.Track is not {} track || signal.Radio.EndsAt <= _timing.CurTime)
                continue;

            var sound = ProtoMan.Index(track).Path;
            if (_audio.PlayGlobal(sound, player, sound.Params.AddVolume(Gains[signal.Volume])) is not {} audio)
                continue;

            _audio.SetPlaybackPosition(audio.Entity, (float) (_timing.CurTime - signal.Radio.StartedAt).TotalSeconds);
            _playback.Add(player.UserId, new Playback(signal.Station, signal.Radio.StartedAt, signal.Volume, audio.Entity));
        }
    }

    public int StopBroadcasts()
    {
        var stopped = 0;
        var devices = EntityQueryEnumerator<BroadcastRadioComponent>();
        while (devices.MoveNext(out var device))
        {
            if (device.Mode != BroadcastRadioMode.Transmitter || !device.Enabled)
                continue;

            device.Enabled = false;
            stopped++;
        }

        foreach (var old in _playback.Values)
            _audio.Stop(old.Audio);
        _playback.Clear();
        return stopped;
    }

    internal Dictionary<NetUserId, Reception> GatherReception(EntityUid? announcement = null)
    {
        var result = new Dictionary<NetUserId, Reception>();
        var devices = new List<Entity<BroadcastRadioComponent>>();
        var query = EntityQueryEnumerator<BroadcastRadioComponent>();
        while (query.MoveNext(out var id, out var device))
        {
            if (!device.Enabled || (!device.Portable && !Transform(id).Anchored))
                continue;
            if (device.Mode == BroadcastRadioMode.Transmitter && device.EndsAt <= _timing.CurTime)
                device.Track = null;

            devices.Add((id, device));
        }

        foreach (var transmitter in devices.Where(device => device.Comp.Mode == BroadcastRadioMode.Transmitter).OrderBy(device => device.Owner.Id))
        {
            // Text is routed per sender. Only active tracks compete for the audio stream.
            if (announcement is { } sender ? transmitter.Owner != sender : transmitter.Comp.Track == null)
                continue;

            var channel = ProtoMan.Index(transmitter.Comp.Channel);
            if (!Receives(transmitter, transmitter, channel))
                continue;

            var nodes = new List<Entity<BroadcastRadioComponent>> { transmitter };
            var repeaters = devices.Where(device => device.Comp.Mode == BroadcastRadioMode.Repeater &&
                device.Comp.Channel == transmitter.Comp.Channel).ToList();
            for (var i = 0; i < nodes.Count; i++)
            {
                var from = nodes[i];
                for (var relay = repeaters.Count - 1; relay >= 0; relay--)
                {
                    var peer = repeaters[relay];
                    if (!Nearby(from, peer, from.Comp.Range) || !Receives(from, peer, channel))
                        continue;

                    nodes.Add(peer);
                    repeaters.RemoveAt(relay);
                }
            }

            foreach (var receiver in devices.Where(device => device.Comp.Mode == BroadcastRadioMode.Receiver &&
                         device.Comp.Channel == transmitter.Comp.Channel))
            {
                if (!nodes.Any(node => Nearby(node, receiver, node.Comp.Range) && Receives(node, receiver, channel)))
                    continue;

                foreach (var player in _players.Sessions)
                {
                    if (player.AttachedEntity is not {} listener || !Nearby(receiver, listener, receiver.Comp.Range))
                        continue;

                    var signal = new Reception(transmitter, transmitter.Comp, receiver.Comp.VolumeIndex);
                    if (!result.TryGetValue(player.UserId, out var old) || (old.Station == signal.Station && old.Volume < signal.Volume))
                        result[player.UserId] = signal;
                }
            }
        }

        return result;
    }

    private bool Nearby(EntityUid a, EntityUid b, float range)
    {
        var one = _transform.ToMapCoordinates(Transform(a).Coordinates);
        var two = _transform.ToMapCoordinates(Transform(b).Coordinates);
        return one.MapId != MapId.Nullspace && one.MapId == two.MapId &&
            (one.Position - two.Position).LengthSquared() <= range * range;
    }

    private bool Receives(EntityUid from, EntityUid to, RadioChannelPrototype channel)
    {
        var attempt = new RadioReceiveAttemptEvent(channel, from, to);
        RaiseLocalEvent(ref attempt);
        return !attempt.Cancelled;
    }
}
