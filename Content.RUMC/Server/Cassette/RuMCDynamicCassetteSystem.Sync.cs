using Content.Shared._RuMC14.Cassette;
using Content.Shared._RMC14.Cassette;
using Content.Shared._RuMC14.Cassette;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server._RuMC14.Cassette;

public sealed partial class RuMCDynamicCassetteSystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    private readonly Dictionary<TrackDelivery, TimeSpan> _trackDeliveryDeadlines = new();
    private readonly Dictionary<EntityUid, DynamicPlayback> _playbacks = new();
    private readonly Dictionary<PlaybackListener, ListenerStream> _listenerStreams = new();
    private readonly List<EntityUid> _playbacksToStop = new();
    private readonly List<PlaybackListener> _listenerStreamsToStop = new();
    private readonly List<PlaybackListener> _listenerRemovalScratch = new();
    private readonly List<TrackDelivery> _deliveryRemovalScratch = new();

    private void OnPublicPlayback(Entity<CassettePlayerComponent> player, ref RuMCPublicCassettePlaybackEvent args)
    {
        if (!TryComp(args.Cassette, out RuMCDynamicCassetteComponent? cassette) ||
            args.Track < 0 ||
            args.Track >= cassette.Tracks.Count)
        {
            return;
        }

        StopPlayback(player);
        _playbacks[player] = new DynamicPlayback(cassette.Tracks[args.Track], _timing.CurTime);
        args.Handled = true;
    }

    internal void OnTrackReady(RuMCCassetteTrackReadyMsg message)
    {
        if (!_players.TryGetSessionByChannel(message.MsgChannel, out var session) ||
            !_tracks.ContainsKey(message.TrackId) ||
            !RemovePendingDelivery(new TrackDelivery(session.UserId, message.TrackId)))
        {
            return;
        }

        GetClientTracks(session.UserId).Add(message.TrackId);
    }

    private void QueueTracksInRangeRuMC()
    {
        if (_tracks.Count == 0 || _clientTrackCachesReceived.Count == 0)
            return;

        foreach (var (speaker, playback) in _playbacks)
        {
            if (!TryGetPlaybackPlayer(speaker, playback, out var player))
                continue;

            var deliveryRange = player.AudioParams.MaxDistance + 2f;
            foreach (var userId in _clientTrackCachesReceived)
            {
                if (!_players.TryGetSessionById(userId, out var session) ||
                    session.Status is SessionStatus.Disconnected or SessionStatus.Zombie ||
                    session.AttachedEntity is not { } user ||
                    !_transform.InRange(user, speaker, deliveryRange))
                {
                    continue;
                }

                var clientTracks = GetClientTracks(userId);
                if (clientTracks.Contains(playback.TrackId))
                {
                    EnsureListenerStream(speaker, player, playback, session);
                    continue;
                }

                var delivery = new TrackDelivery(userId, playback.TrackId);
                if (!_tracks.ContainsKey(playback.TrackId) ||
                    _pendingTrackDeliveries.Count >= MaxPendingTrackDeliveries ||
                    !ExpectTrackReady(delivery))
                {
                    continue;
                }

                _trackDeliveries.Enqueue(delivery);
            }
        }
    }

    private void DeliverNextTrackRuMC()
    {
        while (_trackDeliveries.TryDequeue(out var delivery))
        {
            if (!_pendingTrackDeliveries.Contains(delivery))
                continue;

            if (!_clientTrackCachesReceived.Contains(delivery.UserId) ||
                !_players.TryGetSessionById(delivery.UserId, out var session) ||
                session.AttachedEntity is not { } user ||
                !_tracks.TryGetValue(delivery.TrackId, out var trackData) ||
                GetClientTracks(delivery.UserId).Contains(delivery.TrackId) ||
                !IsTrackInRange(user, delivery.TrackId))
            {
                RemovePendingDelivery(delivery);
                continue;
            }

            _net.ServerSendMessage(new RuMCCassetteTrackDataMsg
            {
                TrackId = delivery.TrackId,
                Data = trackData,
            }, session.Channel);
            return;
        }
    }

    private bool IsTrackInRange(EntityUid user, Guid trackId)
    {
        foreach (var (speaker, playback) in _playbacks)
        {
            if (playback.TrackId != trackId ||
                !TryGetPlaybackPlayer(speaker, playback, out var player))
                continue;

            if (_transform.InRange(user, speaker, player.AudioParams.MaxDistance + 2f))
                return true;
        }

        return false;
    }

    private void SynchronizePlaybacks()
    {
        _playbacksToStop.Clear();
        foreach (var (speaker, playback) in _playbacks)
        {
            if (!TryGetPlaybackPlayer(speaker, playback, out var player) ||
                player.State == AudioState.Stopped)
            {
                _playbacksToStop.Add(speaker);
                continue;
            }

            if (playback.State != player.State)
            {
                playback.SetState(player.State, _timing.CurTime);
                foreach (var (listener, stream) in _listenerStreams)
                {
                    if (listener.Speaker == speaker && !TerminatingOrDeleted(stream.Audio))
                        _audio.SetState(stream.Audio, player.State);
                }
            }
        }

        foreach (var speaker in _playbacksToStop)
        {
            StopPlayback(speaker);
        }

        _listenerStreamsToStop.Clear();
        foreach (var (listener, stream) in _listenerStreams)
        {
            if (!_playbacks.TryGetValue(listener.Speaker, out var playback) ||
                playback.TrackId != stream.TrackId ||
                !_players.TryGetSessionById(listener.UserId, out var session) ||
                session.AttachedEntity is not { } user ||
                !TryGetPlaybackPlayer(listener.Speaker, playback, out var player) ||
                !_transform.InRange(user, listener.Speaker, player.AudioParams.MaxDistance + 2f))
            {
                _listenerStreamsToStop.Add(listener);
            }
        }

        foreach (var listener in _listenerStreamsToStop)
        {
            StopListenerStream(listener);
        }
    }

    private bool TryGetPlaybackPlayer(EntityUid speaker,
        DynamicPlayback playback,
        out CassettePlayerComponent player)
    {
        if (!TryComp(speaker, out CassettePlayerComponent? resolvedPlayer))
        {
            player = null!;
            return false;
        }

        player = resolvedPlayer;
        if (!HasComp<RuMCPublicCassettePlayerComponent>(speaker) ||
            !_containers.TryGetContainer(speaker, player.ContainerId, out var container) ||
            !container.ContainedEntities.TryFirstOrNull(out var cassette) ||
            !TryComp(cassette, out RuMCDynamicCassetteComponent? dynamicCassette) ||
            player.Tape < 0 ||
            player.Tape >= dynamicCassette.Tracks.Count ||
            dynamicCassette.Tracks[player.Tape] != playback.TrackId)
        {
            player = null!;
            return false;
        }

        return true;
    }

    private void EnsureListenerStream(EntityUid speaker,
        CassettePlayerComponent player,
        DynamicPlayback playback,
        ICommonSession session)
    {
        var listener = new PlaybackListener(speaker, session.UserId);
        if (_listenerStreams.TryGetValue(listener, out var existing))
        {
            if (existing.TrackId == playback.TrackId && !TerminatingOrDeleted(existing.Audio))
                return;

            StopListenerStream(listener);
        }

        if (playback.State != AudioState.Playing)
            return;

        var sound = new SoundPathSpecifier(RuMCDynamicCassetteLimits.FullPath(playback.TrackId));
        var duration = _audio.GetAudioLength(_audio.ResolveSound(sound));
        var position = playback.Position(_timing.CurTime);
        if (!player.AudioParams.Loop && position >= duration)
            return;

        if (player.AudioParams.Loop && duration > TimeSpan.Zero)
            position = TimeSpan.FromTicks(position.Ticks % duration.Ticks);

        if (_audio.PlayEntity(sound, session, speaker, player.AudioParams) is not { } audio)
            return;

        _audio.SetPlaybackPosition(audio, (float) position.TotalSeconds);
        _listenerStreams[listener] = new ListenerStream(playback.TrackId, audio.Entity);
    }

    private void StopPlayback(EntityUid speaker)
    {
        _playbacks.Remove(speaker);
        _listenerRemovalScratch.Clear();
        foreach (var listener in _listenerStreams.Keys)
        {
            if (listener.Speaker == speaker)
                _listenerRemovalScratch.Add(listener);
        }

        foreach (var listener in _listenerRemovalScratch)
        {
            StopListenerStream(listener);
        }
    }

    private void RemoveClientPlayback(NetUserId userId)
    {
        _listenerRemovalScratch.Clear();
        foreach (var listener in _listenerStreams.Keys)
        {
            if (listener.UserId == userId)
                _listenerRemovalScratch.Add(listener);
        }

        foreach (var listener in _listenerRemovalScratch)
        {
            StopListenerStream(listener);
        }
    }

    private void StopListenerStream(PlaybackListener listener)
    {
        if (!_listenerStreams.Remove(listener, out var stream))
            return;

        if (!TerminatingOrDeleted(stream.Audio))
            _audio.Stop(stream.Audio);
    }

    private void RemovePendingDeliveries(NetUserId userId)
    {
        _deliveryRemovalScratch.Clear();
        foreach (var delivery in _pendingTrackDeliveries)
        {
            if (delivery.UserId == userId)
                _deliveryRemovalScratch.Add(delivery);
        }

        foreach (var delivery in _deliveryRemovalScratch)
        {
            RemovePendingDelivery(delivery);
        }
    }

    private bool ExpectTrackReady(TrackDelivery delivery)
    {
        if (!_pendingTrackDeliveries.Add(delivery))
            return false;

        _trackDeliveryDeadlines[delivery] = _timing.CurTime + TimeSpan.FromSeconds(30);
        return true;
    }

    private bool RemovePendingDelivery(TrackDelivery delivery)
    {
        _trackDeliveryDeadlines.Remove(delivery);
        return _pendingTrackDeliveries.Remove(delivery);
    }

    private readonly record struct PlaybackListener(EntityUid Speaker, NetUserId UserId);
    private readonly record struct ListenerStream(Guid TrackId, EntityUid Audio);

    private sealed class DynamicPlayback(Guid trackId, TimeSpan startedAt)
    {
        public readonly Guid TrackId = trackId;
        public AudioState State = AudioState.Playing;
        private readonly TimeSpan _startedAt = startedAt;
        private TimeSpan _pausedDuration;
        private TimeSpan? _pausedAt;

        public void SetState(AudioState state, TimeSpan now)
        {
            if (state == AudioState.Paused && State == AudioState.Playing)
                _pausedAt = now;
            else if (state == AudioState.Playing && State == AudioState.Paused && _pausedAt is { } pausedAt)
                _pausedDuration += now - pausedAt;

            State = state;
        }

        public TimeSpan Position(TimeSpan now)
        {
            var end = State == AudioState.Paused && _pausedAt is { } pausedAt ? pausedAt : now;
            return end - _startedAt - _pausedDuration;
        }
    }
}
