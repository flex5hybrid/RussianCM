using Content.Shared._RuMC14.Cassette;
using Content.Shared.GameTicking;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared._RMC14.Cassette;
using Content.Shared._RuMC14.Cassette;
using Content.Server._RMC14.Cassette;
using Robust.Server.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.ContentPack;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._RuMC14.Cassette;

public sealed partial class RuMCDynamicCassetteSystem : EntitySystem
{
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly MetaDataSystem _metaData = default!;
    [Dependency] private readonly IServerNetManager _net = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IResourceManager _resources = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly CassetteSystem _cassette = default!;

    private readonly MemoryContentRoot _content = new();
    private readonly Dictionary<Guid, byte[]> _tracks = new();
    private readonly Dictionary<Guid, UploadPermit> _permits = new();
    private readonly Dictionary<Guid, PendingUpload> _uploads = new();
    private readonly Dictionary<NetUserId, Guid> _activePermits = new();
    private readonly Dictionary<NetUserId, TimeSpan> _lastPermits = new();
    private readonly Dictionary<NetUserId, int> _userStoredBytes = new();
    private readonly Dictionary<NetUserId, HashSet<Guid>> _clientTracks = new();
    private readonly HashSet<NetUserId> _clientTrackCachesReceived = new();
    private readonly Dictionary<NetUserId, CacheRequest> _cacheRequests = new();
    private readonly Queue<TrackDelivery> _trackDeliveries = new();
    private readonly HashSet<TrackDelivery> _pendingTrackDeliveries = new();
    private int _storedBytes;
    private int _pendingUploadBytes;
    private TimeSpan _nextTrackDelivery;
    private TimeSpan _nextTrackScan;

    private const int MaxPendingTrackDeliveries = 256;

    public override void Initialize()
    {
        base.Initialize();

        _resources.AddRoot(RuMCDynamicCassetteLimits.ContentPrefix, _content);
        _players.PlayerStatusChanged += OnPlayerStatusChanged;

        SubscribeLocalEvent<RuMCDynamicCassetteComponent, GotEquippedHandEvent>(OnCassettePickedUp);
        SubscribeLocalEvent<CassettePlayerComponent, RuMCPublicCassettePlaybackEvent>(OnPublicPlayback);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestart);
    }

    public override void Shutdown()
    {
        _players.PlayerStatusChanged -= OnPlayerStatusChanged;
        ClearTracks();
        base.Shutdown();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime >= _nextTrackDelivery)
        {
            _nextTrackDelivery = _timing.CurTime + TimeSpan.FromMilliseconds(100);
            SynchronizePlaybacks();
            DeliverNextTrackRuMC();
        }

        if (_timing.CurTime >= _nextTrackScan)
        {
            _nextTrackScan = _timing.CurTime + TimeSpan.FromMilliseconds(500);
            RemoveExpiredTransfers();
            QueueTracksInRangeRuMC();
        }
    }

    private void OnCassettePickedUp(Entity<RuMCDynamicCassetteComponent> cassette, ref GotEquippedHandEvent args)
    {
        if (cassette.Comp.OwnerName != null)
            return;

        cassette.Comp.OwnerName = Name(args.User);
        Dirty(cassette);
        _metaData.SetEntityName(cassette,
            Loc.GetString("rumc-cassette-tape-owner-name", ("owner", cassette.Comp.OwnerName)));
    }

    internal void OnUploadStart(RuMCCassetteUploadStartMsg message)
    {
        if (!_players.TryGetSessionByChannel(message.MsgChannel, out var session) ||
            session.AttachedEntity is not { } user)
        {
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.InvalidEntity);
            return;
        }

        if (!_permits.TryGetValue(message.Permit, out var uploadPermit) ||
            uploadPermit.UserId != session.UserId ||
            uploadPermit.ExpiresAt < _timing.CurTime)
        {
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.InvalidPermit);
            return;
        }

        _permits.Remove(message.Permit);
        _activePermits.Remove(session.UserId);

        var cassette = uploadPermit.Cassette;
        if (!TryComp(cassette, out RuMCDynamicCassetteComponent? dynamicCassette) ||
            !TryComp(cassette, out CassetteTapeComponent? tape))
        {
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.InvalidEntity);
            return;
        }

        if (!_interaction.InRangeUnobstructed(user, cassette) || !_hands.IsHolding(user, cassette))
        {
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.OutOfRange);
            return;
        }

        if (dynamicCassette.Tracks.Count >= dynamicCassette.MaxTracks)
        {
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.CassetteFull);
            return;
        }

        if (message.TotalBytes <= 0 ||
            message.TotalBytes > RuMCDynamicCassetteLimits.MaxTrackBytes ||
            !RuMCDynamicCassetteLimits.IsTitleValid(message.Title))
        {
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.InvalidFile);
            return;
        }

        if (_tracks.Count >= RuMCDynamicCassetteLimits.MaxTracksPerRound ||
            _storedBytes + _pendingUploadBytes > RuMCDynamicCassetteLimits.MaxRoundBytes - message.TotalBytes)
        {
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.RoundStorageFull);
            return;
        }

        var userStored = _userStoredBytes.GetValueOrDefault(session.UserId);
        if (userStored > RuMCDynamicCassetteLimits.MaxUserBytesPerRound - message.TotalBytes)
        {
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.UserStorageFull);
            return;
        }

        _uploads[message.Permit] = new PendingUpload(session.UserId,
            cassette,
            message.Title,
            new byte[message.TotalBytes],
            _timing.CurTime + RuMCDynamicCassetteLimits.UploadPermitLifetime);
        _pendingUploadBytes += message.TotalBytes;
    }

    internal void OnUploadChunk(RuMCCassetteUploadChunkMsg message)
    {
        if (!_players.TryGetSessionByChannel(message.MsgChannel, out var session) ||
            !_uploads.TryGetValue(message.Permit, out var upload) ||
            upload.UserId != session.UserId)
        {
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.InvalidPermit);
            return;
        }

        if (upload.ExpiresAt < _timing.CurTime ||
            message.Offset != upload.ReceivedBytes ||
            message.Data.Length == 0 ||
            message.Data.Length > upload.Data.Length - upload.ReceivedBytes)
        {
            RemoveUpload(message.Permit);
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.InvalidPermit);
            return;
        }

        message.Data.CopyTo(upload.Data, upload.ReceivedBytes);
        upload.ReceivedBytes += message.Data.Length;
        if (upload.ReceivedBytes != upload.Data.Length)
            return;

        RemoveUpload(message.Permit);
        CompleteUpload(message.MsgChannel, session, upload);
    }

    private void CompleteUpload(INetChannel channel, ICommonSession session, PendingUpload upload)
    {
        if (session.AttachedEntity is not { } user ||
            !TryComp(upload.Cassette, out RuMCDynamicCassetteComponent? dynamicCassette) ||
            !TryComp(upload.Cassette, out CassetteTapeComponent? tape))
        {
            Reply(channel, RuMCCassetteUploadStatus.InvalidEntity);
            return;
        }

        if (!_interaction.InRangeUnobstructed(user, upload.Cassette) || !_hands.IsHolding(user, upload.Cassette))
        {
            Reply(channel, RuMCCassetteUploadStatus.OutOfRange);
            return;
        }

        if (dynamicCassette.Tracks.Count >= dynamicCassette.MaxTracks)
        {
            Reply(channel, RuMCCassetteUploadStatus.CassetteFull);
            return;
        }

        if (!RuMCDynamicCassetteLimits.IsValidOggVorbis(upload.Data))
        {
            Reply(channel, RuMCCassetteUploadStatus.InvalidFile);
            return;
        }

        if (_tracks.Count >= RuMCDynamicCassetteLimits.MaxTracksPerRound ||
            _storedBytes > RuMCDynamicCassetteLimits.MaxRoundBytes - upload.Data.Length)
        {
            Reply(channel, RuMCCassetteUploadStatus.RoundStorageFull);
            return;
        }

        var userStored = _userStoredBytes.GetValueOrDefault(session.UserId);
        if (userStored > RuMCDynamicCassetteLimits.MaxUserBytesPerRound - upload.Data.Length)
        {
            Reply(channel, RuMCCassetteUploadStatus.UserStorageFull);
            return;
        }

        var trackId = Guid.NewGuid();
        var relativePath = RuMCDynamicCassetteLimits.RelativePath(trackId);
        _content.AddOrUpdateFile(relativePath, upload.Data);
        _tracks.Add(trackId, upload.Data);
        _storedBytes += upload.Data.Length;
        _userStoredBytes[session.UserId] = userStored + upload.Data.Length;

        dynamicCassette.Tracks.Add(trackId);
        dynamicCassette.Titles.Add(upload.Title);
        _cassette.AppendSong((upload.Cassette, tape), new SoundPathSpecifier(RuMCDynamicCassetteLimits.FullPath(trackId)));
        Dirty(upload.Cassette, dynamicCassette);

        ExpectTrackReady(new TrackDelivery(session.UserId, trackId));
        Reply(channel, RuMCCassetteUploadStatus.Success, trackId);
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus is SessionStatus.Disconnected or SessionStatus.Zombie)
        {
            _clientTracks.Remove(args.Session.UserId);
            _clientTrackCachesReceived.Remove(args.Session.UserId);
            _cacheRequests.Remove(args.Session.UserId);
            RemoveClientPlayback(args.Session.UserId);
            RemovePendingDeliveries(args.Session.UserId);
            RemoveUploads(args.Session.UserId);
            if (_activePermits.Remove(args.Session.UserId, out var permit))
                _permits.Remove(permit);
            return;
        }

        if (args.NewStatus == SessionStatus.Connected)
        {
            _clientTracks[args.Session.UserId] = new HashSet<Guid>();
            _clientTrackCachesReceived.Remove(args.Session.UserId);
            _cacheRequests.Remove(args.Session.UserId);
            return;
        }

        if (args.NewStatus != SessionStatus.InGame)
            return;

        var request = new CacheRequest(Guid.NewGuid(), _timing.CurTime + TimeSpan.FromSeconds(30));
        _cacheRequests[args.Session.UserId] = request;
        _net.ServerSendMessage(new RuMCCassetteTrackCacheRequestMsg { RequestId = request.Id }, args.Session.Channel);
    }

    internal void OnTrackCache(RuMCCassetteTrackCacheMsg message)
    {
        if (!_players.TryGetSessionByChannel(message.MsgChannel, out var session) ||
            !_cacheRequests.Remove(session.UserId, out var request) ||
            request.Id != message.RequestId ||
            request.ExpiresAt < _timing.CurTime)
            return;

        var clientTracks = GetClientTracks(session.UserId);
        clientTracks.Clear();
        foreach (var trackId in message.TrackIds)
        {
            if (_tracks.ContainsKey(trackId))
                clientTracks.Add(trackId);
        }

        _clientTrackCachesReceived.Add(session.UserId);
    }

    internal void OnPermitRequest(RuMCCassetteUploadPermitRequestMsg message)
    {
        if (!_players.TryGetSessionByChannel(message.MsgChannel, out var session) ||
            !TryGetEntity(message.Cassette, out var cassette) ||
            cassette is not { } cassetteUid)
        {
            Reply(message.MsgChannel, RuMCCassetteUploadStatus.InvalidEntity);
            return;
        }

        var status = IssueUploadPermit(session, cassetteUid);
        if (status != RuMCCassetteUploadStatus.Success)
            Reply(message.MsgChannel, status);
    }

    private RuMCCassetteUploadStatus IssueUploadPermit(ICommonSession session, EntityUid cassette)
    {
        if (session.AttachedEntity is not { } user ||
            !TryComp(cassette, out RuMCDynamicCassetteComponent? dynamicCassette) ||
            !HasComp<CassetteTapeComponent>(cassette) ||
            !_interaction.InRangeUnobstructed(user, cassette) ||
            !_hands.IsHolding(user, cassette))
        {
            return RuMCCassetteUploadStatus.InvalidEntity;
        }

        if (dynamicCassette.Tracks.Count >= dynamicCassette.MaxTracks)
            return RuMCCassetteUploadStatus.CassetteFull;

        if (_lastPermits.TryGetValue(session.UserId, out var last) &&
            _timing.CurTime - last < TimeSpan.FromSeconds(5))
        {
            return RuMCCassetteUploadStatus.RateLimited;
        }

        if (_activePermits.Remove(session.UserId, out var oldPermit))
            _permits.Remove(oldPermit);
        RemoveUploads(session.UserId);

        var permitId = Guid.NewGuid();
        _permits[permitId] = new UploadPermit(session.UserId,
            cassette,
            _timing.CurTime + RuMCDynamicCassetteLimits.UploadPermitLifetime);
        _activePermits[session.UserId] = permitId;
        _lastPermits[session.UserId] = _timing.CurTime;
        _net.ServerSendMessage(new RuMCCassetteUploadPermitMsg
        {
            Permit = permitId,
            Cassette = GetNetEntity(cassette),
        }, session.Channel);
        return RuMCCassetteUploadStatus.Success;
    }

    private void Reply(INetChannel channel, RuMCCassetteUploadStatus status, Guid trackId = default) =>
        _net.ServerSendMessage(new RuMCCassetteUploadResultMsg { Status = status, TrackId = trackId }, channel);

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        ClearTracks();
        foreach (var session in _players.Sessions)
        {
            if (session.Status is SessionStatus.Disconnected or SessionStatus.Zombie)
                continue;

            _clientTracks[session.UserId] = new HashSet<Guid>();
            _clientTrackCachesReceived.Add(session.UserId);
        }
    }

    private void ClearTracks()
    {
        _listenerRemovalScratch.Clear();
        _listenerRemovalScratch.AddRange(_listenerStreams.Keys);
        foreach (var listener in _listenerRemovalScratch)
        {
            StopListenerStream(listener);
        }
        _tracks.Clear();
        _permits.Clear();
        _uploads.Clear();
        _activePermits.Clear();
        _lastPermits.Clear();
        _userStoredBytes.Clear();
        _clientTracks.Clear();
        _clientTrackCachesReceived.Clear();
        _cacheRequests.Clear();
        _trackDeliveries.Clear();
        _pendingTrackDeliveries.Clear();
        _trackDeliveryDeadlines.Clear();
        _playbacks.Clear();
        _content.Clear();
        _storedBytes = 0;
        _pendingUploadBytes = 0;
        _nextTrackDelivery = default;
        _nextTrackScan = default;
    }

    private void RemoveUploads(NetUserId userId)
    {
        foreach (var (permit, upload) in _uploads.ToArray())
        {
            if (upload.UserId == userId)
                RemoveUpload(permit);
        }
    }

    private void RemoveUpload(Guid permit)
    {
        if (_uploads.Remove(permit, out var upload))
            _pendingUploadBytes -= upload.Data.Length;
    }

    private void RemoveExpiredTransfers()
    {
        foreach (var (permit, upload) in _uploads.ToArray())
        {
            if (upload.ExpiresAt < _timing.CurTime)
                RemoveUpload(permit);
        }

        foreach (var (permit, uploadPermit) in _permits.ToArray())
        {
            if (uploadPermit.ExpiresAt >= _timing.CurTime)
                continue;

            _permits.Remove(permit);
            if (_activePermits.GetValueOrDefault(uploadPermit.UserId) == permit)
                _activePermits.Remove(uploadPermit.UserId);
        }

        foreach (var (userId, request) in _cacheRequests.ToArray())
        {
            if (request.ExpiresAt < _timing.CurTime)
                _cacheRequests.Remove(userId);
        }

        _deliveryRemovalScratch.Clear();
        foreach (var (delivery, deadline) in _trackDeliveryDeadlines)
        {
            if (deadline < _timing.CurTime)
                _deliveryRemovalScratch.Add(delivery);
        }

        foreach (var delivery in _deliveryRemovalScratch)
        {
            RemovePendingDelivery(delivery);
        }
    }

    private HashSet<Guid> GetClientTracks(NetUserId userId)
    {
        if (_clientTracks.TryGetValue(userId, out var tracks))
            return tracks;

        tracks = new HashSet<Guid>();
        _clientTracks[userId] = tracks;
        return tracks;
    }

    private readonly record struct UploadPermit(NetUserId UserId, EntityUid Cassette, TimeSpan ExpiresAt);
    private sealed record PendingUpload(NetUserId UserId,
        EntityUid Cassette,
        string Title,
        byte[] Data,
        TimeSpan ExpiresAt)
    {
        public int ReceivedBytes;
    }
    private readonly record struct CacheRequest(Guid Id, TimeSpan ExpiresAt);
    private readonly record struct TrackDelivery(NetUserId UserId, Guid TrackId);

}
